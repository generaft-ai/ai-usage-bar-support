using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Sakana Code, not the web Console. Only the shared index and project-local
    // transcripts described in SakanaAI/SakanaCode are considered. "title" in
    // the index is the first user input. Do not select or display it.
    internal static class SakanaSessions
    {
        const string Sql = "winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db,byte[] query,int bytes,out IntPtr cursor,IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr cursor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text16(IntPtr cursor,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern long sqlite3_column_int64(IntPtr cursor,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr cursor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);

        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static readonly StringComparer IgnoreCase=StringComparer.OrdinalIgnoreCase;
        static readonly object Gate=new object();
        static Dictionary<string,Observation> cache=new Dictionary<string,Observation>(IgnoreCase);
        static Dictionary<string,Observation> extraCache=new Dictionary<string,Observation>(IgnoreCase);
        sealed class Observation
        {
            public DateTime Stamp, Utc, EventStamp;
            public long Size, EventSize;
            public string State, Detail;
        }
        internal static List<Row> Scan()
        {
            string home=Environment.GetEnvironmentVariable("SAKANA_HOME");
            if (String.IsNullOrWhiteSpace(home))
                home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".sakana");
            return ScanAt(home,DateTime.UtcNow);
        }

        // Opt-in, PC-only source. Store the canonical sessions directory,
        // never its rows or any session content. Never follow a project index
        // outside the chosen directory or fold these rows into automatic sharing.
        const string FolderTag="Sakana.Sessions.v1\n";
        static string Setting(string folder){return Path.Combine(folder,"sakana-sessions-folder.bin");}
        internal static bool HasExtraFolder {
            get {return Regular(new FileInfo(Setting(Feeds.Root)));}
        }
        static string ExtraDirectory(string path)
        {
            string local=LocalDirectory(path);
            if(local==null)return null;
            var d=new DirectoryInfo(local);
            if(IgnoreCase.Equals(d.Name,"sessions") && d.Parent!=null && IgnoreCase.Equals(d.Parent.Name,".sakana"))
                return d.FullName;
            string folder=IgnoreCase.Equals(d.Name,".sakana")?d.FullName:Path.Combine(d.FullName,".sakana");
            return LocalDirectory(Path.Combine(folder,"sessions"));
        }
        internal static void SetExtraFolder(string path){SetExtraFolderIn(Feeds.Root,path);}
        internal static void SetExtraFolderIn(string settings,string path)
        {
            string target=Setting(settings);
            if(path==""){
                if(File.Exists(target)){
                    if(LocalDirectory(settings)==null || !Regular(new FileInfo(target)))throw new IOException();
                    File.Delete(target);
                }
                return;
            }
            string dir=ExtraDirectory(path);
            if(dir==null)throw new ArgumentException("この PC の .sakana\\sessions がある作業フォルダーを選んでください。");
            Desk.Write(target,Desk.Seal(FolderTag+dir));
        }
        internal static List<Row> ScanExtra(){return ScanExtraIn(Feeds.Root,DateTime.UtcNow);}
        internal static string ExtraPathIn(string settings)
        {
            try{
                var setting=new FileInfo(Setting(settings));
                if(!Regular(setting) || setting.Length>16384)return null;
                string saved=Desk.Unseal(Sharing.ReadBytes(setting.FullName));
                if(!saved.StartsWith(FolderTag,StringComparison.Ordinal))return null;
                string path=saved.Substring(FolderTag.Length);
                string dir=ExtraDirectory(path);
                if(dir!=null && IgnoreCase.Equals(path,dir))return dir;
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
             catch(FormatException){}catch(System.Security.Cryptography.CryptographicException){}
            return null;
        }
        internal static List<Row> ScanExtraIn(string settings,DateTime now)
        {
            lock(Gate){
                var rows=new Dictionary<string,Row>(IgnoreCase);
                var next=new Dictionary<string,Observation>(IgnoreCase);
                try{
                    string dir=ExtraPathIn(settings);
                    if(dir!=null)ReadFolder(dir,now,rows,extraCache,next);
                }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
                finally{extraCache=next;}
                return rows.Values.OrderByDescending(r=>r.Utc).ToList();
            }
        }

        // Reject UNC paths, mapped drives, alternate streams and reparse points,
        // including any ancestor. An index row is not permission for a crawl.
        internal static string LocalDirectory(string path)
        {
            try
            {
                if (String.IsNullOrEmpty(path)) return null;
                if (path.StartsWith(@"\\?\",StringComparison.Ordinal)) path=path.Substring(4);
                if (!Regex.IsMatch(path,@"\A[A-Za-z]:[\\/]") || path.IndexOf(':',2)>=0 ||
                    path.Split('\\','/').Any(x=>x==".." || x=="."))
                    return null;
                var d=new DirectoryInfo(path);
                if (new DriveInfo(d.Root.FullName).DriveType!=DriveType.Fixed) return null;
                var chain=new Stack<DirectoryInfo>();
                for (var p=d;p!=null;p=p.Parent) chain.Push(p);
                foreach (var parent in chain)
                    if (!parent.Exists || (parent.Attributes&FileAttributes.ReparsePoint)!=0) return null;
                return d.FullName;
            }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (NotSupportedException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }
        static bool Valid(string id)
        {
            return id!=null && Regex.IsMatch(id,@"\A[A-Za-z0-9_-]{1,100}\z") &&
                !Regex.IsMatch(id,@"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9])\z",RegexOptions.IgnoreCase);
        }
        static bool Regular(FileInfo f)
        {
            return f.Exists && (f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0;
        }
        static DateTime Stamp(long ms)
        {
            return ms>0 && ms<=253402300799999L ? Epoch.AddMilliseconds(ms) : DateTime.MinValue;
        }
        static string Text(IntPtr st,int col)
        {
            return Marshal.PtrToStringUni(sqlite3_column_text16(st,col)) ?? "";
        }
        static Row NewRow(string id)
        {
            string suffix=Regex.IsMatch(id,@"\A[0-9]{13}-[a-fA-F0-9]{8}\z") ? "  ·  "+id.Substring(14) : "";
            return new Row {Provider="Sakana",Id=id,Title="Sakana Code"+suffix,Model="",State="不明",
                Detail="索引のみ。現在の稼働は未確認"};
        }

        static void ReadIndex(string home,DateTime now,Dictionary<string,Row> rows,Dictionary<string,string> projects)
        {
            IntPtr db=IntPtr.Zero, st=IntPtr.Zero;
            try
            {
                var file=new FileInfo(Path.Combine(home,"sessions.db"));
                if (!Regular(file)) return;
                foreach (string suffix in new[]{"-wal","-shm","-journal"})
                {
                    var side=new FileInfo(file.FullName+suffix);
                    if (side.Exists && !Regular(side)) return;
                }
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(file.FullName+"\0"),out db,1,IntPtr.Zero)!=0) return;
                const string fields="SELECT id,substr(project,1,1024),substr(model,1,96),updated_at,";
                const string tail=" FROM sessions WHERE turns>0 AND length(id) BETWEEN 1 AND 100 AND length(project)<=1024\0";
                if (sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(fields+"substr(reasoning_effort,1,33)"+tail),-1,out st,IntPtr.Zero)!=0 &&
                    sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(fields+"NULL"+tail),-1,out st,IntPtr.Zero)!=0)return;
                while (sqlite3_step(st)==100)
                {
                    string id=Text(st,0);
                    DateTime time=Stamp(sqlite3_column_int64(st,3));
                    Row prev;
                    if (!Valid(id) || time==DateTime.MinValue || time>now.AddMinutes(2) ||
                        (rows.TryGetValue(id,out prev) && prev.Utc>=time)) continue;
                    Row row=NewRow(id);
                    string model=Text(st,2);
                    if (Regex.IsMatch(model,@"\A(?:sakana[-/])?(?:fugu|namazu)(?:[-._a-z0-9]*)(?:\[1m\])?\z",RegexOptions.IgnoreCase))
                        row.Model=model;
                    row.Effort=Text(st,4);
                    row.ModelSource=row.EffortSource="Sakana Code の会話別設定";
                    row.Utc=time;
                    rows[id]=row;
                    projects[id]=Text(st,1);
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                if (st!=IntPtr.Zero) sqlite3_finalize(st);
                if (db!=IntPtr.Zero) sqlite3_close(db);
            }
        }

        // Read only the bounded tail. Ignore contents, tool arguments, errors,
        // queued inputs, titles and context counts (not account allowances).
        static IEnumerable<Map> TailRecords(FileInfo f)
        {
            const int MaxBytes=131072;
            byte[] buf;
            int count=0, first=0;
            using(var input=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                long size=input.Length;
                buf=new byte[(int)Math.Min(size,MaxBytes)];
                if (size>MaxBytes) input.Position=size-MaxBytes;
                while (count<buf.Length)
                {
                    int n=input.Read(buf,count,buf.Length-count);
                    if (n==0) break;
                    count+=n;
                }
                if (size>MaxBytes)
                {
                    first=Array.IndexOf(buf,(byte)10,0,count)+1;
                    if (first==0) yield break;
                }
            }
            string[] lines=Encoding.UTF8.GetString(buf,first,count-first).Split('\n');
            var json=new JavaScriptSerializer {MaxJsonLength=MaxBytes,RecursionLimit=32};
            for (int i=lines.Length-1;i>=0 && i>=lines.Length-512;i--)
            {
                if (String.IsNullOrWhiteSpace(lines[i])) continue;
                Map record;
                try { record=json.DeserializeObject(lines[i].TrimStart('\uFEFF')) as Map; }
                catch (ArgumentException) { continue; }
                catch (InvalidOperationException) { continue; }
                catch (FormatException) { continue; }
                catch (OverflowException) { continue; }
                if(record!=null)yield return record;
            }
        }
        static Observation Tail(FileInfo f,DateTime now)
        {
            foreach(var record in TailRecords(f)){
                object type,ts,role,calls;
                if (!record.TryGetValue("type",out type) ||
                    !record.TryGetValue("ts",out ts) || !(ts is long || ts is int)) continue;
                DateTime time=Stamp(Convert.ToInt64(ts));
                if (time==DateTime.MinValue || time>now.AddMinutes(2)) continue;
                var signal=new Observation{Utc=time,Size=f.Length,Stamp=f.LastWriteTimeUtc};
                switch (type as string)
                {
                    case "turn_failed":
                        signal.State="要確認"; signal.Detail="直近のターンでエラー"; return signal;
                    case "token_usage":
                        signal.State="待機"; signal.Detail="ターン末尾の使用記録。成否は未確認"; return signal;
                    case "message":
                        if (!record.TryGetValue("role",out role)) continue;
                        if ((role as string)=="assistant" &&
                            (!record.TryGetValue("tool_calls",out calls) || calls==null ||
                              (calls is object[] && ((object[])calls).Length==0)))
                        {
                            signal.State="待機"; signal.Detail="直近の応答を記録"; return signal;
                        }
                        if ((role as string)!="user" && (role as string)!="tool" && (role as string)!="assistant") continue;
                        signal.State="作業中"; signal.Detail="履歴の直近の活動から推定"; return signal;
                }
            }
            return null;
        }
        // SakanaAI/SakanaCode cli/src/headless/event_log.rs and core/src/protocol.rs.
        // Native events have no timestamp. Only pair a current sibling with
        // its own transcript, using the log's last write as the observation.
        static void ReadEvents(FileInfo file,Observation obs)
        {
            try{
                foreach(var e in TailRecords(file)){
                    var msg=Feeds.Get(e,"msg") as Map;
                    if(msg==null || String.IsNullOrEmpty(Feeds.Get(e,"id") as string) ||
                        String.IsNullOrEmpty(Feeds.Get(e,"sender_id") as string))continue;
                    switch(Feeds.Get(msg,"type") as string){
                        case "turn_complete":obs.State="完了";break;
                        case "turn_aborted":obs.State="中断";break;
                        case "error":obs.State="要確認";break;
                        case "turn_started":case "tool_call_begin":case "tool_call_end":
                        case "agent_message_delta":case "reasoning_summary_delta":obs.State="作業中";break;
                        case "user_message":case "token_usage":case "agent_message":return;
                        default:continue;
                    }
                    obs.Utc=file.LastWriteTimeUtc;
                    obs.Detail="Sakana Code の直近のターン ・ イベント記録の更新時刻";
                    return;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        static void Observe(FileInfo file,string id,DateTime now,Dictionary<string,Row> rows,
            Dictionary<string,Observation> previous,Dictionary<string,Observation> next)
        {
            try
            {
                if (!Valid(id) || !Regular(file) || next.ContainsKey(file.FullName)) return;
                Observation obs;
                var events=new FileInfo(Path.ChangeExtension(file.FullName,"events.jsonl"));
                bool usable=Regular(events) && events.LastWriteTimeUtc>=file.LastWriteTimeUtc &&
                    events.LastWriteTimeUtc<=now.AddMinutes(2);
                var eventStamp=usable?events.LastWriteTimeUtc:DateTime.MinValue;
                long eventSize=usable?events.Length:0;
                if (!previous.TryGetValue(file.FullName,out obs) || obs.Size!=file.Length || obs.Stamp!=file.LastWriteTimeUtc ||
                    obs.EventStamp!=eventStamp || obs.EventSize!=eventSize){
                    obs=Tail(file,now);
                    if(obs==null)return;
                    obs.EventStamp=eventStamp;obs.EventSize=eventSize;
                    if(usable && eventStamp>=obs.Utc)ReadEvents(events,obs);
                }
                if (obs==null || obs.Utc>now.AddMinutes(2)) return;
                next[file.FullName]=obs;
                Row row;
                if (!rows.TryGetValue(id,out row)) row=NewRow(id);
                if (row.Utc>obs.Utc && (row.State!="不明" || row.Utc-obs.Utc>TimeSpan.FromMinutes(5))) return;
                row.Utc=obs.Utc;
                if (obs.State=="作業中" && obs.Utc<now.AddMinutes(-5))
                { row.State="不明"; row.Detail="古い活動記録。現在の稼働は未確認"; }
                else { row.State=obs.State; row.Detail=obs.Detail; }
                rows[id]=row;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
        }

        static void ReadFolder(string dir,DateTime now,Dictionary<string,Row> rows,
            Dictionary<string,Observation> previous,Dictionary<string,Observation> next)
        {
            // No recursion. Side logs require the corresponding transcript.
            foreach(FileInfo f in new DirectoryInfo(dir).EnumerateFiles("*.jsonl"))
                if(f.Extension.Equals(".jsonl",StringComparison.OrdinalIgnoreCase))
                    Observe(f,Path.GetFileNameWithoutExtension(f.Name),now,rows,previous,next);
        }

        internal static List<Row> ScanAt(string home,DateTime now)
        {
            lock (Gate)
            {
                home=LocalDirectory(home);
                if (home==null) return new List<Row>();
                var rows=new Dictionary<string,Row>(IgnoreCase);
                var next=new Dictionary<string,Observation>(IgnoreCase);
                var projects=new Dictionary<string,string>(IgnoreCase);
                var directories=new Dictionary<string,string>(IgnoreCase);
                ReadIndex(home,now,rows,projects);
                foreach (var entry in projects)
                {
                    try
                    {
                        string dir;
                        if (!directories.TryGetValue(entry.Value,out dir))
                        {
                            dir=LocalDirectory(Path.Combine(entry.Value,".sakana","sessions"));
                            directories[entry.Value]=dir;
                        }
                        if (dir!=null) Observe(new FileInfo(Path.Combine(dir,entry.Key+".jsonl")),entry.Key,now,rows,cache,next);
                    }
                    catch (ArgumentException) { }
                    catch (IOException) { }
                }
                // Also supports sessions belonging directly to the home project.
                // Do not recurse or use .events.jsonl as a standalone session.
                try
                {
                    string dir=LocalDirectory(Path.Combine(home,"sessions"));
                    if (dir!=null)ReadFolder(dir,now,rows,cache,next);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                cache=next;
                return rows.Values.OrderByDescending(r=>r.Utc).ToList();
            }
        }
    }
}
