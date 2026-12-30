using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Selected-session, local-only readers. Deliberately excludes drafts, previews,
    // generated titles, queue entries, credentials, binaries and model replies.
    internal static class MorePrompts
    {
        const int MaxLine=2*1024*1024;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static object Get(Map row,string field)
        {
            object obj;
            return row!=null && row.TryGetValue(field,out obj)?obj:null;
        }
        static bool SessionName(string value)
        {
            return !String.IsNullOrEmpty(value) && Regex.IsMatch(value,@"\A[A-Za-z0-9_-]{1,100}\z") &&
                !Regex.IsMatch(value,@"\A(?:CON|NUL|PRN|AUX|LPT[0-9]|COM[0-9])\z",RegexOptions.IgnoreCase);
        }
        static string Folder(string path)
        {
            if(String.IsNullOrEmpty(path)) return null;
            if(path.StartsWith(@"\\?\",StringComparison.Ordinal)) path=path.Substring(4);
            if(!Regex.IsMatch(path,@"\A[A-Za-z]:[\\/]") || path.IndexOf(':',2)>=0 ||
               path.Split('\\','/').Any(p=>p=="." || p=="..")) return null;
            var dir=new DirectoryInfo(path);
            if(new DriveInfo(dir.Root.FullName).DriveType!=DriveType.Fixed) return null;
            var folders=new Stack<DirectoryInfo>();
            for(var p=dir;p!=null;p=p.Parent) folders.Push(p);
            foreach(var p in folders)
                if(!p.Exists || (p.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline))!=0) return null;
            return dir.FullName;
        }
        static string LocalFile(string parent,string file)
        {
            string dir=Folder(parent);
            if(dir==null) return null;
            var f=new FileInfo(Path.Combine(dir,file));
            return f.Exists && (f.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline))==0?f.FullName:null;
        }
        static DateTime At(object value)
        {
            if(!(value is long)) return DateTime.MinValue;
            long ms=(long)value;
            if(ms<946684800000L || ms>=(long)(DateTime.UtcNow.AddMinutes(2)-Epoch).TotalMilliseconds)
                return DateTime.MinValue;
            return Epoch.AddMilliseconds(ms);
        }
        static PromptItem Result(Row row,string text,object time)
        {
            var utc=At(time);
            if(utc==DateTime.MinValue || String.IsNullOrWhiteSpace(text) || text.IndexOf('\0')>=0) return null;
            return new PromptItem{Provider=row.Provider,Session=row.Id,Text=text,Utc=utc};
        }
        static PromptItem Decode(Row row,Map record)
        {
            switch(row.Provider)
            {
                case "Antigravity":
                    // The CLI's input history has a display string, conversation ID and
                    // Unix millisecond timestamp. Commands use a separate type.
                    if(record.Count!=4 || !(Get(record,"workspace") is string) ||
                        !String.Equals(Get(record,"conversationId") as string,row.Id,StringComparison.OrdinalIgnoreCase)) return null;
                    if(((string)Get(record,"workspace")).Replace('/','\\').TrimEnd('\\').EndsWith(
                        @"\AIUsageBar\Sessions\AntigravityMonitor",StringComparison.OrdinalIgnoreCase))return null;
                    string display=Get(record,"display") as string;
                    if(String.IsNullOrEmpty(display) || display.TrimStart().StartsWith("/",StringComparison.Ordinal)) return null;
                    return Result(row,display,Get(record,"timestamp"));
                case "Kimi":
                    // MoonshotAI/kimi-code, main agent wire protocol. Prompts also include
                    // cron, hooks, injections and retries; origin.kind must say user.
                    if(!row.Id.StartsWith("cli:",StringComparison.Ordinal) ||
                       (Get(record,"type") as string)!="turn.prompt" ||
                       (Get(Get(record,"origin") as Map,"kind") as string)!="user" ||
                       (record.ContainsKey("agentId") && (Get(record,"agentId") as string)!="main")) return null;
                    object[] parts=Get(record,"input") as object[];
                    if(parts==null) return null;
                    var text=new List<string>();
                    foreach(object part in parts)
                    {
                        var p=part as Map;
                        if((Get(p,"type") as string)=="text" && Get(p,"text") is string)
                            text.Add((string)Get(p,"text"));
                    }
                    return Result(row,String.Join("\n",text),Get(record,"time"));
                case "Sakana":
                    // SakanaAI/SakanaCode Message::is_user_input excludes reports submitted
                    // to the parent as role=user with a subagent author.
                    if((Get(record,"type") as string)!="message" || (Get(record,"role") as string)!="user" ||
                       Get(record,"author")!=null || Get(record,"tool_call_id")!=null || Get(record,"tool_calls")!=null ||
                       (record.ContainsKey("is_cmd") && !Object.Equals(Get(record,"is_cmd"),false))) return null;
                    return Result(row,Get(record,"content") as string,Get(record,"ts"));
                default: return null;
            }
        }
        static Map Parse(string line)
        {
            if(String.IsNullOrWhiteSpace(line) || line.Length>MaxLine) return null;
            try
            {
                return new JavaScriptSerializer{MaxJsonLength=MaxLine,RecursionLimit=32}
                    .DeserializeObject(line.TrimStart('\ufeff')) as Map;
            }
            catch(ArgumentException){} catch(FormatException){} catch(InvalidOperationException){} catch(OverflowException){}
            return null;
        }
        // Stream a fixed snapshot and discard oversized records without materializing them.
        static IEnumerable<string> Lines(string path,Action<int> progress)
        {
            using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var line=new MemoryStream())
            {
                long left=input.Length;
                byte[] block=new byte[16384];
                bool skip=false;
                while(left>0)
                {
                    int requested=(int)Math.Min(left,block.Length);
                    if(progress!=null)progress(requested);
                    int n=input.Read(block,0,requested);
                    if(n==0) yield break;
                    left-=n;
                    int pos=0;
                    while(pos<n)
                    {
                        int lf=Array.IndexOf(block,(byte)10,pos,n-pos);
                        int end=lf<0?n:lf;
                        if(line.Length+end-pos>MaxLine) skip=true;
                        if(!skip) line.Write(block,pos,end-pos);
                        if(lf>=0 || left==0)
                        {
                            if(!skip && line.Length>0)
                            {
                                string s=null;
                                try { s=Utf8.GetString(line.GetBuffer(),0,(int)line.Length); } catch(DecoderFallbackException){}
                                if(s!=null) yield return s;
                            }
                            line.SetLength(0); skip=false;
                        }
                        pos=end+1;
                    }
                }
            }
        }
        static string KimiPath(string home,string id,Action<int> progress)
        {
            if(!SessionName(id) || id.Length<8 || id.Length>90 || String.IsNullOrEmpty(home)) return null;
            string sessions=Folder(Path.Combine(home,"sessions"));
            if(sessions==null) return null;
            string selected=null;
            foreach(var workspace in Directory.EnumerateDirectories(sessions))
            {
                if(progress!=null)progress(0);
                string path=Folder(Path.Combine(workspace,id));
                if(path==null) continue;
                if(selected!=null) return null; // Ambiguous ID across workspaces.
                selected=path;
            }
            if(selected==null) return null;
            var meta=LocalFile(selected,"state.json") ?? LocalFile(Path.Combine(selected,"session-meta"),"state.json");
            if(meta==null || new FileInfo(meta).Length>1048576) return null;
            if(progress!=null)progress((int)new FileInfo(meta).Length);
            var state=Parse(File.ReadAllText(meta,Utf8));
            // Forked histories may contain prompts copied from another conversation.
            if(state==null || Object.Equals(Get(state,"archived"),true) || Get(state,"forkedFrom")!=null) return null;
            return LocalFile(Path.Combine(selected,"agents","main"),"wire.jsonl");
        }
        const string Lib="winsqlite3.dll";
        const CallingConvention C=CallingConvention.Cdecl;
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Lib,CallingConvention=C)]
        static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Lib,CallingConvention=C)]
        static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int n,out IntPtr st,IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Lib,CallingConvention=C)]
        static extern int sqlite3_bind_text(IntPtr st,int index,byte[] value,int n,IntPtr destructor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Lib,CallingConvention=C)]
        static extern int sqlite3_step(IntPtr st);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Lib,CallingConvention=C)]
        static extern IntPtr sqlite3_column_text16(IntPtr st,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Lib,CallingConvention=C)]
        static extern int sqlite3_finalize(IntPtr st);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Lib,CallingConvention=C)]
        static extern int sqlite3_close(IntPtr db);
        static string SakanaPath(string home,string id)
        {
            if(!SessionName(id) || Folder(home)==null) return null;
            string direct=LocalFile(Path.Combine(home,"sessions"),id+".jsonl");
            string dbPath=LocalFile(home,"sessions.db");
            if(dbPath==null) return direct;
            foreach(string suffix in new[]{"-shm","-wal","-journal"})
                if(File.Exists(dbPath+suffix) && LocalFile(home,"sessions.db"+suffix)==null) return null;
            IntPtr db=IntPtr.Zero,st=IntPtr.Zero;
            try
            {
                // Bind only the selected ID. No display titles or other sessions are read.
                const string sql="SELECT project FROM sessions WHERE id=?1 AND turns>0 AND length(project) BETWEEN 1 AND 1024 LIMIT 2\0";
                if(sqlite3_open_v2(Utf8.GetBytes(dbPath+"\0"),out db,1,IntPtr.Zero)!=0 ||
                   sqlite3_prepare_v2(db,Utf8.GetBytes(sql),-1,out st,IntPtr.Zero)!=0 ||
                   sqlite3_bind_text(st,1,Utf8.GetBytes(id+"\0"),-1,new IntPtr(-1))!=0) return null;
                int rc=sqlite3_step(st);
                if(rc==101) return direct;
                if(rc!=100) return null;
                string project=Folder(Marshal.PtrToStringUni(sqlite3_column_text16(st,0)));
                if(project==null || sqlite3_step(st)!=101) return null;
                string selected=LocalFile(Path.Combine(project,".sakana","sessions"),id+".jsonl");
                if(direct!=null && !String.Equals(direct,selected,StringComparison.OrdinalIgnoreCase)) return null;
                return selected;
            }
            finally
            {
                if(st!=IntPtr.Zero) sqlite3_finalize(st);
                if(db!=IntPtr.Zero) sqlite3_close(db);
            }
        }
        static string Resolve(Row row,string home,string kimi,string sakana,Action<int> progress)
        {
            if(row==null || String.IsNullOrEmpty(row.Id)) return null;
            if(row.Provider=="Antigravity")
            {
                Guid guid;
                if(!Guid.TryParseExact(row.Id,"D",out guid) || guid==Guid.Empty) return null;
                return LocalFile(Path.Combine(home,".gemini","antigravity-cli"),"history.jsonl");
            }
            if(row.Provider=="Kimi" && row.Id.StartsWith("cli:",StringComparison.Ordinal))
                return KimiPath(kimi,row.Id.Substring(4),progress);
            if(row.Provider=="Sakana") return SakanaPath(sakana,row.Id);
            return null;
        }
        internal static IEnumerable<PromptItem> ReadAt(Row row,string home,string kimi,string sakana,Action<int> progress=null)
        {
            string path;
            try { path=Resolve(row,home,kimi,sakana,progress); }
            catch(IOException){yield break;} catch(UnauthorizedAccessException){yield break;}
            catch(ArgumentException){yield break;} catch(NotSupportedException){yield break;}
            catch(DllNotFoundException){yield break;} catch(EntryPointNotFoundException){yield break;}
            if(path==null) yield break;
            using(var reader=Lines(path,progress).GetEnumerator())
            {
                for(;;)
                {
                    try { if(!reader.MoveNext())yield break; }
                    catch(IOException){yield break;} catch(UnauthorizedAccessException){yield break;}
                    string line=reader.Current;
                    if(row.Provider=="Antigravity" && line.IndexOf(row.Id,StringComparison.OrdinalIgnoreCase)<0) continue;
                    Map record=Parse(line);
                    if(record==null) continue;
                    var value=Decode(row,record);
                    if(value!=null) yield return value;
                }
            }
        }
        internal static IEnumerable<PromptItem> Read(Row row)
        {
            return Read(row,null);
        }
        internal static IEnumerable<PromptItem> Read(Row row,Action<int> progress)
        {
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string kimi=Environment.GetEnvironmentVariable("KIMI_CODE_HOME");
            string sakana=Environment.GetEnvironmentVariable("SAKANA_HOME");
            if(String.IsNullOrWhiteSpace(kimi)) kimi=Path.Combine(home,".kimi-code");
            if(String.IsNullOrWhiteSpace(sakana)) sakana=Path.Combine(home,".sakana");
            return ReadAt(row,home,kimi,sakana,progress);
        }
    }
}
