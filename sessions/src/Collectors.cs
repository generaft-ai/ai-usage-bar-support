using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace UsageSessions
{
    // Reads metadata and bounded history tails locally. Never opens auth, key, or settings files.
    internal static class Collectors
    {
        const string Codex = "Codex", Claude = "Claude Code", Grok = "Grok";
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 32 };
        static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
        static readonly DateTime Epoch = new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static readonly object Gate = new object();
        static volatile HashSet<string> Children = new HashSet<string>(IgnoreCase);
        static volatile HashSet<string> Live = new HashSet<string>(IgnoreCase);
        static volatile List<Quota> Limits = new List<Quota>();
        static Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(IgnoreCase);
        static readonly Regex FileId = new Regex(@"(?i)([0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})(?:[_-][0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})?\.jsonl(\.zst)?$",RegexOptions.Compiled);
        static readonly Regex Space = new Regex(@"[\s\p{Cc}\p{Cf}]+",RegexOptions.Compiled);
        static readonly Regex Sensitive = new Regex(@"(?i)(?:sk-[\w-]{12,}|gh[pousr]_|github_pat_|bearer |password\s*[:=]|[\w-]{40,})",RegexOptions.Compiled);
        static byte[] titleDigest;
        static Dictionary<string,string> titleCache;

        sealed class Entry
        {
            public Row Item;
            public bool Child, Running, HasTurnContext;
            public long Size;
            public DateTime Stamp;
            public string LimitGroup;
            public List<Quota> Quotas;
        }

        public static bool IsChild(string provider, string id) { return Children.Contains(provider + "/" + id); }
        public static bool IsLive(string provider, string id) { return Live.Contains(provider + "/" + id); }
        public static List<Quota> Quotas() { return new List<Quota>(Limits); }
        public static List<Row> Scan()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return ScanRoots(Root(home,"CODEX_HOME",".codex"),Root(home,"CLAUDE_CONFIG_DIR",".claude"),Root(home,"GROK_HOME",".grok"));
        }
        static string Root(string home, string variable, string folder)
        {
            string configured = Environment.GetEnvironmentVariable(variable);
            return !String.IsNullOrWhiteSpace(configured) && Regex.IsMatch(configured, @"^[A-Za-z]:[\\/]") ?
                configured : Path.Combine(home, folder);
        }
        internal static List<Row> ScanRoots(string codex, string claude, string grok)
        {
            lock (Gate)
            {
                var next = new Dictionary<string, Entry>(IgnoreCase);
                var rows = new Dictionary<string, Row>(IgnoreCase);
                var children = new HashSet<string>(IgnoreCase);
                var live = new HashSet<string>(IgnoreCase);
                var samples = new Dictionary<string, Entry>(IgnoreCase);
                DateTime now = DateTime.UtcNow;
                foreach (Entry e in ReadCodex(codex, next).Concat(ReadClaude(claude, next)).Concat(ReadGrok(grok, next)))
                {
                    Row r = e.Item;
                    string key = r.Provider + "/" + r.Id;
                    Row prev;
                    if (!rows.TryGetValue(key, out prev) || prev.Utc <= r.Utc) rows[key] = r;
                    if (e.Child) children.Add(key);
                    if (e.Running) live.Add(key);
                    // CodexTail returns one event. Select a whole event per limit_id,
                    // never a five-hour window from a different session or sign-in.
                    if (e.Quotas == null || e.Quotas.Count == 0) continue;
                    var stamp = e.Quotas[0].Utc;
                    if (stamp > now.AddMinutes(2)) continue;
                    string group = r.Provider + "/" + e.LimitGroup;
                    Entry before;
                    if (!samples.TryGetValue(group, out before) || before.Quotas[0].Utc < stamp ||
                        (before.Quotas[0].Utc == stamp && IgnoreCase.Compare(before.Item.Id, r.Id) < 0)) samples[group] = e;
                }
                Cache = next;
                Children = children;
                Live = live;
                Limits = samples.Values.SelectMany(e=>e.Quotas).Where(q => q.Utc > now.AddDays(-1) &&
                    (q.ResetUtc == DateTime.MinValue ? q.Utc > now.AddMinutes(-15) : q.ResetUtc > now))
                    .GroupBy(q=>q.Label,IgnoreCase).Select(g=>g.First()).ToList();
                return rows.Values.Select(r => {
                    Row copy = Copy(r);
                    if ((copy.State == "作業中" || copy.State == "要確認") && copy.Detail.StartsWith("履歴") &&
                        (copy.Utc < now.AddMinutes(-5) || copy.Utc > now.AddMinutes(2)))
                    {
                        copy.State = "不明";
                        int context = copy.Detail.IndexOf(" ・ ",StringComparison.Ordinal);
                        copy.Detail = "履歴の時刻が古いか不正です。現在の稼働は未確認" +
                            (context < 0 ? "" : copy.Detail.Substring(context));
                    }
                    return copy;
                }).OrderByDescending(r => r.Utc).ToList();
            }
        }

        static Row Copy(Row r)
        {
            return new Row { Provider=r.Provider, Id=r.Id, Model=r.Model, Title=r.Title, State=r.State, Detail=r.Detail, Utc=r.Utc,
                ModelSource=r.ModelSource, Effort=r.Effort, EffortSource=r.EffortSource };
        }
        static Row NewRow(string provider, string id, DateTime stamp)
        {
            return new Row { Provider=provider, Id=id, Title=provider + " · " + id.Substring(0,Math.Min(id.Length,8)), Model="",
                State="不明", Detail="状態を確認できる記録がありません", Utc=stamp };
        }
        static Entry Cached(FileInfo f, Dictionary<string, Entry> next, Func<Entry> load)
        {
            try
            {
                if (!Regular(f)) return null;
                Entry old;
                DateTime stamp = f.LastWriteTimeUtc;
                long size = f.Length;
                if (!Cache.TryGetValue(f.FullName, out old) || old.Stamp != stamp || old.Size != size)
                {
                    old = load();
                    if (old == null) return null;
                    old.Stamp = stamp;
                    old.Size = size;
                }
                next[f.FullName] = old;
                return old;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }
        static bool Regular(FileSystemInfo f)
        {
            return f.Exists && (f.Attributes & FileAttributes.ReparsePoint) == 0;
        }
        static IEnumerable<FileInfo> Files(string path, string mask, int depth)
        {
            DirectoryInfo[] dirs;
            FileInfo[] files;
            try
            {
                DirectoryInfo d = new DirectoryInfo(path);
                if (!Regular(d)) yield break;
                dirs = depth > 0 ? d.GetDirectories() : new DirectoryInfo[0];
                files = d.GetFiles(mask);
            }
            catch (IOException) { yield break; }
            catch (UnauthorizedAccessException) { yield break; }
            catch (ArgumentException) { yield break; }
            foreach (FileInfo f in files) if (Regular(f)) yield return f;
            foreach (var d in dirs) foreach (FileInfo f in Files(d.FullName,mask,depth-1)) yield return f;
        }
        static string Read(FileInfo f, int limit, bool tail)
        {
            try
            {
                if (!Regular(f)) return "";
                using (FileStream s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite|FileShare.Delete))
                {
                    long skip = Math.Max(0,s.Length-limit);
                    if (!tail && skip > 0) return "";
                    if (skip > 0) s.Position = skip;
                    byte[] b = new byte[limit < s.Length ? limit : (int)s.Length];
                    int n = 0, count;
                    while (n < b.Length && (count = s.Read(b,n,b.Length-n)) > 0) n += count;
                    string raw = Encoding.UTF8.GetString(b,0,n);
                    if (skip == 0) return raw.TrimStart('\uFEFF');
                    int newline = raw.IndexOf('\n');
                    return newline == -1 ? "" : raw.Substring(newline+1);
                }
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }
        static IEnumerable<string> Lines(FileInfo f, int limit)
        {
            return Lines(Read(f,limit,true));
        }
        static IEnumerable<string> Lines(string raw)
        {
            int pos = raw.Length;
            while (pos>0)
            {
                int start = raw.LastIndexOf('\n',pos-1)+1;
                if (pos > start && pos-start <= 65536) yield return raw.Substring(start,pos-start);
                pos = start-1;
            }
        }
        static object Parse(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            try { return Json.DeserializeObject(raw); } catch (Exception) { return null; }
        }
        static object Get(Map m, string k)
        {
            object val;
            return m != null && m.TryGetValue(k,out val) ? val : null;
        }
        static string Str(Map m,string key) { return Get(m,key) as string ?? ""; }
        static double Num(Map m,string key)
        {
            object v = Get(m,key);
            return v is int || v is long || v is decimal || v is double ? Convert.ToDouble(v,CultureInfo.InvariantCulture) : Double.NaN;
        }
        static DateTime Unix(double seconds)
        {
            return seconds > 0 && seconds < 253402300799d ? Epoch.AddSeconds(seconds) : DateTime.MinValue;
        }
        static DateTime Date(string stamp)
        {
            DateTimeOffset dto;
            return DateTimeOffset.TryParse(stamp,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out dto) ?
                dto.UtcDateTime : DateTime.MinValue;
        }
        static string Short(string s)
        {
            if (String.IsNullOrWhiteSpace(s)) return "";
            s = Space.Replace(s.Substring(0,Math.Min(s.Length,180))," ").Trim();
            if (Sensitive.IsMatch(s)) return "";
            if (s.Length <= 86) return s;
            return s.Substring(0,Char.IsHighSurrogate(s[85]) ? 85 : 86) + "…";
        }
        static bool HasProcess(Map record)
        {
            double pid = Num(record,"pid");
            if (!(pid > 0 && pid < Int32.MaxValue)) return false;
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    if (p.HasExited) return false;
                    long started;
                    if (Int64.TryParse(Str(record,"procStart"),out started) && started > 10000000000000000L)
                        return p.StartTime.ToFileTimeUtc() == started;
                    DateTime opened = Date(Str(record,"opened_at"));
                    if (opened == DateTime.MinValue) opened = Unix(Num(record,"startedAt") / 1000);
                    return opened == DateTime.MinValue || p.StartTime.ToUniversalTime() <= opened.AddSeconds(5);
                }
            }
            catch (Exception) { return false; }
        }

        // The Windows system SQLite library is optional. Named threads, including compressed histories,
        // use only display names and agent metadata. Never select the prompt-derived title or preview.
        const string Sql = "winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int size, out IntPtr statement, IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr st);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text16(IntPtr st, int column);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern long sqlite3_column_int64(IntPtr st, int column);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr st);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);
        static string Column(IntPtr st,int i)
        {
            IntPtr ptr = sqlite3_column_text16(st,i);
            return ptr == IntPtr.Zero ? "" : Marshal.PtrToStringUni(ptr);
        }
        static Dictionary<string,Entry> Metadata(string dir)
        {
            var data = new Dictionary<string,Entry>(IgnoreCase);
            FileInfo f = Files(dir,"state_*.sqlite",0).OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
            if (f == null) return data;
            IntPtr db = IntPtr.Zero, st = IntPtr.Zero;
            try
            {
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(f.FullName+"\0"),out db,1,IntPtr.Zero) != 0) return data;
                const string fields="SELECT id,archived,updated_at,name,agent_nickname,model,";
                // Older Codex indexes have no effort column.
                if (sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(fields+"substr(reasoning_effort,1,33) FROM threads\0"),-1,out st,IntPtr.Zero)!=0 &&
                    sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(fields+"NULL FROM threads\0"),-1,out st,IntPtr.Zero)!=0)return data;
                while (sqlite3_step(st) == 100)
                {
                    string id = Column(st,0);
                    if (sqlite3_column_int64(st,1)!=0) { data[id]=null; continue; }
                    var r = NewRow(Codex,id,Unix(sqlite3_column_int64(st,2)));
                    string name=Short(Column(st,3)), agent=Short(Column(st,4));
                    if (name!="") r.Title=name;
                    else if (agent!="") r.Title=agent+" · "+id.Substring(0,Math.Min(8,id.Length));
                    r.Model=ReplyModel(Column(st,5));
                    r.Effort=Column(st,6);
                    r.ModelSource=r.EffortSource="Codex の会話別設定";
                    r.Detail="索引のみ。圧縮済み、または履歴を参照できません";
                    data[id]=new Entry { Item=r, Child=agent!="" };
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            finally
            {
                if (st != IntPtr.Zero) sqlite3_finalize(st);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
            return data;
        }

        // The index is read on every scan, even after a same-size rewrite with
        // an unchanged timestamp. Retain only its digest and sanitized display names.
        // Access is serialized by ScanRoots.
        static Dictionary<string,string> Titles(string dir)
        {
            string raw=Read(new FileInfo(Path.Combine(dir,"session_index.jsonl")),1048576,true);
            byte[] digest;
            using(var sha=SHA256.Create())digest=sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
            if(titleDigest!=null && titleDigest.SequenceEqual(digest))return titleCache;
            var titles = new Dictionary<string,string>(IgnoreCase);
            foreach (string line in Lines(raw))
            {
                var m=Parse(line) as Map;
                string id=Str(m,"id");
                Guid guid;
                if (id.Length==36 && Guid.TryParseExact(id,"D",out guid) && !titles.ContainsKey(id))
                    titles[id]=Short(Str(m,"thread_name"));
            }
            titleCache=titles;
            titleDigest=digest;
            return titles;
        }
        static IEnumerable<Entry> ReadCodex(string dir, Dictionary<string,Entry> next)
        {
            Dictionary<string,Entry> meta = Metadata(dir);
            var seen = new HashSet<string>(IgnoreCase);
            var titles = Titles(dir);
            foreach (FileInfo f in Files(Path.Combine(dir,"sessions"),"*.jsonl*",4))
            {
                Match match=FileId.Match(f.Name);
                if (!match.Success) continue;
                string id=match.Groups[1].Value;
                Entry m;
                if (meta.TryGetValue(id,out m) && m==null) continue;
                bool compressed=match.Groups[2].Success;
                Entry e=compressed ? m : Cached(f,next,delegate { return CodexTail(f,id); });
                if (e==null) e=m ?? new Entry { Item=NewRow(Codex,id,f.LastWriteTimeUtc) };
                var r=Copy(e.Item);
                if (m!=null) {
                    r.Title=m.Item.Title;
                    // Keep both fields from the same turn. If the turn is outside
                    // the bounded tail, mark per-thread settings as such.
                    if(!e.HasTurnContext){
                        if(r.Model=="" && r.Effort==""){r.Model=m.Item.Model;r.ModelSource=m.Item.ModelSource;}
                        if(r.Effort=="" && IgnoreCase.Equals(r.Model,m.Item.Model)){
                            r.Effort=m.Item.Effort;r.EffortSource=m.Item.EffortSource;
                        }
                    }
                }
                string name;
                if (titles.TryGetValue(id,out name) && name!="") r.Title=name;
                seen.Add(id);
                yield return new Entry { Item=r, Child=m!=null && m.Child, LimitGroup=e.LimitGroup, Quotas=e.Quotas };
            }
            foreach (var pair in meta) if (pair.Value!=null && !seen.Contains(pair.Key)) yield return pair.Value;
        }
        // For long active turns, the context can sit well before the latest
        // usage event. Only a matching turn ID and model can supply its effort.
        // Avoid parsing intervening chat records or scanning whole archives.
        static void RecentCodexContext(FileInfo file,Entry entry,string turn)
        {
            var r=entry.Item;
            if(turn.Length==0 || turn.Length>100 || r.Model=="" || r.Effort!="" ||
                file.Length<=131072 || file.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-1))return;
            string raw=Read(file,1048576,true);
            int pos=raw.Length;
            while(pos>0){
                int token=raw.LastIndexOf("\"turn_context\"",pos-1,StringComparison.Ordinal);
                if(token<0)break;
                int start=raw.LastIndexOf('\n',token)+1,end=raw.IndexOf('\n',token);
                if(end<0)end=raw.Length;
                pos=start-1;
                if(end-start>65536)continue;
                var root=Parse(raw.Substring(start,end-start)) as Map;
                if(Str(root,"type")!="turn_context")continue;
                var data=Get(root,"payload") as Map;
                if(Str(data,"turn_id")!=turn)return;
                entry.HasTurnContext=true;
                if(!IgnoreCase.Equals(Str(data,"model"),r.Model))return;
                CodexEffort(r,data,true,"直近のターン記録");
                return;
            }
        }
        static void CodexEffort(Row r,Map payload,bool context,string source)
        {
            if(r.Effort!="")return;
            string effort=Row.NormalizeEffort(Str(payload,"effort"));
            if(effort=="")effort=Row.NormalizeEffort(Str(payload,"reasoning_effort"));
            if(effort=="" && context){
                var settings=Get(Get(payload,"collaboration_mode") as Map,"settings") as Map;
                if(r.Model!="" && IgnoreCase.Equals(r.Model,Str(settings,"model"))){
                    effort=Row.NormalizeEffort(Str(settings,"reasoning_effort"));
                    source="直近のターンの設定";
                }
            }
            r.Effort=effort;
            if(effort!="")r.EffortSource=source;
        }
        static Entry CodexTail(FileInfo f,string id)
        {
            var r=NewRow(Codex,id,f.LastWriteTimeUtc);
            var e=new Entry { Item=r, Quotas=new List<Quota>() };
            string latestId="";
            bool closed=false,usageSeen=false;
            int bytes = f.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-1) ? 131072 : 16384;
            foreach (string line in Lines(f,bytes))
            {
                if (!line.Contains("\"event_msg\"") && !line.Contains("\"token_usage_record\"") && !line.Contains("\"turn_context\"")) continue;
                Map root=Parse(line) as Map;
                string kind=Str(root,"type");
                var payload=Get(root,"payload") as Map;
                // The scan runs newest first. Crossing an ID or the start
                // boundary must not fill blanks with a previous turn's values.
                if(!closed && (kind=="turn_context" || kind=="token_usage_record" || kind=="event_msg")){
                    string turn=Str(payload,"turn_id");
                    if(latestId=="")latestId=turn;
                    else if(turn!="" && turn!=latestId)closed=true;
                    if(kind=="event_msg" && Str(payload,"type")=="task_started")closed=true;
                }
                if (kind=="token_usage_record" || kind=="turn_context")
                {
                    if(closed)continue;
                    bool context=kind=="turn_context";
                    if(!context && usageSeen)continue;
                    if(context){closed=true;e.HasTurnContext=true;}
                    else usageSeen=true;
                    string model=ReplyModel(Str(payload,"model"));
                    string source=context?"直近のターン記録":"直近の利用記録";
                    if(r.Model!="" && !IgnoreCase.Equals(r.Model,model))continue;
                    if(r.Model=="" && model!=""){r.Model=model;r.ModelSource=source;}
                    CodexEffort(r,payload,context,source);
                    continue;
                }
                if (kind!="event_msg") continue;
                string signal=Str(payload,"type");
                DateTime stamp=Date(Str(root,"timestamp"));
                if (signal=="token_count" && e.Quotas.Count==0 && stamp!=DateTime.MinValue)
                {
                    Map limits=Get(payload,"rate_limits") as Map;
                    if (limits!=null)
                    {
                        string limit=Short(Str(limits,"limit_id"));
                        e.LimitGroup=IgnoreCase.Equals(limit,"codex")?"":limit;
                        foreach (string k in new[]{"primary","secondary"})
                        {
                            Map window=Get(limits,k) as Map;
                            double used=Num(window,"used_percent"), mins=Num(window,"window_minutes");
                            if (!(used>=0 && used<=100)) continue;
                            string label=mins>0 ? mins%1440==0 ? (mins/1440)+"日" : mins%60==0 ? (mins/60)+"時間" : mins+"分" : k;
                            e.Quotas.Add(new Quota { Provider=Codex, Label=(e.LimitGroup!="" ? e.LimitGroup+" " : "")+label,
                                Remaining=100-used, ResetUtc=Unix(Num(window,"resets_at")), Utc=stamp, Detail="Codex のローカル履歴に記録された利用枠" });
                        }
                    }
                }
                if (r.State=="不明")
                {
                    if (signal=="task_complete") { r.State="完了"; r.Detail="直近のターンが完了"; }
                    else if (signal=="turn_aborted") { r.State="中断"; r.Detail="直近のターンが中断"; }
                    else if (signal=="error") { r.State="要確認"; r.Detail="履歴にエラーの記録"; }
                    else if (signal=="task_started" || signal=="item_completed" || signal=="token_count")
                    { r.State="作業中"; r.Detail="履歴の直近の活動から推定"; }
                    if (r.State!="不明" && stamp!=DateTime.MinValue) r.Utc=stamp;
                }
                if (r.State!="不明" && closed && e.Quotas.Count!=0) break;
            }
            if(!closed && usageSeen)RecentCodexContext(f,e,latestId);
            return e;
        }

        static IEnumerable<Entry> ReadClaude(string dir, Dictionary<string,Entry> next)
        {
            var live = new Dictionary<string,Map>(IgnoreCase);
            foreach (FileInfo f in Files(Path.Combine(dir,"sessions"),"*.json",0))
            {
                if (!Regex.IsMatch(f.Name,@"^\d+\.json$")) continue;
                Map doc=Parse(Read(f,65536,false)) as Map;
                string id=Str(doc,"sessionId");
                if(Str(doc,"cwd").Replace('/','\\').TrimEnd('\\').EndsWith(@"\AIUsageBar\Sessions\ClaudeMonitor",StringComparison.OrdinalIgnoreCase))continue;
                if (id!="" && HasProcess(doc)) live[id]=doc;
            }
            var seen = new HashSet<string>(IgnoreCase);
            foreach (FileInfo f in Files(Path.Combine(dir,"projects"),"*.jsonl",5))
            {
                if(f.DirectoryName.EndsWith("-AIUsageBar-Sessions-ClaudeMonitor",StringComparison.OrdinalIgnoreCase))continue;
                string id=Path.GetFileNameWithoutExtension(f.Name);
                bool child=id.StartsWith("agent-",StringComparison.Ordinal) && f.FullName.Contains(Path.DirectorySeparatorChar+"subagents"+Path.DirectorySeparatorChar);
                Guid guid;
                if (!child && !Guid.TryParse(id,out guid)) continue;
                Map doc;
                live.TryGetValue(id,out doc);
                Entry e=Cached(f,next,delegate { return ClaudeTail(f,id,doc!=null,child); });
                if (e==null) continue;
                Row r=Copy(e.Item);
                if (doc!=null) ClaudeLive(r,doc);
                seen.Add(id);
                yield return new Entry { Item=r, Child=child, Running=doc!=null };
            }
            foreach (var pair in live)
            {
                if (seen.Contains(pair.Key)) continue;
                Row r=NewRow(Claude,pair.Key,DateTime.MinValue);
                ClaudeLive(r,pair.Value);
                yield return new Entry { Item=r, Running=true };
            }
        }
        static void ClaudeLive(Row r, Map doc)
        {
            string name=Short(Str(doc,"name"));
            if (name!="") r.Title=name;
            DateTime stamp=Unix(Num(doc,"statusUpdatedAt")/1000);
            if (stamp==DateTime.MinValue) stamp=Unix(Num(doc,"updatedAt")/1000);
            if (stamp>r.Utc) r.Utc=stamp;
            switch(Str(doc,"status"))
            {
                case "idle": case "ready": r.State="待機"; break;
                case "working": case "running": case "busy": case "processing": r.State="作業中"; break;
                case "waiting_for_permission": case "waiting_for_input": case "needs_input":
                case "permission": case "blocked": case "waiting": r.State="要確認"; break;
                default: r.State="不明"; break;
            }
            r.Detail="起動中の Claude Code が記録した状態";
            switch(Str(doc,"status")){
                case "waiting_for_permission":case "permission":r.Detail+=" ・ 承認待ち";break;
                case "waiting_for_input":case "needs_input":r.Detail+=" ・ 入力待ち";break;
            }
        }
        // Keep reply metadata paired. A missing setting on the newest answer
        // must not inherit the effort of an older turn or a global default.
        static string ReplyModel(string value)
        {
            string model=Short(value);
            return Regex.IsMatch(model,@"\A[a-zA-Z0-9][a-zA-Z0-9_.:/\[\]-]{0,85}\z") ? model : "";
        }
        static void ClaudeReply(Row r,Map doc,Map message)
        {
            bool error=Object.Equals(Get(doc,"isApiErrorMessage"),true) || Str(message,"model")=="<synthetic>";
            if (!error) r.Model=ReplyModel(Str(message,"model"));
            if (r.Model!="") r.ModelSource="Claude Code の直近の応答";
            else
            {
                r.Model=ReplyModel(Str(doc,"requestedModel"));
                if (r.Model!="") r.ModelSource="Claude Code のリクエスト設定";
            }
            r.Effort=Str(doc,"effort");
            if (r.Effort!="") r.EffortSource=error?"Claude Code のリクエスト設定":"Claude Code の直近の応答";
            else if (Get(doc,"effort")==null)
            {
                r.Effort=Str(doc,"perTurnEffort");
                if (r.Effort!="") r.EffortSource="Claude Code のターン設定";
            }
        }
        static Entry ClaudeTail(FileInfo f,string id,bool live,bool child)
        {
            var r=NewRow(Claude,id,f.LastWriteTimeUtc);
            bool title=false,reply=false;
            // Subagent answers can be larger than 16 KiB. Bound them in
            // exactly the same way as ordinary inactive sessions.
            foreach (string line in Lines(f,live ? 327680 : 65536))
            {
                if (!line.Contains("\"assistant\"") && !line.Contains("\"custom-title\"") &&
                    !line.Contains("\"agent-name\"") && !line.Contains("\"stop_hook_summary\"")) continue;
                Map doc=Parse(line) as Map;
                string kind=Str(doc,"type");
                if (!title && (kind=="custom-title" || kind=="agent-name"))
                {
                    string name=Short(Str(doc,kind=="custom-title" ? "customTitle" : "agentName"));
                    if (name!="") { r.Title=name; title=true; }
                }
                else if (kind=="assistant")
                {
                    Map message=Get(doc,"message") as Map;
                    if (!reply) { ClaudeReply(r,doc,message); reply=true; }
                    if (r.State=="不明")
                    {
                        string reason=Str(message,"stop_reason");
                        if (reason=="end_turn" || reason=="stop_sequence")
                        { r.State="完了"; r.Detail="直近の応答が完了"; }
                        else if (reason=="max_tokens") { r.State="中断"; r.Detail="応答の上限に到達"; }
                        else if (reason=="tool_use") { r.State="作業中"; r.Detail="履歴のツール実行から推定"; }
                        DateTime stamp=Date(Str(doc,"timestamp"));
                        if (stamp!=DateTime.MinValue) r.Utc=stamp;
                    }
                }
                else if (kind=="system" && Str(doc,"subtype")=="stop_hook_summary" && r.State=="不明")
                {
                    r.State="不明";
                    r.Detail="直近の応答の停止記録。現在の起動は未確認";
                }
                if ((title || live) && reply && r.State!="不明") break;
            }
            return new Entry { Item=r, Child=child };
        }

        static IEnumerable<Entry> ReadGrok(string dir, Dictionary<string,Entry> next)
        {
            var live = new HashSet<string>(IgnoreCase);
            var active = Parse(Read(new FileInfo(Path.Combine(dir,"active_sessions.json")),524288,false)) as object[];
            if (active!=null) foreach (object o in active)
            {
                Map m=o as Map;
                string id=Str(m,"session_id");
                if (id!="" && HasProcess(m)) live.Add(id);
            }
            foreach (FileInfo f in Files(Path.Combine(dir,"sessions"),"summary.json",3))
            {
                Map doc=Parse(Read(f,524288,false)) as Map;
                string id=Str(Get(doc,"info") as Map,"id");
                if (id=="") continue;
                var events=new FileInfo(Path.Combine(f.DirectoryName,"events.jsonl"));
                var e=Cached(events,next,delegate { return GrokTail(events,id); });
                Row r=e!=null ? Copy(e.Item) : NewRow(Grok,id,DateTime.MinValue);
                if (r.Utc==DateTime.MinValue) r.Utc=Date(Str(doc,"updated_at"));
                if (r.Utc==DateTime.MinValue) r.Utc=f.LastWriteTimeUtc;
                string title=Short(Str(doc,"generated_title"));
                if (title=="") title=Short(Str(doc,"agent_name"));
                if (title!="") r.Title=title;
                // Build's response can name a different model (e.g. a
                // "-build" variant) than the saved selector in summary.json.
                // Cache by the history file itself, independent of the events.
                var history=new FileInfo(Path.Combine(f.DirectoryName,"chat_history.jsonl"));
                var response=Cached(history,next,delegate { return GrokReply(history,id); });
                if (response!=null && response.Item!=null && response.Item.Id==id)
                {
                    Row answer=response.Item;
                    r.Model=answer.Model;
                    r.ModelSource=answer.ModelSource;
                    r.Effort=answer.Effort;
                    r.EffortSource=answer.EffortSource;
                }
                else
                {
                    r.Model=ReplyModel(Str(doc,"current_model_id"));
                    r.Effort=Str(doc,"reasoning_effort");
                    if (r.Model!="") r.ModelSource="Grok Build の会話設定";
                    if (r.Effort!="") r.EffortSource="Grok Build の会話設定";
                }
                bool running=live.Remove(id);
                if (running)
                {
                    if (r.State=="完了" || (r.State=="不明" && Num(doc,"num_chat_messages")==0))
                    {
                        r.State="待機";
                        r.Detail="起動中。進行中のターンは未検出";
                    }
                    else r.Detail+="（起動を確認）";
                }
                Map signals=Parse(Read(new FileInfo(Path.Combine(f.DirectoryName,"signals.json")),262144,false)) as Map;
                double window=Num(signals,"contextWindowTokens"), used=Num(signals,"contextTokensUsed");
                if (window>0 && used>=0 && used<=window)
                    r.Detail+=" ・ 会話の文脈残り "+(window-used).ToString("N0")+" / "+window.ToString("N0")+" tokens（契約枠とは別）";
                yield return new Entry { Item=r, Child=Str(doc,"session_kind")=="subagent", Running=running };
            }
            foreach (string id in live)
            {
                var r=NewRow(Grok,id,DateTime.MinValue);
                r.Detail="起動を確認。ターンの状態は未確認";
                yield return new Entry { Item=r, Running=true };
            }
        }
        static Entry GrokReply(FileInfo f,string id)
        {
            foreach (string line in Lines(f,65536))
            {
                if (!line.Contains("\"assistant\"")) continue;
                Map doc=Parse(line) as Map;
                if (Str(doc,"type")!="assistant") continue;
                var r=NewRow(Grok,id,DateTime.MinValue);
                r.Model=ReplyModel(Str(doc,"model_id"));
                r.Effort=Str(doc,"reasoning_effort");
                if (r.Model!="") r.ModelSource="Grok Build の直近の応答";
                if (r.Effort!="") r.EffortSource="Grok Build の直近の応答";
                return new Entry { Item=r };
            }
            return new Entry();
        }
        static Entry GrokTail(FileInfo f,string id)
        {
            Row r=NewRow(Grok,id,f.LastWriteTimeUtc);
            foreach (string l in Lines(f,16384))
            {
                Map doc=Parse(l) as Map;
                string kind=Str(doc,"type");
                if (kind=="turn_ended")
                {
                    string result=Str(doc,"outcome");
                    if (result=="completed") { r.State="完了"; r.Detail="直近のターンが完了"; }
                    else if (result=="cancelled" || result=="canceled") { r.State="中断"; r.Detail="直近のターンが中断"; }
                    else { r.State="要確認"; r.Detail="ターンの終了結果を確認してください"; }
                }
                else if (kind=="permission_requested" || (kind=="phase_changed" && Str(doc,"phase")=="permission_prompt"))
                { r.State="要確認"; r.Detail="履歴に許可の要求"; }
                else if (kind=="turn_started" || kind=="tool_started" || kind=="tool_completed" || kind=="phase_changed" ||
                    kind=="permission_resolved" || kind=="first_token" || kind=="loop_started")
                { r.State="作業中"; r.Detail="履歴の直近の活動から推定"; }
                else continue;
                DateTime stamp=Date(Str(doc,"ts"));
                if (stamp!=DateTime.MinValue) r.Utc=stamp;
                break;
            }
            return new Entry { Item=r };
        }
    }
}
