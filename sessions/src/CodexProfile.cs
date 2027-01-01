using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // The official app-server owns all OAuth credentials in this profile.
    // Only initialize, config and account messages are needed. No threads,
    // turns, API keys, copied auth files or changes to the default account.
    internal static class CodexProfile
    {
        const string Failed="Codex の利用枠を取得できません";
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        internal const string NeedsLogin="Codex で ChatGPT にログインしてください";
        static string Text(Map m,string key){return Feeds.Get(m,key) as string;}
        static Map Child(Map m,string key){return Feeds.Get(m,key) as Map;}

        internal static bool LoginAddress(string link){
            Uri uri,callback;
            if(String.IsNullOrEmpty(link) || link.Length>8192 || link.Any(c=>Char.IsWhiteSpace(c) || Char.IsControl(c) || c=='\\') ||
               !Uri.TryCreate(link,UriKind.Absolute,out uri) || uri.Scheme!="https" || !uri.IsDefaultPort ||
               uri.UserInfo!="" || uri.Fragment!="" || (uri.Host!="auth.openai.com" && uri.Host!="chatgpt.com"))return false;
            var values=HttpUtility.ParseQueryString(uri.Query).GetValues("redirect_uri");
            return values!=null && values.Length==1 && Uri.TryCreate(values[0],UriKind.Absolute,out callback) &&
                callback.Scheme=="http" && callback.UserInfo=="" && callback.Query=="" && callback.Fragment=="" &&
                callback.AbsolutePath=="/auth/callback" && (callback.Host=="localhost" || callback.Host=="127.0.0.1") &&
                callback.Port>0;
        }

        static void Window(List<Quota> result,Map bucket,string field,string group,DateTime now,bool blocked){
            var w=Child(bucket,field);
            if(w==null || result.Count>=32)return;
            try{
                double used=Feeds.Number(Feeds.Get(w,"usedPercent"));
                if(used<0 || used>100)return;
                string period=field=="primary"?"主枠":"追加枠";
                var value=Feeds.Get(w,"windowDurationMins");
                if(value!=null){
                    double minutes=Feeds.Number(value);
                    if(minutes!=Math.Truncate(minutes) || minutes<1 || minutes>525600)return;
                    int n=(int)minutes;
                    period=n==10080?"週間":n==1440?"日間":n%1440==0?(n/1440)+"日":n%60==0?(n/60)+"時間":n+"分";
                }
                var reset=DateTime.MinValue;
                value=Feeds.Get(w,"resetsAt");
                if(value!=null){
                    double seconds=Feeds.Number(value);
                    if(seconds!=Math.Truncate(seconds) || seconds<=0 || seconds>=253402300799L)return;
                    reset=Epoch.AddSeconds(seconds);
                    if(reset<=now)return;
                }
                var label=group+period;
                if(result.Any(q=>q.Label==label))label+=" (2)";
                result.Add(new Quota{Provider="Codex",Label=label,Remaining=100-used,Utc=now,ResetUtc=reset,
                    Detail=blocked?"Codex ・ 通常利用不可":"Codex 公式の利用枠"});
            }catch(FormatException){}
        }
        static Map CodexBucket(Map data){
            var primary=Child(Child(data,"rateLimitsByLimitId"),"codex");
            if(primary!=null)return primary;
            var single=Child(data,"rateLimits");
            return (Text(single,"limitId")??"codex")=="codex"?single:null;
        }
        internal static List<Quota> Parse(Map data,DateTime now){
            var result=new List<Quota>();
            var many=Child(data,"rateLimitsByLimitId");
            bool blocked=Object.Equals(Feeds.Get(data,"ordinaryUsageAllowed"),false);
            var primary=CodexBucket(data);
            foreach(string field in new[]{"primary","secondary"})Window(result,primary,field,"",now,blocked);
            // Absence of a window alone is not evidence that the account is exempt.
            string plan=Text(primary,"planType")??"";
            if(result.Count==1 && result[0].Label=="週間" &&
               (plan=="pro" || plan=="promax" || plan=="prolite" || plan=="business_premium") &&
               (Feeds.Get(primary,"secondary")==null || Feeds.Get(primary,"primary")==null))
                result[0].WeeklyOnly=true;
            if(many!=null)foreach(var pair in many){
                if(pair.Key=="codex" || !Regex.IsMatch(pair.Key,@"\A[a-zA-Z0-9_.-]{1,40}\z"))continue;
                foreach(string field in new[]{"primary","secondary"})Window(result,pair.Value as Map,field,pair.Key+" ",now,blocked);
            }
            return result;
        }

        // RPC reads are correlated with request ids. Never accept an unsolicited
        // rate-limit update or a completion for a different browser sign-in.
        internal sealed class Session
        {
            readonly Action<string> send;
            readonly Func<int,string> receive;
            readonly JavaScriptSerializer json=new JavaScriptSerializer();
            int id;
            internal Session(Action<string> write,Func<int,string> read){send=write;receive=read;}
            Map Wait(string login){
                int timeout=login==null?20000:300000;
                var watch=Stopwatch.StartNew();
                while(watch.ElapsedMilliseconds<timeout){
                    string line=receive(Math.Max(1,timeout-(int)watch.ElapsedMilliseconds));
                    if(String.IsNullOrEmpty(line) || line.Length>1048576)throw new IOException();
                    var response=Feeds.Parse(line);
                    if(login!=null){
                        if(Text(response,"method")!="account/login/completed")continue;
                        var payload=Child(response,"params");
                        if(Text(payload,"loginId")==login)return payload;
                    }else if(Object.Equals(Feeds.Get(response,"id"),id) && !response.ContainsKey("method")){
                        var result=Child(response,"result");
                        if(result==null || Feeds.Get(response,"error")!=null)throw new IOException();
                        return result;
                    }
                }
                throw new TimeoutException();
            }
            Map Call(string method,object parameters){
                send(json.Serialize(new{id=++id,method=method,@params=parameters}));
                return Wait(null);
            }
            Map Account(){return Call("account/read",new{refreshToken=false});}
            static string Owner(Map reply){
                var account=Child(reply,"account");
                if(Text(account,"type")!="chatgpt")return null;
                string id=Text(reply,"userId");
                if(!String.IsNullOrWhiteSpace(id))return id;
                string email=Text(account,"email");
                return String.IsNullOrWhiteSpace(email) ? null : "email:"+email.Trim().ToLowerInvariant();
            }
            List<Quota> ReadLimits(Map before,string user,ref string status){
                var limits=Call("account/rateLimits/read",new{});
                var after=Account();
                if(Owner(after)!=user){status=Allowance.Login;return new List<Quota>();}
                // Keep the plan with this reading only. Older servers can omit it
                // from both account replies and include it in the Codex bucket.
                object first=Feeds.Get(Child(before,"account"),"planType");
                object last=Feeds.Get(Child(after,"account"),"planType");
                string plan=CodexPlan.Label(first);
                if(first==null && last==null)plan=CodexPlan.Label(Feeds.Get(CodexBucket(limits),"planType"));
                else if(plan!=CodexPlan.Label(last))plan="";
                var result=Parse(limits,DateTime.UtcNow);
                foreach(var q in result)q.LocalPlan=plan;
                return result;
            }
            bool Initialize(string home){
                var init=Call("initialize",new{clientInfo=new{name="ai_usage_bar_sessions",title="AI Usage Bar Sessions",version="1.4.14"}});
                string actual=(Text(init,"codexHome")??"").Replace('/','\\');
                if(actual.StartsWith(@"\\?\",StringComparison.Ordinal))actual=actual.Substring(4);
                if(!String.Equals(actual.TrimEnd('\\'),home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))return false;
                send(json.Serialize(new{method="initialized",@params=new{}}));
                return true;
            }
            // No login, browser, credential access or configuration changes on the main profile.
            internal List<Quota> ReadMain(string home,out string status){
                status=Failed;
                var empty=new List<Quota>();
                if(!Initialize(home))return empty;
                var account=Account();
                var user=Owner(account);
                if(user==null){status=NeedsLogin;return empty;}
                var items=ReadLimits(account,user,ref status);
                // Keep historical keys for forecasts, alerts and existing sharing formats.
                var result=new List<Quota>();
                foreach(var q in items){
                    if(q.Label!="週間" && q.Label!="5時間")continue;
                    if(q.Label=="週間")q.Label="7日";
                    result.Add(q);
                }
                if(result.Count>0)status="Codex 公式の利用枠を取得しました";
                return result;
            }
            internal List<Quota> Query(string home,bool login,Action<string> open,Action<string> connected,out string status){
                var empty=new List<Quota>();
                status="Codex の専用ログイン設定を確認できません";
                if(!Initialize(home))return empty;
                var config=Child(Call("config/read",new{includeLayers=false}),"config");
                if(Text(config,"cli_auth_credentials_store")!="file")return empty;
                var account=Account();
                if(login){
                    if(!account.ContainsKey("account") || account["account"]!=null || Feeds.Get(account,"userId")!=null)return empty;
                    status="Codex のログインが完了しませんでした";
                    var start=Call("account/login/start",new{type="chatgpt"});
                    string url=Text(start,"authUrl"),key=Text(start,"loginId");
                    if(Text(start,"type")!="chatgpt" || String.IsNullOrWhiteSpace(key) || !LoginAddress(url))return empty;
                    open(url);
                    var complete=Wait(key);
                    if(!Object.Equals(Feeds.Get(complete,"success"),true) || Feeds.Get(complete,"error")!=null)return empty;
                    account=Account();
                }
                status="Codex の再ログインが必要です";
                var user=Owner(account);
                if(user==null)return empty;
                connected(user);
                status=Failed;
                var result=ReadLimits(account,user,ref status);
                if(result.Count>0)status="Codex の利用枠を取得しました";
                return result;
            }
        }
        // Sessions can start at Windows sign-in with neither the Codex app nor
        // its temporary PATH. Query only the registered Store family for this
        // user. Do not enumerate WindowsApps, launch the GUI, or search for CLIs.
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackagesByPackageFamily(string family,ref int count,[Out] IntPtr[] names,ref int length,StringBuilder buffer);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackagePathByFullName(string package,ref int length,StringBuilder buffer);
        internal static string PackagePath(string package,string location){
            if(!Regex.IsMatch(package??"",@"\AOpenAI\.Codex_[0-9]+(?:\.[0-9]+){3}_(?:x64|arm64)__2p2nqsd0c76g0\z"))return null;
            var program=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if(String.IsNullOrEmpty(program))return null;
            string expected=Path.Combine(program,"WindowsApps",package);
            return String.Equals(expected,location,StringComparison.OrdinalIgnoreCase)?
                Path.Combine(expected,@"app\resources\codex.exe"):null;
        }
        internal static string RegisteredTool(){
            try{
                int count=1,length=256;
                var name=new StringBuilder(length);
                if(GetPackagesByPackageFamily("OpenAI.Codex_2p2nqsd0c76g0",ref count,new IntPtr[1],ref length,name)!=0 || count!=1)return null;
                length=1024;
                var path=new StringBuilder(length);
                if(GetPackagePathByFullName(name.ToString(),ref length,path)!=0)return null;
                string exe=PackagePath(name.ToString(),path.ToString());
                if(exe==null)return null;
                var file=new FileInfo(exe);
                return file.Exists && (file.Attributes&FileAttributes.ReparsePoint)==0 && PlainPath(file.Directory)?exe:null;
            }catch(Exception){return null;}
        }
        // Only use the installed Codex binary, in a private empty working directory.
        // The signed-in app owns its normal credential store and serves the read-only RPCs.
        internal static List<Quota> MainLimits(out string status){
            status=Failed;
            var empty=new List<Quota>();
            var exe=Dispatch.Tool("Codex")??RegisteredTool();
            if(exe==null){status="Codex アプリを起動してください";return empty;}
            string user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var home=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(String.IsNullOrWhiteSpace(home))home=Path.Combine(user,".codex");
            if(String.IsNullOrEmpty(user) || !Regex.IsMatch(home,@"^[a-zA-Z]:[\\/]"))return empty;
            home=Path.GetFullPath(home);
            if(!home.StartsWith(user.TrimEnd('\\','/')+"\\",StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(home) || !PlainPath(new DirectoryInfo(home)))return empty;
            var work=new DirectoryInfo(Path.Combine(Feeds.Root,"CodexMeter"));
            if(!PlainPath(work))return empty;
            work.Create();
            if(!PlainPath(work) || Directory.EnumerateFileSystemEntries(work.FullName).Any())return empty;
            var options=Server(exe,"",work.FullName);
            foreach(string name in options.EnvironmentVariables.Keys.Cast<string>().ToArray())
                if(name.StartsWith("CODEX_",StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("OPENAI_",StringComparison.OrdinalIgnoreCase))options.EnvironmentVariables.Remove(name);
            options.EnvironmentVariables["CODEX_HOME"]=home;
            return Execute(options,null,home,out status);
        }
        static bool PlainPath(DirectoryInfo dir){
            for(var d=dir;d!=null;d=d.Parent)
                if(d.Exists && (d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            return true;
        }
        static ProcessStartInfo Server(string exe,string extra,string work){
            return new ProcessStartInfo(exe,"app-server --listen stdio://"+extra){
                WorkingDirectory=work,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
        }
        internal static List<Quota> Run(ProfileRun p,out string status){
            var empty=new List<Quota>();
            status="Codex アプリを起動してください";
            var exe=Dispatch.Tool("Codex")??RegisteredTool();
            if(exe==null || p.Cancelled)return empty;
            status="Codex の専用フォルダーを確認できません";
            if(Directory.EnumerateFileSystemEntries(p.Work).Any())return empty;
            var root=Directory.CreateDirectory(Path.Combine(p.Home,".codex"));
            for(var d=root;d!=null;d=d.Parent)if((d.Attributes&FileAttributes.ReparsePoint)!=0)return empty;
            if(p.Login && Directory.EnumerateFileSystemEntries(root.FullName).Any())return empty;
            var options=Server(exe," -c cli_auth_credentials_store=file --forced-login-method chatgpt",p.Work);
            options.EnvironmentVariables.Clear();
            foreach(var pair in p.Env)if(!pair.Key.StartsWith("CODEX_",StringComparison.OrdinalIgnoreCase) &&
                 !pair.Key.StartsWith("OPENAI_",StringComparison.OrdinalIgnoreCase))options.EnvironmentVariables[pair.Key]=pair.Value;
            options.EnvironmentVariables["CODEX_HOME"]=root.FullName;
            return Execute(options,p,root.FullName,out status);
        }
        static List<Quota> Execute(ProcessStartInfo options,ProfileRun p,string home,out string status){
            var empty=new List<Quota>();
            status=Failed;
            using(var process=new Process{StartInfo=options}){
                process.ErrorDataReceived+=delegate{};
                if((p!=null && p.Cancelled) || !process.Start())return empty;
                try{
                    process.BeginErrorReadLine();
                    var rpc=new Session(line=>{
                        if(p!=null && p.Cancelled)throw new OperationCanceledException();
                        process.StandardInput.WriteLine(line);process.StandardInput.Flush();
                    },milliseconds=>{
                        var clock=Stopwatch.StartNew();
                        var read=process.StandardOutput.ReadLineAsync();
                        while(!read.Wait(100)){
                            if(p!=null && p.Cancelled)throw new OperationCanceledException();
                            if(clock.ElapsedMilliseconds>=milliseconds)throw new TimeoutException();
                        }
                        if(p!=null && p.Cancelled)throw new OperationCanceledException();
                        return read.Result;
                    });
                    if(p==null)return rpc.ReadMain(home,out status);
                    return rpc.Query(home,p.Login,url=>{
                        if(p!=null && p.Cancelled)throw new OperationCanceledException();
                        p.Open("ブラウザーで、追加する ChatGPT のアカウントを選んでログインしてください。",url);
                    },id=>{
                        if(!String.IsNullOrWhiteSpace(id))p.Identify(id);
                        p.Connected=true;
                        if(p.Login)p.Show("Codex の利用枠を確認しています。","","");
                    },out status);
                }catch(IOException){return empty;}
                 catch(TimeoutException){return empty;}
                finally{
                    try{process.StandardInput.Close();}catch{}
                    try{if(!process.WaitForExit(1500))process.Kill();}catch{}
                }
            }
        }
    }
}
