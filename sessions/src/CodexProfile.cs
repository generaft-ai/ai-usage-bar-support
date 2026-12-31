using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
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
        internal static List<Quota> Parse(Map data,DateTime now){
            var result=new List<Quota>();
            var many=Child(data,"rateLimitsByLimitId");
            var single=Child(data,"rateLimits");
            bool blocked=Object.Equals(Feeds.Get(data,"ordinaryUsageAllowed"),false);
            var primary=Child(many,"codex");
            if(primary==null && (Text(single,"limitId")??"codex")=="codex")primary=single;
            foreach(string field in new[]{"primary","secondary"})Window(result,primary,field,"",now,blocked);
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
            internal List<Quota> Query(string home,bool login,Action<string> open,Action<string> connected,out string status){
                var empty=new List<Quota>();
                status="Codex の専用ログイン設定を確認できません";
                var init=Call("initialize",new{clientInfo=new{name="ai_usage_bar_sessions",title="AI Usage Bar Sessions",version="1.4.0"}});
                string actual=(Text(init,"codexHome")??"").Replace('/','\\');
                if(actual.StartsWith(@"\\?\",StringComparison.Ordinal))actual=actual.Substring(4);
                if(!String.Equals(actual.TrimEnd('\\'),home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))return empty;
                send(json.Serialize(new{method="initialized",@params=new{}}));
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
                if(Text(Child(account,"account"),"type")!="chatgpt")return empty;
                string user=Text(account,"userId");
                string email=Text(Child(account,"account"),"email");
                if(String.IsNullOrWhiteSpace(user) && !String.IsNullOrWhiteSpace(email))
                    user="email:"+email.Trim().ToLowerInvariant();
                connected(user??"");
                status=Failed;
                var limits=Call("account/rateLimits/read",new{});
                var result=Parse(limits,DateTime.UtcNow);
                if(result.Count>0)status="Codex の利用枠を取得しました";
                return result;
            }
        }
        internal static List<Quota> Run(ProfileRun p,out string status){
            var empty=new List<Quota>();
            status="Codex アプリを起動してください";
            var exe=Dispatch.Tool("Codex");
            if(exe==null || p.Cancelled)return empty;
            status="Codex の専用フォルダーを確認できません";
            if(Directory.EnumerateFileSystemEntries(p.Work).Any())return empty;
            var root=Directory.CreateDirectory(Path.Combine(p.Home,".codex"));
            for(var d=root;d!=null;d=d.Parent)if((d.Attributes&FileAttributes.ReparsePoint)!=0)return empty;
            if(p.Login && Directory.EnumerateFileSystemEntries(root.FullName).Any())return empty;
            var options=new ProcessStartInfo(exe,"app-server --listen stdio:// -c cli_auth_credentials_store=file --forced-login-method chatgpt"){
                WorkingDirectory=p.Work,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            options.EnvironmentVariables.Clear();
            foreach(var pair in p.Env)if(!pair.Key.StartsWith("CODEX_",StringComparison.OrdinalIgnoreCase) &&
                 !pair.Key.StartsWith("OPENAI_",StringComparison.OrdinalIgnoreCase))options.EnvironmentVariables[pair.Key]=pair.Value;
            options.EnvironmentVariables["CODEX_HOME"]=root.FullName;
            using(var process=new Process{StartInfo=options}){
                process.ErrorDataReceived+=delegate{};
                if(p.Cancelled || !process.Start())return empty;
                try{
                    process.BeginErrorReadLine();
                    var rpc=new Session(line=>{
                        if(p.Cancelled)throw new OperationCanceledException();
                        process.StandardInput.WriteLine(line);process.StandardInput.Flush();
                    },milliseconds=>{
                        var clock=Stopwatch.StartNew();
                        var read=process.StandardOutput.ReadLineAsync();
                        while(!read.Wait(100)){
                            if(p.Cancelled)throw new OperationCanceledException();
                            if(clock.ElapsedMilliseconds>=milliseconds)throw new TimeoutException();
                        }
                        if(p.Cancelled)throw new OperationCanceledException();
                        return read.Result;
                    });
                    return rpc.Query(root.FullName,p.Login,url=>{
                        if(p.Cancelled)throw new OperationCanceledException();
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
