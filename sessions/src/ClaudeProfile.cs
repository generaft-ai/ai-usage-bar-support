using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal static class ClaudeProfile
    {
        internal static bool Status(string json,string dir,bool expectLogin,out string owner){
            owner="";
            try{
                var m=Feeds.Parse(json);
                var actual=Feeds.Get(m,"configDirectory") as string;
                if(String.IsNullOrWhiteSpace(actual) || !String.Equals(actual.TrimEnd('\\'),dir,StringComparison.OrdinalIgnoreCase)
                    || !Object.Equals(Feeds.Get(m,"loggedIn"),expectLogin))return false;
                var mode=Feeds.Get(m,"authMethod") as string;
                if(!expectLogin)return mode=="none";
                if(mode!="claude.ai")return false;
                string user=Feeds.Get(m,"email") as string;
                if(String.IsNullOrWhiteSpace(user) || user.Length>320)return false;
                owner=user.Trim().ToLowerInvariant()+"\n"+(Feeds.Get(m,"orgId") as string??"");
                return true;
            }catch{return false;}
        }
        internal static bool Command(ProfileRun p,string exe,bool start,bool expectLogin,out string owner){
            owner="";
            if((p!=null && p.Cancelled) || (start && (p==null || !p.Login)))return false;
            var info=new ProcessStartInfo(exe,Allowance.ClaudeArgs+(start?" auth login --claudeai":" auth status --json")){
                WorkingDirectory=p==null?Allowance.DirectoryFor(true):p.Work,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true,
                StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8
            };
            if(p!=null){
                info.EnvironmentVariables.Clear();
                foreach(var x in p.Env)info.EnvironmentVariables[x.Key]=x.Value;
            }
            using(var proc=new Process{StartInfo=info}){
                var result=new StringBuilder();
                proc.ErrorDataReceived+=delegate{};
                proc.OutputDataReceived+=(s,e)=>{if(!start && e.Data!=null && result.Length<=32768)result.AppendLine(e.Data);};
                if(!proc.Start())return false;
                try{
                    proc.BeginOutputReadLine();proc.BeginErrorReadLine();proc.StandardInput.Close();
                    var time=Stopwatch.StartNew();
                    while(!proc.WaitForExit(150)){
                        if((p!=null && p.Cancelled) || time.Elapsed.TotalSeconds>(start?300:16))return false;
                    }
                    proc.WaitForExit();
                    if(start)return proc.ExitCode==0;
                    return proc.ExitCode==(expectLogin?0:1) && result.Length<=32768 &&
                        Status(result.ToString(),p==null?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude"):p.Env["CLAUDE_CONFIG_DIR"],expectLogin,out owner);
                }finally{try{if(!proc.HasExited)proc.Kill();}catch{}}
            }
        }
        internal static List<Quota> Run(ProfileRun p,out string status){
            var empty=new List<Quota>();
            var exe=Allowance.Executable(true);
            status="Claude Code の公式 CLI が見つかりません。";
            if(exe==null)return empty;
            string dir=Path.Combine(p.Home,".claude"),id,verify;
            if(Directory.Exists(dir) && (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return empty;
            p.Env["CLAUDE_CONFIG_DIR"]=dir;
            p.Env["DISABLE_AUTOUPDATER"]="1";
            p.Env["DISABLE_TELEMETRY"]="1";
            if(p.Login){
                status="専用の Claude Code 保存先を確認できません。公式 CLI を更新してください。";
                if(!Command(p,exe,false,false,out id))return empty;
                status="Claude のログインが完了しませんでした。";
                p.Show("ブラウザーで追加する Claude のアカウントを選び、Claude Code のログインを許可してください。","","");
                if(!Command(p,exe,true,false,out id))return empty;
                p.Show("ログインした Claude の利用枠を確認しています。","","");
            }
            status=Allowance.Login;
            if(!Command(p,exe,false,true,out id))return empty;
            p.Identify(id);
            p.Connected=true;
            var list=Allowance.Probe(true,p,out status);
            if(list.Count>0 && (!Command(p,exe,false,true,out verify) || verify!=id)){
                p.Changed=true;return empty;
            }
            return list;
        }
        // Match only known setup screens. Never send unverified keystrokes to
        // a conversation, an authorization screen or a terms-of-use dialog.
        internal static int Setup(string s){
            if(s.Contains("Choose the text style that looks best with your terminal") &&
                s.Contains("Dark mode") && s.Contains("Light mode"))return 1;
            if(s.Contains("Security notes:") && s.Contains("Press Enter to continue") &&
                s.Contains("Claude"))return 2;
            if((s.Contains("Do you trust") || s.Contains("Is this a project you created")) &&
                Regex.IsMatch(s,@"(?im)^[ \t]*[>❯]\s*1\.\s+Yes, I trust this folder") && s.Contains("No, exit"))return 3;
            return 0;
        }
    }
}
