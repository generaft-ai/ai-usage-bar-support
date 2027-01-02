using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace UsageSessions
{
    // Local report only. A Linux CLI working in a Windows project may leave a
    // transcript here even when its account index lives on another machine.
    // Probe only the immediate .sakana/sessions folder of known workspaces.
    internal static class SakanaActivity
    {
        const string Sql="winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db,byte[] query,int bytes,out IntPtr cursor,IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr cursor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text16(IntPtr cursor,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr cursor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);

        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static readonly StringComparer IgnoreCase=StringComparer.OrdinalIgnoreCase;
        static readonly object Gate=new object();
        static Dictionary<string,Sample> cache=new Dictionary<string,Sample>(IgnoreCase);
        sealed class Sample
        {
            internal long Size;
            internal DateTime Stamp,Latest;
            internal bool Input,Future;
        }
        static bool Regular(FileInfo file)
        {
            return file.Exists && (file.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0;
        }
        static void CodexRoots(string dir,HashSet<string> roots)
        {
            dir=SakanaSessions.LocalDirectory(dir);
            if(dir==null)return;
            IntPtr db=IntPtr.Zero, st=IntPtr.Zero;
            try{
                var file=new DirectoryInfo(dir).EnumerateFiles("state_*.sqlite")
                    .Where(x=>Regex.IsMatch(x.Name,@"\Astate_[0-9]+\.sqlite\z") && Regular(x))
                    .OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
                if(file==null)return;
                foreach(string suffix in new[]{"-wal","-shm","-journal"}){
                    var side=new FileInfo(file.FullName+suffix);
                    if(side.Exists && !Regular(side))return;
                }
                if(sqlite3_open_v2(Encoding.UTF8.GetBytes(file.FullName+"\0"),out db,1,IntPtr.Zero)!=0)return;
                const string query="SELECT cwd FROM threads WHERE typeof(cwd)='text' AND length(cwd) BETWEEN 3 AND 1024 "+
                    "AND instr(cwd,char(0))=0 GROUP BY cwd ORDER BY max(updated_at) DESC LIMIT 256\0";
                if(sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(query),-1,out st,IntPtr.Zero)!=0)return;
                while(sqlite3_step(st)==100)roots.Add(Marshal.PtrToStringUni(sqlite3_column_text16(st,0)));
            }catch(IOException){}catch(UnauthorizedAccessException){}
             catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
            finally{
                if(st!=IntPtr.Zero)sqlite3_finalize(st);
                if(db!=IntPtr.Zero)sqlite3_close(db);
            }
        }
        // Skip unknown properties, including content and attachments. Never
        // search free text for a model, role, date or workspace name.
        static string Metadata(byte[] bytes,int start,int size,Sample sample,DateTime limit)
        {
            int end=start+size;
            while(start<end && (bytes[start]==32 || bytes[start]==9 || bytes[start]==13))start++;
            while(start<end && (bytes[end-1]==32 || bytes[end-1]==9 || bytes[end-1]==13 || bytes[end-1]==10))end--;
            if(start>=end || bytes[start]!='{' || bytes[end-1]!='}')return null;
            size=end-start;
            string type=null,role=null,cwd=null;
            long ms=0;
            bool author=false;
            var fields=new HashSet<string>();
            try{
                using(var reader=JsonReaderWriterFactory.CreateJsonReader(bytes,start,size,
                    new XmlDictionaryReaderQuotas{MaxDepth=32,MaxStringContentLength=1024})){
                    if(reader.MoveToContent()!=XmlNodeType.Element || reader.GetAttribute("type")!="object")return null;
                    reader.ReadStartElement();
                    while(reader.MoveToContent()==XmlNodeType.Element){
                        string key=reader.LocalName;
                        if(sample==null ? key!="cwd" : (key!="role" && key!="type" && key!="ts" && key!="author")){
                            reader.Skip();continue;
                        }
                        if(!fields.Add(key))return null;
                        string valueType=reader.GetAttribute("type");
                        if(key=="author"){
                            author=valueType!="null";
                            reader.Skip();continue;
                        }
                        if(key=="ts"){
                            if(valueType!="number" || !Int64.TryParse(reader.ReadElementContentAsString(),
                                NumberStyles.None,CultureInfo.InvariantCulture,out ms))return null;
                            continue;
                        }
                        if(valueType!="string")return null;
                        string value=reader.ReadElementContentAsString();
                        if(key=="cwd")cwd=value;
                        else if(key=="role")role=value;
                        else type=value;
                    }
                    reader.ReadEndElement();
                    if(reader.MoveToContent()!=XmlNodeType.None)return null;
                }
            }catch(XmlException){return null;}catch(ArgumentException){return null;}
             catch(InvalidOperationException){return null;}catch(FormatException){return null;}
            if(sample==null)return cwd;
            if(ms<=0 || ms>253402300799999L)return null;
            var stamp=Epoch.AddMilliseconds(ms);
            if(stamp>limit){sample.Future=true;return null;}
            // SakanaAI/SakanaCode core/src/client/message.rs is_user_input:
            // a sub-agent report has role=user but a non-null author.
            if(type=="message"){
                if(role!="user" && role!="assistant" && role!="tool")return null;
                if(role=="user" && !author)sample.Input=true;
            }else if(type!="token_usage" && type!="turn_failed" && type!="compaction")return null;
            if(stamp>sample.Latest)sample.Latest=stamp;
            return null;
        }
        static void ClaudeRoots(string dir,HashSet<string> roots)
        {
            try{
                if(String.IsNullOrWhiteSpace(dir))return;
                dir=SakanaSessions.LocalDirectory(Path.Combine(dir,"sessions"));
                if(dir==null)return;
                foreach(var file in new DirectoryInfo(dir).EnumerateFiles("*.json")
                    .Where(x=>Regex.IsMatch(x.Name,@"\A[0-9]+\.json\z") && Regular(x) && x.Length<=65536)
                    .OrderByDescending(x=>x.LastWriteTimeUtc).Take(256)){
                    try{
                        using(var stream=Open(file)){
                            var bytes=new byte[(int)Math.Min(stream.Length,65536)];
                            if(stream.Length>bytes.Length || !Fill(stream,bytes))continue;
                            string cwd=Metadata(bytes,0,bytes.Length,null,DateTime.MinValue);
                            if(!String.IsNullOrEmpty(cwd))roots.Add(cwd);
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
        }
        static FileStream Open(FileInfo file)
        {
            return new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        }
        static bool Fill(FileStream stream,byte[] bytes)
        {
            int offset=0;
            while(offset<bytes.Length){
                int n=stream.Read(bytes,offset,bytes.Length-offset);
                if(n==0)return false;
                offset+=n;
            }
            return true;
        }
        // Bound each read even for a very large audit log. The beginning
        // establishes who submitted input and the end supplies the last time.
        static Sample Read(FileInfo file,DateTime now)
        {
            const int Window=262144;
            Sample value;
            if(cache.TryGetValue(file.FullName,out value) && value.Size==file.Length &&
                value.Stamp==file.LastWriteTimeUtc && !value.Future && value.Latest<=now.AddMinutes(2))return value;
            value=new Sample{Size=file.Length,Stamp=file.LastWriteTimeUtc};
            using(var stream=Open(file)){
                long length=stream.Length;
                byte[] bytes=new byte[(int)Math.Min(length,length>2*Window ? Window : 2*Window)];
                foreach(long pos in length==bytes.Length ? new long[]{0} : new long[]{0,length-bytes.Length}){
                    stream.Position=pos;
                    if(!Fill(stream,bytes))return null;
                    int offset=0;
                    if(pos!=0){
                        offset=Array.IndexOf(bytes,(byte)10)+1;
                        if(offset==0)continue;
                    }else if(bytes.Length>=3 && bytes[0]==239 && bytes[1]==187 && bytes[2]==191)offset=3;
                    while(offset<bytes.Length){
                        int end=Array.IndexOf(bytes,(byte)10,offset);
                        if(end<0){
                            if(pos+bytes.Length<length)break;
                            end=bytes.Length;
                        }
                        if(end>offset)
                            Metadata(bytes,offset,end-offset,value,now.AddMinutes(2));
                        offset=end+1;
                    }
                }
            }
            return value;
        }
        static string Root(string variable,string folder)
        {
            string path=Environment.GetEnvironmentVariable(variable);
            return String.IsNullOrWhiteSpace(path) ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),folder) : path;
        }
        internal static List<Row> Scan()
        {
            return ScanAt(Root("CODEX_HOME",".codex"),Root("CLAUDE_CONFIG_DIR",".claude"),
                new[]{Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)},
                Feeds.Root,DateTime.UtcNow);
        }
        internal static List<Row> ScanAt(string codex,string claude,IEnumerable<string> projects,string settings,DateTime now)
        {
            lock(Gate){
                var roots=new HashSet<string>(projects,IgnoreCase);
                var folders=new HashSet<string>(IgnoreCase);
                var extra=SakanaSessions.ExtraPathIn(settings);
                if(extra!=null)folders.Add(extra);
                CodexRoots(codex,roots);
                ClaudeRoots(claude,roots);
                foreach(var path in roots){
                    if(String.IsNullOrWhiteSpace(path))continue;
                    try{
                        var dir=SakanaSessions.LocalDirectory(Path.Combine(path,".sakana","sessions"));
                        if(dir!=null)folders.Add(dir);
                    }catch(ArgumentException){}catch(IOException){}
                }
                var next=new Dictionary<string,Sample>(IgnoreCase);
                var rows=new Dictionary<string,Row>(IgnoreCase);
                foreach(string folder in folders){
                    try{
                        foreach(var file in new DirectoryInfo(folder).EnumerateFiles("*.jsonl")){
                            if(!Regular(file))continue;
                            // Generated IDs from core/src/transcript.rs. Only
                            // an explicitly selected folder may use custom IDs.
                            if(!Regex.IsMatch(file.Name,IgnoreCase.Equals(folder,extra) ?
                                @"\A[a-zA-Z0-9_-]{1,100}\.jsonl\z" : @"\A[0-9]{13}-[a-fA-F0-9]{8}\.jsonl\z"))continue;
                            try{
                                var sample=Read(file,now);
                                if(sample==null)continue;
                                next[file.FullName]=sample;
                                if(!sample.Input)continue;
                                var id=Path.GetFileNameWithoutExtension(file.Name);
                                Row old;
                                if(rows.TryGetValue(id,out old) && old.Utc>=sample.Latest)continue;
                                rows[id]=new Row{Provider="Sakana",Id=id,Utc=sample.Latest,Title="Sakana Code",
                                    State="不明",Model="",Detail="Sakana Code の会話記録"};
                            }catch(IOException){}catch(UnauthorizedAccessException){}
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
                cache=next;
                return rows.Values.OrderByDescending(x=>x.Utc).ToList();
            }
        }
    }
}
