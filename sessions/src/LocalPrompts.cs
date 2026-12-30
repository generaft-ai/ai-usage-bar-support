using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Read just the selected conversation. Never follow paths found inside a transcript,
    // extract attachments, or fall back to generic model-input messages.
    internal static class LocalPrompts
    {
        const int MaxLine=1048576, MaxPrompt=65536;
        const string GuidPattern=@"[A-Fa-f0-9]{8}-(?:[A-Fa-f0-9]{4}-){3}[A-Fa-f0-9]{12}";
        static readonly StringComparer IgnoreCase=StringComparer.OrdinalIgnoreCase;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly Regex Internal= new Regex(
            @"(?im)^[ \t]*(?:<(?:/?(?:system[-_]reminder|system|developer|environment_context|instructions|collaboration_mode|permissions.instructions|subagent_notification|teammate-message|task-notification|local-command[^ >]*|command-[a-z-]+|user-prompt-submit-hook|ide_[^ >]+|tool_result|channel|attachment|file|image|turn_aborted|app-context|skills_instructions|user_instructions|session_context|agent_instruction|goal_context))\b|#[ \t]*(?:AGENTS\.md instructions|Files mentioned by the user|Context from my IDE)|This session is being continued|\[Request interrupted|\[(?:Pasted text|Image|Attachment)\s*#|You are a newly spawned child agent|<\|(?:system|tool|developer))");

        internal static IEnumerable<PromptItem> Read(Row row)
        {
            return Read(row,null);
        }
        // Search callers supply a per-scan I/O budget and cancellation checkpoint.
        internal static IEnumerable<PromptItem> Read(Row row,Action<int> progress)
        {
            if (row==null) return new PromptItem[0];
            string variable, folder;
            switch (row.Provider)
            {
                case "Codex": variable="CODEX_HOME"; folder=".codex"; break;
                case "Claude Code": variable="CLAUDE_CONFIG_DIR"; folder=".claude"; break;
                case "Grok": variable="GROK_HOME"; folder=".grok"; break;
                default: return new PromptItem[0];
            }
            var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string root=Environment.GetEnvironmentVariable(variable);
            if (String.IsNullOrWhiteSpace(root)) root=Path.Combine(home,folder);
            return ReadAt(row,root,progress);
        }

        internal static IEnumerable<PromptItem> ReadAt(Row row,string root,Action<int> progress=null)
        {
            var none=new PromptItem[0];
            Guid id;
            if (row==null || !Guid.TryParseExact(row.Id,"D",out id) ||
                !IgnoreCase.Equals(row.Id,id.ToString("D")) || String.IsNullOrWhiteSpace(root) ||
                !Regex.IsMatch(root,@"^[a-zA-Z]:[\\/]")) return none;
            try
            {
                var dir=new DirectoryInfo(Path.GetFullPath(root));
                var drive=new DriveInfo(dir.Root.FullName);
                if (drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable && drive.DriveType!=DriveType.Ram) return none;
                if (dir.Parent==null) return none;
                for (var d=dir;d!=null;d=d.Parent) if (!Regular(d)) return none;
                IEnumerable<PromptItem> messages;
                switch (row.Provider)
                {
                    case "Codex": messages=Codex(row,Sub(dir,"sessions"),progress); break;
                    case "Claude Code": messages=Claude(row,Sub(dir,"projects"),progress); break;
                    case "Grok": messages=Grok(row,Sub(dir,"sessions"),progress); break;
                    default: return none;
                }
                return progress==null ? messages.OrderBy(m=>m.Utc).ToArray() : messages;
            }
            catch (IOException) { return none; }
            catch (UnauthorizedAccessException) { return none; }
            catch (ArgumentException) { return none; }
            catch (NotSupportedException) { return none; }
            catch (System.Security.SecurityException) { return none; }
        }
        static bool Regular(FileSystemInfo f)
        {
            return f!=null && f.Exists && (f.Attributes & FileAttributes.ReparsePoint)==0;
        }
        static DirectoryInfo Sub(DirectoryInfo d,string name)
        {
            if (d==null) return null;
            var result=new DirectoryInfo(Path.Combine(d.FullName,name));
            return Regular(result)?result:null;
        }
        static IEnumerable<DirectoryInfo> Children(DirectoryInfo dir)
        {
            return dir==null ? Enumerable.Empty<DirectoryInfo>() : dir.EnumerateDirectories().Where(Regular);
        }
        static FileInfo FileIn(DirectoryInfo d,string name)
        {
            if (d==null) return null;
            var file=new FileInfo(Path.Combine(d.FullName,name));
            return Regular(file)?file:null;
        }

        // Cap each record before converting to a string, including for one-line embedded images.
        // Snapshot the length so reading a live session cannot follow it indefinitely.
        static IEnumerable<string> Lines(FileInfo file,Action<int> progress)
        {
            if(progress!=null)progress(0);
            if (file==null) yield break;
            using (var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,
                65536,FileOptions.SequentialScan))
            {
                long left=input.Length;
                byte[] chunk=new byte[65536], record=new byte[MaxLine];
                int used=0;
                while (left>0)
                {
                    int requested=(int)Math.Min(left,chunk.Length);
                    if(progress!=null)progress(requested);
                    int n=input.Read(chunk,0,requested);
                    if (n==0) break;
                    left-=n;
                    int offset=0;
                    while (offset<n)
                    {
                        int nl=Array.IndexOf(chunk,(byte)10,offset,n-offset);
                        int size=(nl<0?n:nl)-offset;
                        if (used+size<=MaxLine)
                        {
                            Buffer.BlockCopy(chunk,offset,record,used,size);
                            used+=size;
                        }
                        else used=MaxLine+1;
                        if (nl<0) break;
                        string text=Decode(record,used);
                        if (text!=null) yield return text;
                        offset=nl+1;
                        used=0;
                    }
                }
                string last=Decode(record,used);
                if (last!=null) yield return last;
            }
        }
        static string Decode(byte[] record,int count)
        {
            if (count==0 || count>MaxLine) return null;
            try { return Utf8.GetString(record,0,count).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { return null; }
        }
        static Map Parse(string line)
        {
            try { return new JavaScriptSerializer { MaxJsonLength=MaxLine,RecursionLimit=32 }.DeserializeObject(line) as Map; }
            catch (Exception) { return null; }
        }
        static object Get(Map d,string key)
        {
            object val;
            return d!=null && d.TryGetValue(key,out val)?val:null;
        }
        static string Str(Map d,string key) { return Get(d,key) as string ?? ""; }
        static bool Flag(Map d,string key) { return Object.Equals(Get(d,key),true); }
        static bool Generated(Map d)
        {
            return Flag(d,"is_meta") || Flag(d,"isMeta") || Flag(d,"is_synthetic") || Flag(d,"isSynthetic") ||
                Get(d,"synthetic_reason")!=null || Get(d,"syntheticReason")!=null || Flag(d,"isSidechain");
        }
        static DateTime Stamp(Map d,string key)
        {
            string raw=Str(d,key);
            DateTimeOffset time;
            if (!Regex.IsMatch(raw,@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)$") ||
                !DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,DateTimeStyles.None,out time)) return DateTime.MinValue;
            return time.UtcDateTime;
        }
        static PromptItem Item(Row row,string text,DateTime stamp)
        {
            if (stamp==DateTime.MinValue || stamp>DateTime.UtcNow.AddMinutes(2) || String.IsNullOrWhiteSpace(text) ||
                text.Length>MaxPrompt || text.IndexOf('\0')>=0) return null;
            text=text.Trim();
            if (text.StartsWith("<",StringComparison.Ordinal) || text.StartsWith("/",StringComparison.Ordinal) ||
                Internal.IsMatch(text) || Regex.IsMatch(text,@"(?i)<(?:system[-_]reminder|task-notification|attachment|image\b|tool_result|local-command)|data:[^,\s]+;base64,")) return null;
            return new PromptItem { Provider=row.Provider, Session=row.Id, Text=text, Utc=stamp };
        }
        static string TextOnly(object body)
        {
            if (body is string) return (string)body;
            var blocks=body as object[];
            if (blocks==null) return "";
            var parts=new List<string>();
            foreach (object block in blocks)
            {
                var m=block as Map;
                switch (Str(m,"type"))
                {
                    case "text": parts.Add(Str(m,"text")); break;
                    case "image": case "local_image": case "document": break;
                    default: return "";
                }
            }
            return String.Join("\n",parts);
        }

        static IEnumerable<FileInfo> Rollouts(DirectoryInfo sessions,string id,Action<int> progress)
        {
            if (sessions==null) yield break;
            var fileName=new Regex(@"^rollout-\d{4}-\d{2}-\d{2}T\d{2}-\d{2}-\d{2}-"+Regex.Escape(id)+
                @"(?:[_-]"+GuidPattern+@")?\.jsonl$",RegexOptions.IgnoreCase);
            foreach (var y in Children(sessions).Where(d=>Regex.IsMatch(d.Name,"^[0-9]{4}$")))
            foreach (var m in Children(y).Where(d=>Regex.IsMatch(d.Name,"^[0-9]{2}$")))
            foreach (var day in Children(m).Where(d=>Regex.IsMatch(d.Name,"^[0-9]{2}$")))
            {
                if(progress!=null)progress(0);
            foreach (var f in day.EnumerateFiles("*"+id+"*.jsonl"))
                if (Regular(f) && fileName.IsMatch(f.Name)) yield return f;
            }
        }
        static string CodexText(string text)
        {
            // The desktop composer may prepend file/IDE metadata. Keep only the authored section.
            string trimmed=text.TrimStart();
            if (trimmed.StartsWith("# Files mentioned by the user:",StringComparison.Ordinal) ||
                trimmed.StartsWith("# Context from my IDE",StringComparison.Ordinal))
            {
                var marker=Regex.Match(trimmed,@"(?m)^#{1,2} My request(?: for Codex)?:[ \t]*\r?\n");
                if (!marker.Success) return "";
                text=trimmed.Substring(marker.Index+marker.Length);
            }
            return text;
        }
        static IEnumerable<PromptItem> Codex(Row row,DirectoryInfo dir,Action<int> progress)
        {
            var seen=new HashSet<string>();
            foreach (var file in Rollouts(dir,row.Id,progress))
            {
                bool first=true, selected=false;
                foreach (var line in Lines(file,progress))
                {
                    if (!first && !line.Contains("\"session_meta\"") && !line.Contains("\"UserMessage\"") &&
                        !line.Contains("\"user_message\"")) continue;
                    var d=Parse(line);
                    var p=Get(d,"payload") as Map;
                    if (Str(d,"type")=="session_meta")
                    {
                        string source=Str(p,"source");
                        selected=IgnoreCase.Equals(row.Id,Str(p,"id")) && Get(p,"parent_thread_id")==null &&
                            Get(p,"agent_nickname")==null && Get(p,"forked_from_id")==null &&
                            (Str(p,"thread_source")=="" || Str(p,"thread_source")=="user") &&
                            (source=="vscode" || source=="cli" || source=="desktop" || source=="appServer");
                        if (first && !selected) break;
                        first=false;
                        continue;
                    }
                    if (first) break;
                    if (!selected || Str(d,"type")!="event_msg" || Generated(d) || Generated(p)) continue;
                    string body, key;
                    if (Str(p,"type")=="item_completed")
                    {
                        var item=Get(p,"item") as Map;
                        if (Str(item,"type")!="UserMessage" || Generated(item) || !IgnoreCase.Equals(row.Id,Str(p,"thread_id")) ||
                            String.IsNullOrEmpty(Str(item,"client_id"))) continue;
                        key=Str(item,"client_id");
                        body=TextOnly(Get(item,"content"));
                    }
                    else if (Str(p,"type")=="user_message")
                    {
                        if (Get(p,"thread_id")!=null && !IgnoreCase.Equals(row.Id,Str(p,"thread_id"))) continue;
                        body=Str(p,"message");
                        key=Str(d,"timestamp")+"|"+body;
                    }
                    else continue;
                    var result=Item(row,CodexText(body),Stamp(d,"timestamp"));
                    if (result!=null && seen.Add(key)) yield return result;
                }
            }
        }

        static IEnumerable<PromptItem> Claude(Row row,DirectoryInfo projects,Action<int> progress)
        {
            var seen=new HashSet<string>();
            foreach (var project in Children(projects))
            if(!project.Name.EndsWith("-AIUsageBar-Sessions-ClaudeMonitor",StringComparison.OrdinalIgnoreCase))
            foreach (var line in Lines(FileIn(project,row.Id+".jsonl"),progress))
            {
                if (!line.Contains("\"user\"")) continue;
                var d=Parse(line);
                if (Str(d,"type")!="user" || !IgnoreCase.Equals(row.Id,Str(d,"sessionId")) || Generated(d) ||
                    Flag(d,"turnCompanion") || Flag(d,"isCompactSummary") ||
                    Flag(d,"isVisibleInTranscriptOnly") || Get(d,"toolUseResult")!=null || Get(d,"sourceToolAssistantUUID")!=null ||
                    Get(d,"agentId")!=null || Str(d,"promptId")=="") continue;
                var origin=Str(Get(d,"origin") as Map,"kind");
                var turn=Str(d,"turnOrigin");
                if ((turn!="" && turn!="human") || (origin!="" && origin!="human")) continue;
                if (turn!="human" && origin!="human" && !(Str(d,"entrypoint")=="cli" &&
                    Str(d,"permissionMode")!="" && Str(d,"promptSource")!="sdk")) continue;
                var message=Get(d,"message") as Map;
                if (Str(message,"role")!="user") continue;
                var result=Item(row,TextOnly(Get(message,"content")),Stamp(d,"timestamp"));
                if (result!=null && seen.Add(Str(d,"promptId"))) yield return result;
            }
        }

        static IEnumerable<PromptItem> Grok(Row row,DirectoryInfo sessions,Action<int> progress)
        {
            foreach (var project in Children(sessions))
            {
                if(progress!=null)progress(0);
                var dir=Sub(project,row.Id);
                var file=FileIn(dir,"summary.json");
                if (file==null || file.Length>MaxLine) continue;
                var data=Parse(String.Join("\n",Lines(file,progress)));
                string kind=Str(data,"session_kind");
                if (!IgnoreCase.Equals(Str(Get(data,"info") as Map,"id"),row.Id) ||
                    (kind!="" && kind!="worktree" && kind!="interactive" && kind!="main")) continue;
                // Require a matching outgoing user update. Command history alone can contain
                // shell commands, cancelled input and generated subagent instructions.
                var sent=new Dictionary<string,int>(StringComparer.Ordinal);
                foreach (var line in Lines(FileIn(dir,"updates.jsonl"),progress))
                {
                    if (!line.Contains("\"user_message_chunk\"")) continue;
                    var entry=Parse(line);
                    var p=Get(entry,"params") as Map;
                    var update=Get(p,"update") as Map;
                    var content=Get(update,"content") as Map;
                    if (Generated(update) || Generated(Get(update,"_meta") as Map) ||
                        Str(entry,"method")!="session/update" || !IgnoreCase.Equals(Str(p,"sessionId"),row.Id) ||
                        Str(update,"sessionUpdate")!="user_message_chunk" || Str(content,"type")!="text") continue;
                    string value=Str(content,"text").Trim();
                    if (value=="" || value.Length>MaxPrompt) continue;
                    int n;
                    sent.TryGetValue(value,out n);
                    sent[value]=n+1;
                }
                foreach (var line in Lines(FileIn(project,"prompt_history.jsonl"),progress))
                {
                    if (line.IndexOf(row.Id,StringComparison.OrdinalIgnoreCase)<0) continue;
                    var d=Parse(line);
                    if (Generated(d) || !IgnoreCase.Equals(Str(d,"session_id"),row.Id) || !Object.Equals(Get(d,"is_bash"),false)) continue;
                    string value=Str(d,"prompt").Trim();
                    int n;
                    if (!sent.TryGetValue(value,out n) || n<1) continue;
                    var result=Item(row,value,Stamp(d,"timestamp"));
                    if (result!=null) { sent[value]=n-1; yield return result; }
                }
            }
        }
    }
}
