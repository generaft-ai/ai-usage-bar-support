using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal static class Kimi
    {
        const string Login="ログインが必要です", Trust="連携用フォルダーの初回確認が必要です";
        static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
        static bool Local(string path) { return !String.IsNullOrEmpty(path) && Regex.IsMatch(path,@"^[a-zA-Z]:[\\/]"); }
        static bool Regular(FileSystemInfo info)
        {
            try { return info.Exists && (info.Attributes & FileAttributes.ReparsePoint)==0; }
            catch (Exception) { return false; }
        }
        static Map Metadata(string folder,string name)
        {
            try
            {
                var file=new FileInfo(Path.Combine(folder,name));
                if (!Regular(file) || (file.Attributes&FileAttributes.Offline)!=0 || file.Length>1048576) return null;
                using (var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                {
                    long length=stream.Length;
                    if (length<2 || length>1048576) return null;
                    var bytes=new byte[(int)length];
                    int n=0;
                    while (n<bytes.Length)
                    {
                        int count=stream.Read(bytes,n,bytes.Length-n);
                        if (count==0) return null;
                        n+=count;
                    }
                    if (stream.Length!=length) return null;
                    return Feeds.Parse(new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'));
                }
            }
            catch (Exception) { return null; }
        }
        static string Text(Map m,string key)
        {
            var s=Feeds.Clean(Feeds.Get(m,key) as string,96);
            if (Regex.IsMatch(s,@"(?i)(?:sk-[\w-]{10,}|github_pat_|bearer |password\s*[:=]|[a-z0-9_-]{42,})")) return "";
            return s;
        }
        static string ModelName(Map item,string key)
        {
            var s=Text(item,key);
            // "agent" is a mode in conversation-models.json, not a model ID.
            return Regex.IsMatch(s,@"\A[a-zA-Z0-9][a-zA-Z0-9_./:-]{0,79}\z") &&
                !String.Equals(s,"agent",StringComparison.OrdinalIgnoreCase)?s:"";
        }
        static DateTime Stamp(Map d,string key)
        {
            var v=Feeds.Get(d,key);
            if (v is long && (long)v>0 && (long)v<253402300799999L)
                return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds((long)v);
            DateTimeOffset dto;
            return DateTimeOffset.TryParse(v as string,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out dto)
                ? dto.UtcDateTime : DateTime.MinValue;
        }
        static string State(string state,DateTime when)
        {
            switch (state.ToLowerInvariant())
            {
                case "completed": case "done": case "finished": return "完了";
                case "aborted": case "interrupted": case "cancelled": case "canceled": return "中断";
                case "failed": case "blocked": case "error": case "waiting_for_input": case "waiting_for_approval": return "要確認";
                case "idle": case "ready": return "待機";
                case "working": case "pending": case "running": case "streaming": case "thinking":
                    if (when>=DateTime.UtcNow.AddMinutes(-5) && when<=DateTime.UtcNow.AddMinutes(2)) return "作業中";
                    break;
            }
            return "不明";
        }
        static string Context(Map data)
        {
            var max=Feeds.Get(data,"maxContextTokens");
            var left=Feeds.Get(data,"remainingContextTokens");
            if (!(max is int || max is long) || !(left is int || left is long)) return "";
            long total=Convert.ToInt64(max), remaining=Convert.ToInt64(left);
            if (total<=0 || remaining<0 || remaining>total) return "";
            return " ・ 会話の文脈残り "+remaining.ToString("N0")+" / "+total.ToString("N0")+" tokens（契約枠とは別）";
        }
        // A completed Desktop conversation can lack the context snapshot.
        // Use the latest recorded turn only for an existing, fully matching key.
        static Dictionary<string,DateTime> DesktopTurns(string root,HashSet<string> ids)
        {
            var latest=new Dictionary<string,DateTime>(StringComparer.Ordinal);
            string folder=Path.Combine(root,"daimon-share","daimon","agents","main","sessions","hosted-logical");
            try { if (!KimiProfile.SafeFolder(folder)) return latest; }
            catch (IOException) { return latest; }
            catch (UnauthorizedAccessException) { return latest; }
            var data=Metadata(folder,"turn-traces.v1.json");
            var traces=Feeds.Get(data,"traces") as object[];
            if (!Object.Equals(Feeds.Get(data,"version"),1) || traces==null) return latest;
            var limit=DateTime.UtcNow.AddMinutes(2);
            var formats=new[]{"yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"};
            foreach (var trace in traces.OfType<Map>())
            {
                string key=Feeds.Get(trace,"conversationKey") as string;
                if (key==null || !ids.Contains(key)) continue;
                string raw=Feeds.Get(trace,"createdAt") as string;
                DateTimeOffset time;
                if (String.IsNullOrEmpty(raw) || raw.Length>40 ||
                    !DateTimeOffset.TryParseExact(raw,formats,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out time) ||
                    time.UtcDateTime>limit) continue;
                DateTime last;
                if (!latest.TryGetValue(key,out last) || time.UtcDateTime>last) latest[key]=time.UtcDateTime;
            }
            return latest;
        }
        static IEnumerable<Row> Desktop(string root)
        {
            if (!Local(root) || !Regular(new DirectoryInfo(root))) yield break;
            string dir=Path.Combine(root,"kimi-agent");
            if (!Regular(new DirectoryInfo(dir))) yield break;
            var statuses=Metadata(dir,"conversation-statuses.json");
            var contexts=Metadata(dir,"conversation-context-usage.json");
            var titles=Metadata(dir,"conversation-titles.json");
            var models=Metadata(dir,"conversation-models.json");
            var work=Metadata(dir,"conversation-kimi-work-models.json");
            var ids=new HashSet<string>();
            foreach (var m in new[]{statuses,contexts,titles}) if (m!=null) ids.UnionWith(m.Keys);
            Dictionary<string,DateTime> activity=null;
            foreach (var key in ids)
            {
                // The prefix includes a workspace/account identifier. Keep only the local conversation ID.
                string id=key.Substring(key.LastIndexOf(':')+1);
                Guid guid;
                if (!Guid.TryParseExact(id,"D",out guid)) continue;
                var info=Feeds.Get(contexts,key) as Map;
                DateTime when=Stamp(info,"updatedAt");
                string detail="Kimi Desktop の最終記録";
                if (when==DateTime.MinValue)
                {
                    if (activity==null) activity=DesktopTurns(root,ids);
                    if (activity.TryGetValue(key,out when)) detail="Kimi Desktop の最終ターンの記録日時";
                }
                string title=Text(titles,key);
                string model=ModelName(info,"model");
                string effort=Row.NormalizeEffort(Text(info,"thinkingLevel"));
                string modelSource=model==""?"":"Kimi Desktop の会話記録";
                string effortSource=effort==""?"":"Kimi Desktop の会話記録";
                var choice=Feeds.Get(work,key) as Map;
                if(!Object.Equals(Feeds.Get(choice,"pendingRuntime"),true)){
                    string selected=ModelName(choice,"modelKey");
                    if(model==""){
                        model=selected!=""?selected:ModelName(models,key);
                        if(model!="")modelSource="会話の選択";
                    }
                    // A later change of model or a pending selection cannot
                    // describe the thinking setting used for this response.
                    if(effort=="" && selected!="" && selected==model){
                        effort=Row.NormalizeEffort(Text(choice,"thinkingLevel"));
                        if(effort!="")effortSource="会話の選択";
                    }
                }
                string state=State(Text(statuses,key),when);
                yield return new Row { Provider="Kimi",Id="desktop:"+id,Title=title!=""?title:"Kimi · "+id.Substring(0,8),
                    ModelSource=modelSource,Effort=effort,EffortSource=effortSource,
                    Model=model,State=state,Utc=when,Detail=detail+Context(info)+(Text(statuses,key).ToLowerInvariant()=="waiting_for_input"?" ・ 入力待ち":"") };
            }
        }
        static string[] Subfolders(string dir)
        {
            try { if (Local(dir) && Regular(new DirectoryInfo(dir))) return Directory.GetDirectories(dir); }
            catch (Exception) { }
            return new string[0];
        }
        // Only retain the main agent's bounded status and model metadata.
        // Nothing from prompts, replies or tools is stored in the cache.
        sealed class Turn
        {
            internal long Size;
            internal DateTime Written,Activity;
            internal string State="",Model="",Effort="",Source="";
        }
        static readonly Dictionary<string,Turn> turns=new Dictionary<string,Turn>(StringComparer.OrdinalIgnoreCase);
        static Turn ReadTurn(FileInfo f,DateTime now)
        {
            const int Max=65536;
            byte[] b;
            int start=0,used=0;
            using(var fs=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long size=fs.Length;
                if(size!=f.Length)return null;
                b=new byte[(int)Math.Min(size,Max)];
                fs.Position=size-b.Length;
                while(used<b.Length){
                    int n=fs.Read(b,used,b.Length-used);
                    if(n==0)return null;
                    used+=n;
                }
                if(size>Max){
                    start=Array.IndexOf(b,(byte)10)+1;
                    if(start==0)return null;
                }
            }
            var result=new Turn{Written=f.LastWriteTimeUtc,Size=f.Length};
            var lines=new UTF8Encoding(false,true).GetString(b,start,used-start).Split('\n');
            bool ended=false,completed=false;
            string request=null;
            for(int i=lines.Length-1;i>=0 && i>=lines.Length-80;i--){
                if(lines[i].Length<2)continue;
                Map e;
                try{e=Feeds.Parse(lines[i].TrimStart('\uFEFF'));}catch(Exception){continue;}
                if(Feeds.Get(e,"agentId") as string!="main")continue;
                var time=Stamp(e,"time");
                if(time==DateTime.MinValue || time>now.AddMinutes(2))continue;
                string kind=Feeds.Get(e,"type") as string;
                var part=kind=="context.append_loop_event"?Feeds.Get(e,"event") as Map:null;
                string action=Feeds.Get(part,"type") as string;
                if(result.Activity==DateTime.MinValue){
                    if(kind=="prompt.completed" || kind=="turn.ended")
                        result.State=State(Text(e,"reason"),time);
                    else if(kind=="turn.prompt" || action=="step.begin" || action=="step.end" || action=="tool.call" ||
                            action=="tool.result" || action=="content.part")result.State="作業中";
                    if(result.State!="")result.Activity=time;
                }
                if(kind=="turn.prompt")break;
                if(kind=="prompt.completed"){
                    if(completed || ended)break;
                    completed=true;
                }else if(kind=="turn.ended"){
                    if(ended)break;
                    ended=true;
                    request=Feeds.Get(e,"requestId") as string;
                    result.Model=ModelName(Feeds.Get(e,"replyModel") as Map,"model");
                    result.Source="Kimi Code の応答";
                    if(String.IsNullOrEmpty(request))break;
                }else if(action=="step.end"){
                    // A single turn can use several models. Join the final
                    // reply to its exact request, never an earlier tool step.
                    if(ended && request!=Feeds.Get(part,"requestId") as string)continue;
                    string model=ModelName(part,"model");
                    if(result.Model!="" && model!="" && result.Model!=model)break;
                    if(result.Model=="")result.Model=model;
                    result.Effort=Row.NormalizeEffort(Text(part,"thinkingEffort"));
                    result.Source=ended?"Kimi Code の応答":"Kimi Code の直近ステップ";
                    break;
                }
            }
            return result;
        }
        static void RecentTurn(string dir,Row row,DateTime now,ref int budget)
        {
            try{
                string main=Path.Combine(dir,"agents","main");
                if(!KimiProfile.SafeFolder(main))return;
                var f=new FileInfo(Path.Combine(main,"wire.jsonl"));
                if(!Regular(f) || (f.Attributes&FileAttributes.Offline)!=0)return;
                Turn turn;
                lock(turns)turns.TryGetValue(f.FullName,out turn);
                if(turn==null || turn.Size!=f.Length || turn.Written!=f.LastWriteTimeUtc){
                    if(budget<=0)return;
                    budget--;
                    turn=ReadTurn(f,now);
                    if(turn==null)return;
                    lock(turns){
                        if(turns.Count>=4096)turns.Clear();
                        turns[f.FullName]=turn;
                    }
                }
                if(turn.Model!=""){
                    row.Model=turn.Model;
                    row.ModelSource=turn.Source;
                    row.Effort=turn.Effort;
                    row.EffortSource=turn.Effort==""?"":turn.Source;
                }
                // A historical response remains useful, but must not change
                // today's status. Age is checked even on a cache hit.
                if(turn.Activity<now.AddMinutes(-5) || turn.Activity<row.Utc ||
                   turn.Activity==row.Utc && row.State!="不明" || turn.State=="不明")return;
                row.State=turn.State;
                row.Utc=turn.Activity;
                row.Detail=turn.State=="作業中"?"履歴の直近の活動から推定":"Kimi Code の最終ターン";
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
        }
        static IEnumerable<Row> Cli(string root)
        {
            if (!Local(root) || !Regular(new DirectoryInfo(root))) yield break;
            int budget=128;
            DateTime now=DateTime.UtcNow;
            foreach (var workspace in Subfolders(Path.Combine(root,"sessions")))
            foreach (var dir in Subfolders(workspace))
            {
                if (!Regular(new DirectoryInfo(dir))) continue;
                string id=Path.GetFileName(dir);
                if (!Regex.IsMatch(id,@"^[a-zA-Z0-9_-]{8,90}$")) continue;
                Map meta=Metadata(dir,"state.json");
                if (meta==null)
                {
                    var sub=Path.Combine(dir,"session-meta");
                    if (Regular(new DirectoryInfo(sub))) meta=Metadata(sub,"state.json");
                }
                if (meta==null || Object.Equals(Feeds.Get(meta,"archived"),true)) continue;
                string title=Text(meta,"title");
                // Skip empty CLI sessions, including those opened only to display /usage.
                if (title=="" && String.IsNullOrEmpty(Feeds.Get(meta,"lastPrompt") as string)) continue;
                DateTime when=Stamp(meta,"updatedAt");
                string status=Text(meta,"status");
                if(status=="")status=Text(meta,"lastTurnReason");
                string model=ModelName(meta,"model"),effort=Row.NormalizeEffort(Text(meta,"thinkingEffort"));
                var row=new Row { Provider="Kimi",Id="cli:"+id,Title=title!=""?title:"Kimi Code · "+id.Substring(0,8),
                    Model=model,ModelSource=model==""?"":"会話の設定",Effort=effort,EffortSource=effort==""?"":"会話の設定",
                    State=State(status,when),Utc=when,Detail="Kimi Code のセッション情報"+(status.ToLowerInvariant()=="waiting_for_input"?" ・ 入力待ち":"") };
                RecentTurn(dir,row,now,ref budget);
                yield return row;
            }
        }
        internal static List<Row> ScanAt(string desktop,string cli)
        {
            return Desktop(desktop).Concat(Cli(cli)).GroupBy(r=>r.Id)
                .Select(g=>g.OrderByDescending(r=>r.Utc).First()).ToList();
        }
        internal static List<Row> Scan()
        {
            var desktop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"kimi-desktop");
            var cli=Environment.GetEnvironmentVariable("KIMI_CODE_HOME");
            return ScanAt(desktop,Local(cli)?cli:Path.Combine(Home,".kimi-code"));
        }

        internal static string Executable()
        {
            foreach (var path in new[]{Path.Combine(Feeds.Root,"Tools","Kimi","kimi.exe"),Path.Combine(Home,".kimi-code","bin","kimi.exe")})
                if (Local(path) && Regular(new FileInfo(path))) return path;
            return null;
        }
        internal static string DirectoryFor()
        {
            string path=Path.Combine(Feeds.Root,"KimiMonitor");
            if (!Local(path)) throw new IOException();
            for (var d=new DirectoryInfo(path);d!=null;d=d.Parent)
                if (d.Exists && !Regular(d)) throw new IOException();
            Directory.CreateDirectory(path);
            return path;
        }
        static string Gate(string s)
        {
            if (s.Contains("Trust this project") || s.Contains("Trust and continue") || s.Contains("信任这个工作区") || s.Contains("信任并继续")) return Trust;
            if (s.Contains("/login or /provider") || s.Contains("/login 或 /provider") || s.Contains("Not logged in") ||
                s.Contains("Please log in") || s.Contains("Sign in to Kimi") || s.Contains("请登录") || s.Contains("登录 Kimi")) return Login;
            if (s.Contains("No usage data available") || s.Contains("没有用量数据")) return "契約枠のデータがありません";
            return null;
        }
        internal static bool Ready(string s)
        {
            return Gate(s)==null && (s.Contains("Welcome to Kimi Code") || s.Contains("欢迎使用 Kimi Code")) &&
                (s.Contains("Session:") || s.Contains("会话：")) && (s.Contains("Model:") || s.Contains("模型：")) &&
                Regex.IsMatch(s,@"(?m)^[ \t]*[│┃|]?[ \t]*>[ \t]");
        }
        internal static bool UsageMenu(string s)
        {
            // Kimi forwards unrecognized slash commands as prompts. Only submit when both
            // the exact editor line and the selected built-in command description are visible.
            return Gate(s)==null && Regex.IsMatch(s,@"(?m)^[ \t]*[│┃|]?[ \t]*>[ \t]*/usage[ \t]*[│┃|]?[ \t]*$") &&
                Regex.IsMatch(s,@"(?im)^[ \t]*[│┃|]?[ \t]*[→>❯][ \t]*/?usage[ \t]+(?:Show session tokens \+ context window \+ plan quotas|查看会话 token 用量、上下文窗口和套餐额度)");
        }
        internal static bool StatusMenu(string s)
        {
            return Gate(s)==null && Regex.IsMatch(s,@"(?m)^[ \t]*[│┃|]?[ \t]*>[ \t]*/status[ \t]*[│┃|]?[ \t]*$") &&
                Regex.IsMatch(s,@"(?m)^[ \t]*[│┃|]?[ \t]*[→>❯][ \t]*/?status[ \t]+(?:Show current session and runtime status|查看当前会话和运行状态)[ \t]*[│┃|]?[ \t]*$");
        }
        // Reuse the same approved, empty project and the same CLI. Never submit
        // an unrecognized slash command. A missing status table leaves usage intact.
        static string ReadPlan(QuotaTerminal term,QuotaScreen screen,string usage,Stopwatch clock)
        {
            if (!Ready(usage) || !Regex.IsMatch(usage,@"(?m)^[ \t]*[│┃|]?[ \t]*>[ \t]+[│┃|]?[ \t]*$") ||
                !term.Running || clock.ElapsedMilliseconds>=18500) return "";
            foreach (char key in "/status") { term.Write(key.ToString()); Thread.Sleep(125); }
            long start=clock.ElapsedMilliseconds;
            bool sent=false;
            while (term.Running && clock.ElapsedMilliseconds<22000 && clock.ElapsedMilliseconds-start<3200)
            {
                Thread.Sleep(100);
                screen.Feed(term.Read());
                string reply=screen.Reply();
                if (reply!="") term.Write(reply);
                string text=screen.Text.Replace('\u00a0',' ');
                if (Gate(text)!=null) return "";
                if (!sent && clock.ElapsedMilliseconds-start>=350 && StatusMenu(text))
                {
                    term.Write("\r");
                    sent=true;
                    start=clock.ElapsedMilliseconds;
                }
                else if (sent && clock.ElapsedMilliseconds-start>=700)
                {
                    string plan=KimiPlan.Parse(text);
                    if (plan!="") return plan;
                    if(text.Contains("Permissions  ") && text.Contains("Plan mode  ") && !text.Contains("Workspace  "))break;
                }
            }
            return "";
        }
        // Only the main CLI probe participates in desk history. Separate logins
        // also parse /usage but must never join the main account's time series.
        sealed class Countdown : Quota
        {
            internal DateTime Anchor;
            internal string Period;
        }
        internal static string Period(Quota q)
        {
            var item=q as Countdown;
            return item==null?null:item.Period;
        }
        // Metadata only, never credential contents or account identifiers.
        // Ambiguous or changing profiles disable countdown matching.
        internal static string ProfileStamp(string dir=null)
        {
            try
            {
                if(dir==null)dir=Environment.GetEnvironmentVariable("KIMI_CODE_HOME");
                if(String.IsNullOrEmpty(dir))dir=Path.Combine(Home,".kimi-code");
                string folder=Path.Combine(dir,"credentials");
                var config=new FileInfo(Path.Combine(dir,"config.toml"));
                if(!Local(dir) || !KimiProfile.SafeFolder(folder) || !Regular(config))return null;
                var files=new DirectoryInfo(folder).EnumerateFiles("kimi-code*.json").Take(2).ToArray();
                if(files.Length!=1 || !Regular(files[0]))return null;
                return config.LastWriteTimeUtc.Ticks+"/"+files[0].CreationTimeUtc.Ticks+"/"+files[0].LastWriteTimeUtc.Ticks;
            }
            catch(Exception){return null;}
        }
        internal sealed class MainWindows
        {
            List<Countdown> previous=new List<Countdown>();
            string profile;
            internal void Observe(List<Quota> items,string stamp)
            {
                if(stamp==null || stamp!=profile)previous.Clear();
                profile=stamp;
                var next=items.OfType<Countdown>().ToList();
                foreach(var q in next)
                {
                    // The absolute reset remains the latest estimate. Only its
                    // history and alert identity survive minute rounding jitter.
                    var last=previous.FirstOrDefault(x=>x.Label==q.Label && x.Utc<q.Utc &&
                        q.Utc-x.Utc<=TimeSpan.FromHours(2) && x.ResetUtc>q.Utc && x.Anchor>q.Utc &&
                        q.Remaining<=x.Remaining && Math.Abs((x.Anchor-q.ResetUtc).TotalSeconds)<60 &&
                        Math.Abs((x.ResetUtc-q.ResetUtc).TotalSeconds)<60);
                    q.Anchor=last==null?q.ResetUtc:last.Anchor;
                    q.Period=last==null?Guid.NewGuid().ToString("N"):last.Period;
                }
                previous=next;
            }
        }
        static readonly MainWindows windows=new MainWindows();
        internal static List<Quota> Parse(string screen)
        {
            return Parse(screen,DateTime.UtcNow);
        }
        internal static List<Quota> Parse(string screen,DateTime now)
        {
            var result=new List<Quota>();
            bool plan=false;
            var lines=screen.Split('\n');
            for(int i=0;i<lines.Length;i++)
            {
                string row=lines[i].Trim(' ','\t','\r','│','┃','|','║','\u00a0');
                if (row=="Plan usage" || row=="套餐用量") { plan=true; continue; }
                if (!plan) continue;
                var match=Regex.Match(row,@"^(5h limit|Weekly limit|Monthly limit|5 小时限额|每周限额|每月限额)\s+[█░]{2,40}(?:\s+([0-9]{1,3})%\s+used|\s+已用\s+([0-9]{1,3})%)(?:\s|$)");
                if (!match.Success) continue;
                string name=match.Groups[1].Value;
                string label=name.StartsWith("5")?"5時間":name=="Weekly limit" || name=="每周限额"?"7日":"月間";
                int used=Int32.Parse(match.Groups[2].Value+match.Groups[3].Value,CultureInfo.InvariantCulture);
                if (used<0 || used>100 || result.Any(item=>item.Label==label)) continue;
                string suffix=row.Substring(match.Length).Trim();
                if(suffix=="" && i+1<lines.Length)suffix=lines[i+1].Trim(' ','\t','\r','│','┃','|','║','\u00a0');
                var reset=Allowance.WindowReset(suffix,now,label);
                bool rounded=reset>now && Regex.IsMatch(suffix,@"(?i)(?:resets?:?\s+in\s+.*\d\s*(?:minutes?|mins?|m)|\d\s*分钟后重置)[\s)·•|│]*$");
                Quota q=rounded?new Countdown():new Quota();
                q.Provider="Kimi";q.Label=label;q.Remaining=100-used;q.Utc=now;q.ResetUtc=reset;
                q.Detail="Kimi Code /usage の契約枠から計算"+(rounded?"（リセットは目安）":"");
                result.Add(q);
            }
            return result;
        }
        internal const string ProfileChanged="Kimi のログイン情報が更新されました。再確認します";
        internal sealed class Reading
        {
            internal List<Quota> Items=new List<Quota>();
            internal string Status="",Plan="",Stamp;
            internal decimal? Dollars;
        }
        // Starting the CLI can rotate the login. Treat that exactly like an
        // account switch: discard the whole observation, then try once afresh.
        internal static Reading ReadStable(Func<string> stamp,Func<Reading> usage,Func<string> membership)
        {
            for(int attempt=0;attempt<2;attempt++){
                string before=stamp();
                var r=usage();
                if(r.Items.Count==0)return new Reading{Status=r.Status};
                if(before!=stamp())continue;
                if(before==null)return new Reading{Items=r.Items,Status=r.Status};
                // A freshly rotated login can return usage before its membership
                // is available. Retry only the short-lived lookup, off the UI
                // thread, before publishing this sample. Never reuse an old tier.
                if(String.IsNullOrEmpty(r.Plan)){
                    r.Plan=membership();
                    if(String.IsNullOrEmpty(r.Plan)){
                        if(before!=stamp())continue;
                        Thread.Sleep(1500);
                        if(before!=stamp())continue;
                        r.Plan=membership();
                    }
                }
                if(before!=stamp())continue;
                r.Stamp=before;
                foreach(var q in r.Items)q.LocalPlan=r.Plan;
                return r;
            }
            return new Reading{Status=ProfileChanged};
        }
        internal static List<Quota> Probe(out string status)
        {
            lock(windows)
            {
                Reading r=null;
                try {
                    r=ReadStable(()=>ProfileStamp(),()=>{
                        var x=new Reading();
                        x.Items=ReadUsage(out x.Status,out x.Plan,out x.Dollars);
                        return x;
                    },()=>KimiMembership.Read(Executable(),DirectoryFor(),null));
                    status=r.Status;
                    if(r.Stamp!=null)PlanCache.ReplaceKimi(r.Plan,r.Dollars);
                    else PlanCache.Clear("Kimi");
                    return r.Items;
                }
                finally {
                    if(r==null)PlanCache.Clear("Kimi");
                    windows.Observe(r==null?new List<Quota>():r.Items,r==null?null:r.Stamp);
                }
            }
        }
        static List<Quota> ReadUsage(out string status,out string plan,out decimal? dollars)
        {
            plan="";dollars=null;
            status="利用枠を取得できませんでした";
            var empty=new List<Quota>();
            string exe=Executable();
            if (exe==null) { status="Kimi Code CLI が見つかりません"; return empty; }
            string dir=DirectoryFor();
            if (Directory.EnumerateFileSystemEntries(dir).Any()) { status="連携専用フォルダーが空ではありません"; return empty; }
            using (var term=new QuotaTerminal(exe,"",dir))
            {
                var screen=new QuotaScreen();
                var clock=Stopwatch.StartNew();
                int phase=0;
                long start=0, first=0;
                try
                {
                    while (clock.ElapsedMilliseconds<22000 && term.Running)
                    {
                        Thread.Sleep(100);
                        screen.Feed(term.Read());
                        string reply=screen.Reply();
                        if (reply!="") term.Write(reply);
                        string s=screen.Text.Replace('\u00a0',' ');
                        var gate=Gate(s);
                        if (gate!=null) { status=gate; return empty; }
                        long now=clock.ElapsedMilliseconds;
                        if (phase==0 && now>=1000 && Ready(s))
                        {
                            // The CLI treats a single multi-character write as pasted text and hides the command menu.
                            foreach (char key in "/usage") { term.Write(key.ToString()); Thread.Sleep(125); }
                            phase=1;
                            start=clock.ElapsedMilliseconds;
                        }
                        else if (phase==1)
                        {
                            if (now-start>4500) { status="/usage コマンドを確認できません"; return empty; }
                            if (now-start>=350 && UsageMenu(s)) { term.Write("\r"); phase=2; }
                        }
                        else if (phase==2)
                        {
                            var result=Parse(s);
                            if (result.Count!=0)
                            {
                                if (first==0) first=now;
                                if (now-first>=850)
                                {
                                    dollars=KimiPlan.ExtraUsd(s);
                                    try { plan=ReadPlan(term,screen,s,clock); }
                                    catch (IOException) { }
                                    catch (ObjectDisposedException) { }
                                    status="取得済み";
                                    return result;
                                }
                            }
                        }
                    }
                    if (phase==0) status="Kimi Code の初期設定を確認してください";
                    return empty;
                }
                finally
                {
                    try
                    {
                        if (term.Running) { term.Write("\x03"); Thread.Sleep(200); if (term.Running) term.Write("\x03"); }
                    }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                }
            }
        }
    }
}
