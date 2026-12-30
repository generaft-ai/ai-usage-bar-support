using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    // The Windows CLI currently resolves its Google auth profile under USERPROFILE.
    // Some builds can use a shared keyring instead. Test an empty profile before
    // relying on the separation, and require the same identity around every read.
    internal static class AgProfile
    {
        internal enum Step { HelpLogin, HelpUsage, Empty, Status, Login, Usage }
        internal sealed class Reply
        {
            internal readonly int Code;
            internal readonly string Output,Error;
            internal Reply(int code,string output,string error){
                Code=code;Output=output;Error=error;
            }
        }
        const string NeedsLogin="Antigravity の再ログインが必要です";
        const string UnsafeProfile="Antigravity のアカウントを分離できません";
        static string Args(Step step){
            switch(step){
                case Step.HelpLogin:return "help login";
                case Step.HelpUsage:return "help usage";
                case Step.Empty:case Step.Status:return "login --status";
                case Step.Login:return "login";
                case Step.Usage:return "usage --json";
                default:throw new ArgumentException();
            }
        }
        static bool Supported(Reply r,string command,string flag){
            var output=r.Output+"\n"+r.Error;
            return r.Code==0 && Regex.IsMatch(output,@"(?im)^Usage:\s+agy(?:\.exe)?\s+"+command+@"\s+\[flags\]") &&
                   Regex.IsMatch(output,@"(?m)^[ \t]+--"+flag+@"\b");
        }
        static bool SignedOut(Reply r){
            return r.Code==1 && Regex.IsMatch(r.Error+"\n"+r.Output,@"(?i)\bnot signed in\b");
        }
        static string Identity(Reply r){
            if(r.Code!=0)return "";
            // Only use the documented status command. Never open the account
            // store, display terminal text or save the address or OAuth material.
            var m=Regex.Match(r.Output.Trim(),@"\ASigned in as ([^\s@()]{1,128}@[^\s@()]{1,255}) \(Google OAuth\)\.?\z",RegexOptions.IgnoreCase);
            if(!m.Success)return "";
            using(var hash=SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes("agy:google:"+m.Groups[1].Value.ToLowerInvariant())));
        }
        internal static List<Quota> Read(bool login,Func<Step,Reply> call,Action show,Action<string> identify,out string status){
            var none=new List<Quota>();
            status="Antigravity CLI の更新が必要です";
            if(!Supported(call(Step.HelpLogin),"login","status") || !Supported(call(Step.HelpUsage),"usage","json"))return none;
            status=UnsafeProfile;
            if(!SignedOut(call(Step.Empty)))return none;
            var account=call(Step.Status);
            if(login){
                // A new login always gets a fresh home. Never switch the user's
                // default account, reuse a prior session, or issue a logout.
                if(!SignedOut(account))return none;
                show();
                status="Google でのログインを完了できませんでした";
                if(call(Step.Login).Code!=0)return none;
                status=UnsafeProfile;
                if(!SignedOut(call(Step.Empty)))return none;
                account=call(Step.Status);
            }
            status=NeedsLogin;
            string id=Identity(account);
            if(id.Length==0)return none;
            identify(id);
            status="Antigravity の利用枠を取得できません";
            var output=call(Step.Usage);
            if(output.Code!=0 || !output.Output.TrimStart().StartsWith("{",StringComparison.Ordinal))return none;
            var values=Antigravity.Parse(output.Output,DateTime.UtcNow);
            if(values.Count==0)return none;
            if(Identity(call(Step.Status))!=id){status=UnsafeProfile;return none;}
            status="Antigravity CLI ・ 自動取得";
            return values;
        }
        internal static Dictionary<string,string> EnvironmentFor(IDictionary<string,string> basic,string home){
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var kv in basic){
                if(Regex.IsMatch(kv.Key,@"^(?:GOOGLE|AGY|GEMINI|ANTIGRAVITY|CLOUDSDK|SSH|XDG|BROWSER)",RegexOptions.IgnoreCase))continue;
                result[kv.Key]=kv.Value;
            }
            result["HOME"]=result["USERPROFILE"]=home;
            result["HOMEDRIVE"]=home.Substring(0,2);result["HOMEPATH"]=home.Substring(2);
            result["APPDATA"]=Path.Combine(home,@"AppData\Roaming");
            result["LOCALAPPDATA"]=Path.Combine(home,@"AppData\Local");
            result["XDG_CONFIG_HOME"]=Path.Combine(home,".config");
            return result;
        }
        internal static bool Dedicated(string home){
            if(String.IsNullOrWhiteSpace(home) || !Regex.IsMatch(home,@"\A[A-Za-z]:\\"))return false;
            var root=new DirectoryInfo(home);
            if(!root.Exists || root.Parent==null ||
                String.Equals(root.FullName.TrimEnd('\\'),Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))return false;
            for(var d=root;d!=null;d=d.Parent)if((d.Attributes & FileAttributes.ReparsePoint)!=0)return false;
            foreach(string part in new[]{".gemini",@".gemini\antigravity-cli",@".gemini\antigravity",@".gemini\antigravity-ide","AppData",@"AppData\Roaming",@"AppData\Local",".config"}){
                var info=new DirectoryInfo(Path.Combine(root.FullName,part));
                if(info.Exists && (info.Attributes & FileAttributes.ReparsePoint)!=0)return false;
            }
            return true;
        }
        sealed class Buffer
        {
            readonly StreamReader stream;
            internal string Value;
            internal Buffer(StreamReader source){stream=source;}
            internal void Drain(){
                try{
                    var b=new char[4096];
                    var s=new StringBuilder();
                    int n;
                    while((n=stream.Read(b,0,b.Length))>0)if(s.Length<=262144)s.Append(b,0,n);
                    if(s.Length<=262144)Value=s.ToString();
                }catch(IOException){}catch(ObjectDisposedException){}
            }
        }
        static Reply Execute(ProfileRun p,string exe,Step step){
            if(p.Cancelled)throw new OperationCanceledException();
            if(step==Step.Login && !p.Login)throw new InvalidOperationException();
            if(!Dedicated(p.Home))throw new IOException();
            var si=new ProcessStartInfo(exe,Args(step)){
                WorkingDirectory=p.Work,UseShellExecute=false,CreateNoWindow=true,
                WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            string home=step==Step.Empty?Path.Combine(p.Home,"empty-"+Guid.NewGuid().ToString("N")):p.Home;
            si.EnvironmentVariables.Clear();
            foreach(var kv in EnvironmentFor(p.Env,home))si.EnvironmentVariables[kv.Key]=kv.Value;
            using(var proc=Process.Start(si)){
                try{
                    proc.StandardInput.Close();
                    var output=new Buffer(proc.StandardOutput);var error=new Buffer(proc.StandardError);
                    var a=new Thread(output.Drain){IsBackground=true};
                    var b=new Thread(error.Drain){IsBackground=true};
                    a.Start();b.Start();
                    int timeout=step==Step.Login?180000:step==Step.Usage?25000:9000;
                    var timer=Stopwatch.StartNew();
                    while(!proc.WaitForExit(150)){
                        if(p.Cancelled)throw new OperationCanceledException();
                        if(timer.ElapsedMilliseconds>timeout)throw new TimeoutException();
                    }
                    if(p.Cancelled)throw new OperationCanceledException();
                    if(!a.Join(1500) || !b.Join(1500) || output.Value==null || error.Value==null)throw new IOException();
                    return new Reply(proc.ExitCode,output.Value,error.Value);
                }finally{
                    try{if(!proc.HasExited)proc.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                }
            }
        }
        internal static List<Quota> Run(ProfileRun p,out string status){
            string exe=Antigravity.Executable();
            if(exe==null){status="Antigravity CLI をインストールしてください";return new List<Quota>();}
            return Read(p.Login,step=>Execute(p,exe,step),
                ()=>p.Show("ブラウザーでこの枠に追加する Google アカウントを選び、Antigravity にログインしてください。","",""),
                id=>p.Identify(id),out status);
        }
    }
}
