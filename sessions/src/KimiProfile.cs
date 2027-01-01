using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    // Kimi Code 2.11.1. KIMI_CODE_HOME isolates both configuration and OAuth.
    // Sessions never reads, copies or supplies a Kimi token, and never queries the main plan cache.
    internal static class KimiProfile
    {
        const string LoginNeeded="Kimi のログインを確認してください";
        const string NoUsage="Kimi の契約枠を確認できません";
        const string LoginUrl="Opening browser for Kimi device login: ";
        const string LoginCode="If the browser did not open, paste the URL above and enter code: ";

        internal static Dictionary<string,string> EnvironmentFor(IDictionary<string,string> basic,string home,bool usage){
            var env=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var pair in basic){
                if(Regex.IsMatch(pair.Key,@"\A(?:KIMI|MOONSHOT|NODE_|BUN_|OPENAI_|ANTHROPIC_|BROWSER|ELECTRON_|GIT_|SSH_)",RegexOptions.IgnoreCase))continue;
                env[pair.Key]=pair.Value;
            }
            env["HOME"]=env["USERPROFILE"]=home;
            env["HOMEDRIVE"]=home.Substring(0,2);env["HOMEPATH"]=home.Substring(2);
            env["APPDATA"]=Path.Combine(home,@"AppData\Roaming");
            env["LOCALAPPDATA"]=Path.Combine(home,@"AppData\Local");
            env["XDG_CONFIG_HOME"]=Path.Combine(home,".config");
            env["KIMI_CODE_HOME"]=Path.Combine(home,".kimi-code");
            env["KIMI_CODE_NO_AUTO_UPDATE"]="1";
            env["KIMI_DISABLE_TELEMETRY"]="1";
            // Only this CLI process, in the empty directory checked in Run. No persistent trust.
            if(usage)env["KIMI_CODE_TRUST_WORKSPACE"]="1";
            return env;
        }
        static bool Ordinary(FileSystemInfo info){
            return info.Exists && (info.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0;
        }
        internal static bool SafeFolder(string dir){
            if(!Regex.IsMatch(dir??"",@"\A[A-Za-z]:[\\/]"))return false;
            for(var d=new DirectoryInfo(dir);d!=null;d=d.Parent)if(!Ordinary(d))return false;
            return true;
        }
        internal static bool HasProfile(string home){
            string dir=Path.Combine(home,".kimi-code");
            string credentials=Path.Combine(dir,"credentials");
            if(!SafeFolder(credentials))return false;
            var config=new FileInfo(Path.Combine(dir,"config.toml"));
            return Ordinary(config) && config.Length>0 && new DirectoryInfo(credentials).EnumerateFiles("kimi-code*.json")
                .Any(f=>Regex.IsMatch(f.Name,@"\Akimi-code(?:-env-[a-f0-9]+)?\.json\z") && Ordinary(f) && f.Length>0);
        }
        internal static string VerificationLink(string line){
            if(line==null || line.Length>2048 || !line.StartsWith(LoginUrl,StringComparison.Ordinal))return "";
            var s=line.Substring(LoginUrl.Length);
            Uri url;
            if(!Regex.IsMatch(s,@"\Ahttps://(?:(?:www|auth)\.)?kimi\.(?:ai|com)/[a-zA-Z0-9._~%/?&+=:-]+\z") ||
               !Uri.TryCreate(s,UriKind.Absolute,out url) || url.Port!=443 || url.UserInfo!="" || url.IsLoopback ||
               Regex.IsMatch(s,@"%(?:00|0a|0d|5c)",RegexOptions.IgnoreCase))return "";
            return s;
        }
        internal static string VerificationCode(string line){
            if(line==null || !line.StartsWith(LoginCode,StringComparison.Ordinal))return "";
            string code=line.Substring(LoginCode.Length);
            return Regex.IsMatch(code,@"\A[A-Za-z0-9-]{4,24}\z")?code:"";
        }
        static bool Login(ProfileRun p,string exe){
            if(!p.Login || p.Cancelled)return false;
            p.Show("Kimi の公式ログインを準備しています。","","");
            var si=new ProcessStartInfo(exe,"login --region global"){
                WorkingDirectory=p.Work,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8
            };
            si.EnvironmentVariables.Clear();
            foreach(var kv in EnvironmentFor(p.Env,p.Home,false))si.EnvironmentVariables[kv.Key]=kv.Value;
            object gate=new object();
            string link="",code="";
            bool shown=false,success=false,invalid=false;
            using(var proc=new Process{StartInfo=si}){
                proc.OutputDataReceived+=delegate{};
                proc.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e){
                    string line=e.Data;
                    if(line==null)return;
                    lock(gate){
                        if(line.StartsWith(LoginUrl,StringComparison.Ordinal)){
                            link=VerificationLink(line);invalid|=link=="";
                        }else if(line.StartsWith(LoginCode,StringComparison.Ordinal)){
                            code=VerificationCode(line);
                        }else if(line.StartsWith("Logged in to ",StringComparison.Ordinal))success=true;
                    }
                };
                if(!proc.Start())return false;
                try{
                    proc.StandardInput.Close();proc.BeginOutputReadLine();proc.BeginErrorReadLine();
                    var clock=Stopwatch.StartNew();
                    while(!proc.WaitForExit(150)){
                        if(p.Cancelled || clock.Elapsed.TotalMinutes>=10)return false;
                        lock(gate){
                            if(invalid)return false;
                            if(!shown && link!="" && (code!="" || clock.Elapsed.TotalSeconds>=5)){
                                p.Show("ブラウザーで追加する Kimi アカウントを確認し、許可してください。画面が開かない場合はログインのリンクを押します。",link,code);
                                shown=true;
                            }
                        }
                    }
                    proc.WaitForExit();
                    lock(gate)return !p.Cancelled && !invalid && proc.ExitCode==0 && success && link!="";
                }finally{try{if(!proc.HasExited)proc.Kill();}catch(InvalidOperationException){}}
            }
        }
        internal static string Blocked(string screen){
            if(screen.Contains("Trust this project") || screen.Contains("Trust and continue") ||
                screen.Contains("信任这个工作区") || screen.Contains("信任并继续"))
                return "Kimi の連携用フォルダーを確認してください";
            if(screen.Contains("/login or /provider") || screen.Contains("/login 或 /provider") ||
                screen.Contains("Not logged in") || screen.Contains("Please log in") || screen.Contains("Sign in to Kimi") ||
                screen.Contains("请登录") || screen.Contains("登录 Kimi"))return LoginNeeded;
            if(screen.Contains("No usage data available") || screen.Contains("没有用量数据"))return NoUsage;
            return "";
        }
        internal static List<Quota> Run(ProfileRun p,out string status){
            status=LoginNeeded;
            var empty=new List<Quota>();
            if(p.Cancelled)return empty;
            string exe=Kimi.Executable();
            if(exe==null){status="Kimi Code CLI が見つかりません";return empty;}
            if(!SafeFolder(p.Home) || !SafeFolder(p.Work) || Directory.EnumerateFileSystemEntries(p.Work).Any()){
                status="Kimi の連携用フォルダーを確認してください";return empty;
            }
            string dir=Path.Combine(p.Home,".kimi-code");
            if(Directory.Exists(dir) && !SafeFolder(dir))return empty;
            if(p.Login && !Login(p,exe))return empty;
            if(p.Cancelled || !HasProfile(p.Home))return empty;
            if(p.Login)p.Connected=true;
            if(p.Login)p.Show("Kimi の利用枠を確認しています。","","");
            var result=Kimi.ReadStable(()=>Kimi.ProfileStamp(dir),()=>{
                var x=new Kimi.Reading();
                x.Items=ReadUsage(p,exe,out x.Status);
                return x;
            },()=>p.Cancelled?"":KimiMembership.Read(exe,p.Work,EnvironmentFor(p.Env,p.Home,false)));
            status=result.Status;
            return p.Cancelled?empty:result.Items;
        }
        static List<Quota> ReadUsage(ProfileRun p,string exe,out string status){
            var empty=new List<Quota>();
            status=NoUsage;
            if(p.Cancelled || !HasProfile(p.Home) || !SafeFolder(p.Work) || Directory.EnumerateFileSystemEntries(p.Work).Any())return empty;
            using(var term=new QuotaTerminal(exe,"",p.Work,EnvironmentFor(p.Env,p.Home,true))){
                var clock=Stopwatch.StartNew();
                var screen=new QuotaScreen();
                int phase=0;
                long start=0,first=0;
                while(!p.Cancelled && term.Running && clock.ElapsedMilliseconds<25000){
                    Thread.Sleep(100);screen.Feed(term.Read());
                    string reply=screen.Reply();
                    if(reply!="")term.Write(reply);
                    string text=screen.Text.Replace('\u00a0',' ');
                    string refusal=Blocked(text);
                    if(refusal!=""){status=refusal;return empty;}
                    long now=clock.ElapsedMilliseconds;
                    if(phase==0 && now>=1000 && Kimi.Ready(text)){
                        foreach(char c in "/usage"){
                            if(p.Cancelled)return empty;
                            term.Write(c.ToString());Thread.Sleep(125);
                        }
                        phase=1;start=clock.ElapsedMilliseconds;
                    }else if(phase==1){
                        if(now-start>4500)return empty;
                        // A slash command that is not in the built-in menu may be sent as a prompt.
                        if(!p.Cancelled && now-start>=350 && Kimi.UsageMenu(text)){term.Write("\r");phase=2;}
                    }else if(phase==2){
                        var list=Kimi.Parse(text);
                        if(list.Count==0)continue;
                        if(first==0)first=now;
                        if(now-first>=850 && !p.Cancelled && HasProfile(p.Home)){
                            status="Kimi Code ・ 自動取得";return list;
                        }
                    }
                }
            }
            return empty;
        }
    }
}
