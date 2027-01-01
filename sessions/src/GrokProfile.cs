using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    // Grok Build's supplied user guide, chapters 02/05/17. Only the CLI owns
    // auth.json and the OAuth callback. Never reuse an existing leader or token.
    internal static class GrokProfile
    {
        static string Root(ProfileRun p){return Path.Combine(p.Home,".grok");}
        internal static string Socket(ProfileRun p){
            return " --leader-socket \""+Path.Combine(Root(p),"leader-sessions.sock")+"\"";
        }
        internal static bool HomeMatches(string json,string expected){
            try{
                string actual=Feeds.Get(Feeds.Parse(json),"grok_home") as string;
                return !String.IsNullOrEmpty(actual) && String.Equals(actual.TrimEnd('\\'),expected.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
            }catch{return false;}
        }
        static bool Present(string file){
            var f=new FileInfo(file);
            return f.Exists && (f.Attributes & FileAttributes.ReparsePoint)==0 && f.Length>0;
        }
        // All executable arguments are literals, except the app-generated socket.
        // Discard sign-in text; never record an authorization URL or raw error.
        static int Execute(ProfileRun p,string exe,string args,int seconds,out string json,out bool dashboard){
            json="";dashboard=false;
            if(p.Cancelled)return -1;
            var options=new ProcessStartInfo(exe,args+Socket(p)){
                WorkingDirectory=p.Work,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            options.EnvironmentVariables.Clear();
            foreach(var pair in p.Env)options.EnvironmentVariables[pair.Key]=pair.Value;
            using(var child=new Process{StartInfo=options}){
                var capture=new StringBuilder();
                bool shell=false,over=false;
                int ended=0;
                child.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs line){
                    if(line.Data==null){Interlocked.Increment(ref ended);return;}
                    if(args=="login --oauth")return;
                    if(capture.Length+line.Data.Length>65536)over=true;
                    if(!over)capture.AppendLine(line.Data);
                };
                child.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs line){
                    if(line.Data==null){Interlocked.Increment(ref ended);return;}
                    if(line.Data.IndexOf("Run /usage inside grok",StringComparison.OrdinalIgnoreCase)>=0)shell=true;
                };
                if(p.Cancelled || !child.Start())return -1;
                try{
                    child.BeginOutputReadLine();child.BeginErrorReadLine();
                    var elapsed=Stopwatch.StartNew();
                    while(!child.WaitForExit(120))if(p.Cancelled || elapsed.Elapsed.TotalSeconds>seconds)return -1;
                    if(!SpinWait.SpinUntil(()=>Interlocked.CompareExchange(ref ended,0,0)==2,1500) || over || p.Cancelled)return -1;
                    dashboard=shell && args=="usage --json" && child.ExitCode==1;
                    if(child.ExitCode==0)json=capture.ToString();
                    return child.ExitCode;
                }finally{
                    try{if(!child.HasExited){child.Kill();child.WaitForExit(1200);}}catch{}
                }
            }
        }
        internal static List<Quota> Parse(string json,DateTime now,out string status){
            var empty=new List<Quota>();
            status="Grok の利用枠を確認できません";
            try{
                var data=Feeds.Parse(json);
                var code=Feeds.Get(data,"status") as string;
                if(code!="ok"){
                    if(code=="managedByTeam")status="管理画面でのみ確認できます";
                    else if(code=="apiKey" || code=="modelEndpoint" || code=="selfMetered" || code=="noBillingData")
                        status="この契約では利用枠が提供されていません";
                    return empty;
                }
                object reported=Feeds.Get(data,"period");
                string period=reported as string;
                if((reported!=null && period==null) || Feeds.Get(data,"partialFailure")!=null)return empty;
                string caption=period=="weekly"?"週間":period=="monthly"?"月間":period=="daily"?"日間":period==null?"契約枠":"";
                if(caption=="")return empty;
                double used=Feeds.Number(Feeds.Get(data,"usedPercent"));
                if(used<0 || used>100)return empty;
                DateTime reset=DateTime.MinValue;
                object stamp=Feeds.Get(data,"resetsAt");
                if(stamp!=null){
                    DateTimeOffset when;
                    string iso=stamp as string;
                    // Convert explicit offsets on the wire, never the PC's assumed zone.
                    if(iso==null || !Regex.IsMatch(iso,@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,9})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z"))return empty;
                    iso=Regex.Replace(iso,@"(\.[0-9]{7})[0-9]+","$1");
                    if(!DateTimeOffset.TryParseExact(iso,new[]{"yyyy-MM-dd'T'HH:mm:ssK","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"},
                        CultureInfo.InvariantCulture,DateTimeStyles.None,out when) || when.UtcDateTime<=now)return empty;
                    reset=when.UtcDateTime;
                }
                status="Grok の利用枠を取得しました";
                return new List<Quota>{new Quota{Provider="Grok",Label=caption,Remaining=100-used,Utc=now,ResetUtc=reset,Detail="Grok Build usage"}};
            }catch{return empty;}
        }
        internal static List<Quota> Run(ProfileRun p,out string status){
            var empty=new List<Quota>();
            string exe=Allowance.Executable(false);
            status="Grok CLI をインストールしてください";
            if(exe==null)return empty;
            status="Grok の専用フォルダーを確認できません";
            if(p.Cancelled || Directory.EnumerateFileSystemEntries(p.Work).Any())return empty;
            var root=Directory.CreateDirectory(Root(p));
            for(var d=root;d!=null;d=d.Parent)if((d.Attributes&FileAttributes.ReparsePoint)!=0)return empty;
            foreach(var name in p.Env.Keys.Where(k=>k.StartsWith("GROK_",StringComparison.OrdinalIgnoreCase) ||
                k.StartsWith("XAI_",StringComparison.OrdinalIgnoreCase) || k.StartsWith("CURSOR_",StringComparison.OrdinalIgnoreCase)).ToArray())
                p.Env.Remove(name);
            p.Env["GROK_HOME"]=root.FullName;
            p.Env["GROK_DISABLE_AUTOUPDATER"]="1";
            string auth=Path.Combine(root.FullName,"auth.json");
            if(p.Login && File.Exists(auth))return empty;
            if(!p.Login && !Present(auth)){status=Allowance.Login;return empty;}
            string json;bool dashboard;
            if(Execute(p,exe,"du --json",10,out json,out dashboard)!=0 || !HomeMatches(json,root.FullName))return empty;
            if(p.Login){
                status="Grok のログインが完了しませんでした";
                p.Env.Remove("NO_OPEN_BROWSER");
                p.Show("ブラウザーの Grok で、追加するアカウントを確認してログインしてください。","","");
                if(Execute(p,exe,"login --oauth",300,out json,out dashboard)!=0 || !Present(auth))return empty;
                p.Connected=true;
                p.Show("Grok の利用枠を確認しています。","","");
            }
            if(p.Cancelled || !Present(auth)){status=Allowance.Login;return empty;}
            p.Env["NO_OPEN_BROWSER"]="1";
            status="Grok の接続を確認してください";
            if(Execute(p,exe,"usage --json",20,out json,out dashboard)==0)return Parse(json,DateTime.UtcNow,out status);
            // The official shell route asks to use /usage in the dashboard.
            if(!dashboard || p.Cancelled || !Present(auth))return empty;
            return Allowance.Probe(false,p,out status);
        }
    }
}
