using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    // Read the official CLI's /usage window when the JSON status omits the plan.
    // Never approve trust, settings or authentication. No prompt or command-line fallback.
    internal static class AgInteractive
    {
        const RegexOptions Flags=RegexOptions.IgnoreCase|RegexOptions.Multiline|RegexOptions.CultureInvariant;
        static bool One(string s,string pattern){return Regex.Matches(s,pattern,Flags).Count==1;}
        static bool Eligible(string s)
        {
            return !String.IsNullOrEmpty(s) && s.Length<=16384 &&
                !Regex.IsMatch(s,@"\b(?:trust|allow|permission|login|sign in|log in|confirm|proceed|authorize|update|privacy|terms|install|accept|error|failed|setup|approve|approval|loading|connecting|unavailable|upgrade)\b",Flags);
        }
        internal static bool Ready(string s)
        {
            return Eligible(s) && One(s,@"Antigravity CLI +v?\d+\.") && One(s,@"\bAntigravityMonitor\b") &&
                One(s,@"^[ │┃║|]*\? for shortcuts\b") && One(s,@"^ *>") &&
                One(s,@"^ *> [a-z]{2,16} [^\n]{0,48}\bmode\b[^\n]{0,48}\bcommands\b[^\n]{0,32}\bshift\+tab\b[^\n]{0,22}$");
        }
        internal static bool Menu(string s)
        {
            // Both the exact typed input and the sole selected native command must be visible.
            return Eligible(s) && One(s,@"^ *> /usage *$") &&
                One(s,@"^ *> /usage +View model quota usage[. ]*$") && One(s,@"\bEnter select\b") &&
                Regex.Matches(s,@"^ *>",Flags).Count==2 && Regex.Matches(s,@"/usage\b",Flags).Count==2;
        }
        internal static string Parse(string s)
        {
            if(!Eligible(s) || !One(s,@"^[ │┃║|]*Plan[ ]{2,}\S") || !One(s,@"\bEsc close\b") ||
               !Regex.IsMatch(s,@"\bquotas?\b",Flags) || !Regex.IsMatch(s,@"\bremaining\b",Flags) ||
               !Regex.IsMatch(s,@"\b(?:100|[0-9]{1,2})(?:\.[0-9]+)?%",Flags))return "";
            var m=Regex.Match(s,@"^[ │┃║|]*Plan[ ]{2,}(Google AI (?:Free|Plus|Pro(?: Trial)?|Ultra)|Gemini Team)[ │┃║|]*$",Flags);
            return m.Success?Antigravity.Tier(m.Groups[1].Value):"";
        }
        static bool Safe(string exe,string folder)
        {
            var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(String.IsNullOrEmpty(local) || !Regex.IsMatch(local,@"^[A-Za-z]:\\") ||
                !String.Equals(Path.Combine(local,"AIUsageBar","Sessions","AntigravityMonitor"),folder,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Antigravity.Executable(),exe,StringComparison.OrdinalIgnoreCase) || exe==null ||
                new DriveInfo(Path.GetPathRoot(local)).DriveType!=DriveType.Fixed)return false;
            for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)
                if(!d.Exists || (d.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            return Directory.GetFileSystemEntries(folder).Length==0;
        }
        static string Read(QuotaTerminal terminal,QuotaScreen screen)
        {
            screen.Feed(terminal.Read());
            string reply=screen.Reply();
            if(reply!="")terminal.Write(reply);
            return screen.Text.Replace('\u00a0',' ');
        }
        internal static string Probe(string exe,string folder)
        {
            try
            {
                if(!Safe(exe,folder))return "";
                using(var t=new QuotaTerminal(exe,"--no-server",folder))
                {
                    var screen=new QuotaScreen();
                    var clock=Stopwatch.StartNew();
                    int stage=0;
                    long since=0;
                    while(t.Running && clock.ElapsedMilliseconds<15500)
                    {
                        Thread.Sleep(100);
                        string s=Read(t,screen);
                        long now=clock.ElapsedMilliseconds;
                        if(stage==0 && now>=2000 && Ready(s))
                        {
                            if(!Safe(exe,folder) || !t.Running || !Ready(Read(t,screen)))return "";
                            foreach(char c in "/usage"){t.Write(c.ToString());Thread.Sleep(100);}
                            since=clock.ElapsedMilliseconds;
                            stage=1;
                        }
                        else if(stage==1)
                        {
                            if(now-since>2400 || !Eligible(s))return "";
                            if(now-since<400 || !Menu(s))continue;
                            Thread.Sleep(350);
                            if(!Safe(exe,folder) || !t.Running || Read(t,screen)!=s)return "";
                            t.Write("\r");
                            stage=2;
                        }
                        else if(stage==2)
                        {
                            string tier=Parse(s);
                            if(tier=="")continue;
                            Thread.Sleep(400);
                            return t.Running && Parse(Read(t,screen))==tier?tier:"";
                        }
                        else if(now>6000)return "";
                    }
                }
            }
            catch(Exception) { /* Preserve the successful JSON quotas if the terminal is unavailable. */ }
            return "";
        }
    }
}
