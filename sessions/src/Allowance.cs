using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    // Only the built-in usage command is entered. No prompts, URLs, or raw screen content are persisted.
    internal static class Allowance
    {
        internal const string Login="ログインが必要です";
        internal const string Trust="連携用フォルダーの初回確認が必要です";
        internal const string Unavailable="利用枠を取得できませんでした";
        internal const string ClaudeArgs="--safe-mode --strict-mcp-config --no-chrome";
        static string Home { get {return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);} }
        internal static string Executable(bool claude)
        {
            var app=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var paths=claude ? new[]{Path.Combine(app,@"npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe"),
                Path.Combine(Home,@".local\bin\claude.exe")} : new[]{Path.Combine(Home,@".grok\bin\grok.exe")};
            return paths.FirstOrDefault(p=>Path.IsPathRooted(p) && !p.StartsWith(@"\\") && File.Exists(p));
        }
        internal static bool GrokConfigured()
        {
            // Check existence only. Authentication and token refresh stay with the official CLI.
            return File.Exists(Path.Combine(Home,@".grok\auth.json"));
        }
        internal static string DirectoryFor(bool claude)
        {
            var folder=Path.Combine(Feeds.Root,claude?"ClaudeMonitor":"GrokMonitor");
            var dir=Directory.CreateDirectory(folder);
            for(var d=dir;d!=null;d=d.Parent)
                if((d.Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException();
            return folder;
        }

        static string ResetString(string row)
        {
            var m=Regex.Match(row,@"\AResets:?\s+((?:[A-Za-z]{3,9}\s+\d{1,2},?\s+)?\d{1,2}(?::\d\d)?(?:[ap]m)?(?:\s+\([A-Za-z_]+(?:/[A-Za-z_]+)?\))?)\z",RegexOptions.IgnoreCase);
            return m.Success?" ・ リセット "+m.Groups[1].Value:"";
        }
        // The shell route prints "Resets: January 5, 09:45" without any
        // time zone or year. Validate the calendar on a leap year and carry
        // only the month, day and time, even on machines in a different zone.
        static string GrokClock(string row)
        {
            var m=Regex.Match(row,@"\AResets:?\s+([A-Za-z]{3,9}\s+[0-9]{1,2},\s+[0-9]{1,2}:[0-9]{2})\z",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            DateTime display;
            return m.Success && DateTime.TryParseExact("2000 "+m.Groups[1].Value,
                new[]{"yyyy MMM d, H:mm","yyyy MMMM d, H:mm"},CultureInfo.InvariantCulture,DateTimeStyles.AllowInnerWhite,out display)
                ? display.ToString("M/d HH:mm",CultureInfo.InvariantCulture) : "";
        }
        // Use a countdown only when the CLI spells out a known time zone. Other
        // locales/DST-sensitive zones keep their original label without a guess.
        internal static DateTime ClaudeReset(string row,DateTime now)
        {
            return CalendarReset(row,now,TimeSpan.FromHours(169));
        }
        static DateTime CalendarReset(string row,DateTime now,TimeSpan maximum)
        {
            var m=Regex.Match(row??"",@"(?i)^Resets:?\s+(?:([A-Za-z]{3,9})\s+([0-9]{1,2}),?\s+)?([0-9]{1,2})(?::([0-9]{2}))?(am|pm)?\s+\((Asia/Tokyo|UTC|Etc/UTC)\)$");
            if(!m.Success)return DateTime.MinValue;
            int offset=m.Groups[6].Value.Equals("Asia/Tokyo",StringComparison.OrdinalIgnoreCase)?9:0;
            var local=now.AddHours(offset);
            int hour=int.Parse(m.Groups[3].Value,CultureInfo.InvariantCulture);
            int minutes=m.Groups[4].Success?int.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture):0;
            if(hour>23 || minutes>59)return DateTime.MinValue;
            if(m.Groups[5].Success)
            {
                if(hour<1 || hour>12)return DateTime.MinValue;
                hour=hour%12+(m.Groups[5].Value.Equals("pm",StringComparison.OrdinalIgnoreCase)?12:0);
            }
            if(!m.Groups[1].Success)
            {
                var reset=local.Date.AddHours(hour).AddMinutes(minutes);
                if(reset<=local)reset=reset.AddDays(1);
                return reset-local>TimeSpan.FromHours(6)?DateTime.MinValue:reset.AddHours(-offset);
            }
            for(int y=local.Year;y<=local.Year+1;y++)
            {
                DateTime day;
                if(!DateTime.TryParseExact(y.ToString(CultureInfo.InvariantCulture)+" "+m.Groups[1].Value+" "+m.Groups[2].Value,
                    new[]{"yyyy MMM d","yyyy MMMM d"},CultureInfo.InvariantCulture,DateTimeStyles.None,out day))continue;
                var reset=DateTime.SpecifyKind(day.AddHours(hour).AddMinutes(minutes),DateTimeKind.Utc);
                if(reset>local && reset-local<=maximum)return reset.AddHours(-offset);
            }
            return DateTime.MinValue;
        }
        // Grok /usage and Kimi Code can give a countdown, a zoned time,
        // or no reset at all. Interpret just the current meter's own suffix.
        // An unlabeled clock or a date without a time zone is never a UTC instant.
        internal static DateTime WindowReset(string row,DateTime now,string label)
        {
            if(String.IsNullOrWhiteSpace(row) || row.Length>128)return DateTime.MinValue;
            row=row.Trim(' ','\t','·','•','|','│');
            if(row.StartsWith("(") && row.EndsWith(")"))row=row.Substring(1,row.Length-2).Trim();
            var maximum=TimeSpan.FromHours(label=="5時間"?6:label=="日間"?25:label=="週間" || label=="7日"?169:745);
            const RegexOptions flags=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
            bool chinese=row.EndsWith("后重置",StringComparison.Ordinal);
            var interval=chinese?row.Substring(0,row.Length-3).TrimEnd():Regex.Replace(row,@"\Aresets?:?\s+in\s+","",flags);
            var duration=Regex.Match(interval,@"\A"+
                @"(?:([0-9]{1,2})\s*(?:days?|d|天)\s*)?(?:([0-9]{1,3})\s*(?:hours?|h|小时)\s*)?"+
                @"(?:([0-9]{1,4})\s*(?:minutes?|mins?|m|分钟)\s*)?(?:([0-9]{1,4})\s*(?:seconds?|secs?|s|秒)\s*)?\z",flags);
            if(interval!=row && duration.Success){
                var part=duration.Groups;
                Func<int,int> value=i=>part[i].Success?Int32.Parse(part[i].Value,CultureInfo.InvariantCulture):0;
                int d=value(1),h=value(2),m=value(3),s=value(4);
                if((part[1].Success && h>=24) || ((part[1].Success || part[2].Success) && m>=60) ||
                    ((part[1].Success || part[2].Success || part[3].Success) && s>=60))return DateTime.MinValue;
                var span=new TimeSpan(d,h,m,s);
                return span>TimeSpan.Zero && span<=maximum?now.Add(span):DateTime.MinValue;
            }
            var stamp=Regex.Match(row,@"\A(?:resets?:?\s+(?:at\s+)?|重置时间[:：]\s*)([0-9]{4}-[0-9]{2}-[0-9]{2}[ T][0-9]{2}:[0-9]{2}(?::[0-9]{2}(?:\.[0-9]{1,7})?)?(?:Z|[+-][0-9]{2}:[0-9]{2}))\z",flags);
            DateTimeOffset when;
            if(stamp.Success && DateTimeOffset.TryParseExact(stamp.Groups[1].Value.Replace(' ','T'),
                new[]{"yyyy-MM-dd'T'HH:mmK","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"},CultureInfo.InvariantCulture,DateTimeStyles.None,out when))
                return when.UtcDateTime>now && when.UtcDateTime-now<=maximum?when.UtcDateTime:DateTime.MinValue;
            var calendar=CalendarReset(row,now,maximum);
            return calendar>now && calendar-now<=maximum?calendar:DateTime.MinValue;
        }
        static string Plain(string s)
        {
            return s.Trim(' ','\t','\r','│','┃','|','\u00a0','║');
        }
        // Only a named usage section followed by a complete percentage can supply
        // a limit. Model-only labels retain the weekly history keys used since beta.6.
        internal static readonly string[] ClaudeModels={"Fable","Opus","Sonnet","Haiku","Mythos","Focus"};
        internal const string JointClaudeScope="Fable/Mythos";
        internal static readonly string[] JointClaudeNames=
            new[]{" or "," and ","/"," / "," & ","&"," + ","+","／"," または ","または"," と ","と"}
                .SelectMany(join=>new[]{"Fable"+join+"Mythos","Mythos"+join+"Fable"}).ToArray();
        // A joint limit must be explicit on one heading. Two separate model
        // meters, even with identical values, remain independent observations.
        internal static string ClaudeModelName(string name)
        {
            if(JointClaudeNames.Contains(name,StringComparer.OrdinalIgnoreCase))return JointClaudeScope;
            foreach(var model in ClaudeModels)
            {
                if(String.Equals(name,model,StringComparison.OrdinalIgnoreCase))return model;
                if(name.StartsWith(model+" ",StringComparison.OrdinalIgnoreCase) &&
                   Regex.IsMatch(name.Substring(model.Length+1),@"\A[0-9]+(?:\.[0-9]+)?\z"))
                    return model+name.Substring(model.Length);
            }
            return name;
        }
        static readonly Regex ClaudeHeading=new Regex(
            @"^Current\s+(session|day|week|month)(?:\s+\(([a-zA-Z0-9][a-zA-Z0-9 ._&+/,／またはと -]{0,39})\))?$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string ClaudeLabel(string row)
        {
            if(String.Equals(row,"Spend limit",StringComparison.OrdinalIgnoreCase))return "支出枠";
            var m=ClaudeHeading.Match(row);
            if(!m.Success)return "";
            string period=m.Groups[1].Value.ToLowerInvariant();
            string scope=Regex.Replace(m.Groups[2].Value.Trim(),@"(?i)\s+only$","");
            scope=Regex.Replace(scope,@"\s+"," ");
            string window=period=="session"?"5時間":period=="day"?"日間":period=="month"?"月間":"7日";
            if(scope=="" || String.Equals(scope,"all models",StringComparison.OrdinalIgnoreCase))return window;
            scope=ClaudeModelName(scope);
            return period=="week"?scope:scope+" "+window;
        }
        internal static List<Quota> Parse(bool claude,string input)
        {
            var list=new List<Quota>();
            var lines=input.Replace('\u00a0',' ').Split('\n').Select(Plain).Where(x=>x.Length!=0).ToArray();
            if(claude && !Regex.IsMatch(input,@"(?i)\bUsage\b")) return list;
            if(!claude && (!input.Contains("Usage limit") || input.Contains("Couldn't load usage") ||
                 input.Contains("Usage limits are managed by your team")))return list;
            for(int i=0;i+1<lines.Length;i++)
            {
                string label="";
                int meter=i+1;
                if(claude)
                {
                    label=ClaudeLabel(lines[i]);
                    if(label=="")continue;
                    // A wide meter can wrap before the amount. Never scan into the next section.
                    if(meter+1<lines.Length && Regex.IsMatch(lines[meter],@"^[\u2580-\u259F]+$"))meter++;
                }
                else
                {
                    var m=Regex.Match(lines[i],@"^(Weekly limit|Monthly limit|Usage|Daily limit)(?: \([^()\r\n]{1,60}\))?$");
                    if(!m.Success)continue;
                    label=m.Groups[1].Value=="Weekly limit"?"週間":m.Groups[1].Value=="Monthly limit"?"月間":m.Groups[1].Value=="Daily limit"?"日間":"契約枠";
                }
                var pct=Regex.Match(lines[meter],claude?
                   @"(?i)^[\s\u2580-\u259F]*([0-9]{1,3}(?:\.\d+)?)\s*%\s+(used|remaining|left)$":
                   @"^[\u2580-\u259F]{20,40}\s+([0-9]{1,3}(?:\.\d+)?)%$");
                if(!pct.Success)continue;
                double use;
                if(!Double.TryParse(pct.Groups[1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out use) || use<0 || use>100) continue;
                if(list.Any(x=>String.Equals(x.Label,label,StringComparison.OrdinalIgnoreCase)))continue;
                string resetLine=meter+1<lines.Length?lines[meter+1]:"";
                bool left=claude && !String.Equals(pct.Groups[2].Value,"used",StringComparison.OrdinalIgnoreCase);
                DateTime stamp=DateTime.UtcNow;
                var when=claude?ClaudeReset(resetLine,stamp):WindowReset(resetLine,stamp,label);
                string reset=(claude || when==DateTime.MinValue)?ResetString(resetLine):"";
                string clock=!claude && when==DateTime.MinValue?GrokClock(resetLine):"";
                if(clock!="")reset+="（タイムゾーンの記載なし）";
                list.Add(new Quota{Provider=claude?"Claude Code":"Grok",Label=label,Remaining=left?use:100-use,
                    Utc=stamp,ResetUtc=when,GrokResetClock=clock,Detail=(claude?"Claude Code":"Grok Build")+" /usage の表示値から計算"+reset});
            }
            return list;
        }

        static string Gate(string screen)
        {
            if(screen.Contains("I trust this folder") || screen.Contains("Trust this folder") || screen.Contains("Trust this directory") || screen.Contains("Do you trust the contents of this directory")) return Trust;
            if(screen.Contains("browser to finish") || screen.Contains("Sign in to Grok") || screen.Contains("login method") ||
               screen.Contains("Please run /login") || screen.Contains("Not logged in") ||
               screen.Contains("OAuth session expired") || screen.Contains("Please use /login")) return Login;
            if(screen.Contains("Usage limits are managed by your team") || screen.Contains("Please check your usage on"))return "管理画面でのみ確認できます";
            if(screen.Contains("Couldn't load usage") || screen.Contains("Failed to load usage") || screen.Contains("/usage is not available.") || screen.Contains("No billing data available."))return Unavailable;
            return null;
        }
        internal static bool Ready(bool claude,string screen)
        {
            if(Gate(screen)!=null)return false;
            return claude?screen.Contains("Claude Code") && screen.Contains("Safe mode") && Regex.IsMatch(screen,@"(?m)^\s*[>❯]\s")
                : Regex.IsMatch(screen,@"(?i)Dispatch a new agent|\+ New Agent") &&
                    Regex.IsMatch(screen,@"(?i)dispatch|worktree|open previous") &&
                    Regex.IsMatch(screen,@"(?m)^[ \t]*[│┃|║]?[ \t]*[>❯][ \t]*[│┃|║]?[ \t]*$");
        }
        internal static bool UsageMenu(bool claude,string screen)
        {
            if(Gate(screen)!=null)return false;
            // Both the entry and its command list must be present before pressing Return.
            if(!Regex.IsMatch(screen,@"(?m)^[ \t]*[│┃|║]?[ \t]*[>❯][ \t]*/usage[ \t]*[│┃|║]?[ \t]*$"))return false;
            return Regex.IsMatch(screen,claude?@"(?i)/usage\s+Show session cost, plan usage":
                @"(?im)[>❯][ \t]*/usage(?:[ \t]+\[[^]\r\n]{1,24}\])?[ \t]+(?:View (?:credit )?usage|Show (?:credit )?usage)");
        }
        internal static bool ShowSelected(string screen)
        {
            return Gate(screen)==null && Regex.IsMatch(screen,@"(?im)[>❯][ \t]*/usage[ \t]*[│┃|║]?[ \t]*$") &&
                Regex.IsMatch(screen,@"(?i)[>❯][ \t]*show[ \t]+View usage") &&
                Regex.IsMatch(screen,@"(?i)manage[ \t]+Manage billing") &&
                !Regex.IsMatch(screen,@"(?i)[>❯][ \t]*manage\b");
        }
        internal static List<Quota> Probe(bool claude,out string status)
        {
            return Probe(claude,null,out status);
        }
        internal static List<Quota> Probe(bool claude,ProfileRun profile,out string status)
        {
            status=Unavailable;
            var empty=new List<Quota>();
            var exe=Executable(claude);
            if(exe==null){status="対応する CLI が見つかりません";return empty;}
            if(!claude && profile==null && !GrokConfigured()){status=Login;return empty;}
            var cwd=profile==null?DirectoryFor(claude):profile.Work;
            if(Directory.EnumerateFileSystemEntries(cwd).Any()){status="連携専用フォルダーが空ではありません";return empty;}
            if(claude && profile==null && ClaudeGrokPlans.ObserveClaude(exe,cwd)){status=Login;return empty;}
            string args=claude?ClaudeArgs:"dashboard"+(profile==null?"":GrokProfile.Socket(profile));
            using(var t=new QuotaTerminal(exe,args,cwd,profile==null?null:profile.Env))
            {
                var terminal=new QuotaScreen();var clock=Stopwatch.StartNew();
                int phase=0,setup=0;long changed=0,first=-1,entered=0;
                var found=empty;
                try
                {
                    while(clock.ElapsedMilliseconds<23500 && t.Running && (profile==null || !profile.Cancelled))
                    {
                        Thread.Sleep(90);
                        string data=t.Read();
                        if(data.Length>0)
                        {
                            terminal.Feed(data);
                            changed=clock.ElapsedMilliseconds;
                            var reply=terminal.Reply();
                            if(reply.Length>0)t.Write(reply);
                        }
                        var screen=terminal.Text.Replace('\u00a0',' ');
                        if(claude && phase==0 && profile!=null && profile.Login){
                            int step=ClaudeProfile.Setup(screen);
                            if(step>0){
                                if(step>setup && clock.ElapsedMilliseconds-changed>300){
                                    if(step==3 && (profile.AcceptFolder==null || !profile.AcceptFolder() ||
                                        Directory.EnumerateFileSystemEntries(cwd).Any())){status=Trust;return empty;}
                                    if(profile.Cancelled)return empty;
                                    t.Write("\r");setup=step;
                                    clock.Restart();changed=0;
                                }
                                continue;
                            }
                        }
                        var reason=Gate(screen);
                        if(reason!=null){status=reason;return empty;}
                        long ms=clock.ElapsedMilliseconds;
                        if(phase==0 && ms>1000 && Ready(claude,screen))
                        {t.Write("/usage");phase=1;entered=ms;}
                        else if(phase==1)
                        {
                            if(ms-entered>4000){status="/usage コマンドを確認できません";return empty;}
                            if(ms-entered>=350 && UsageMenu(claude,screen))
                            {t.Write("\r");phase=2;entered=ms;}
                        }
                        else if(phase==2 && !claude && ms-entered>=400 && ShowSelected(screen))
                        {t.Write("\r");phase=3;entered=ms;}
                        else if(phase>=2)
                        {
                            var parsed=Parse(claude,screen);
                            if(parsed.Count!=0)
                            {
                                if(first<0)first=ms;
                                found=parsed;
                                if((ms-first>=1100 && ms-changed>280) || ms-first>=2500)
                                {
                                    if(!claude && profile==null)ClaudeGrokPlans.ObserveGrok(screen);
                                    status="取得済み";return found;
                                }
                            }
                        }
                    }
                    if(phase==0)status="CLI の起動画面を確認できません";
                    return empty;
                }
                finally
                {
                    if(t.Running)
                    {
                        try{
                            if(phase>0){t.Write("\x1b");Thread.Sleep(160);}
                            t.Write("\x03");Thread.Sleep(210);
                            if(t.Running)t.Write("\x03");
                        }catch(IOException){} catch(ObjectDisposedException){}
                    }
                }
            }
        }
    }
}
