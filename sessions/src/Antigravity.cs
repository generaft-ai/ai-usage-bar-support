using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal static class Antigravity
    {
        const string Name="Antigravity";
        const string Library="winsqlite3.dll";
        const CallingConvention Cdecl=CallingConvention.Cdecl;
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int bytes,out IntPtr stmt,IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern int sqlite3_close(IntPtr db);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern int sqlite3_column_bytes(IntPtr stmt,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=Cdecl)] static extern int sqlite3_column_int(IntPtr stmt,int col);
        static byte[] Utf8(string text) { return Encoding.UTF8.GetBytes(text+"\0"); }
        static string Column(IntPtr stmt,int col)
        {
            var p=sqlite3_column_text(stmt,col);
            int count=sqlite3_column_bytes(stmt,col);
            if(p==IntPtr.Zero || count<=0 || count>2048) return "";
            byte[] bytes=new byte[count];
            Marshal.Copy(p,bytes,0,count);
            return Encoding.UTF8.GetString(bytes);
        }
        static bool LocalFile(string path)
        {
            var file=new FileInfo(path);
            if(!file.Exists || file.FullName.StartsWith(@"\\") ||
                (file.Attributes & FileAttributes.ReparsePoint)!=0) return false;
            for(var dir=file.Directory;dir!=null;dir=dir.Parent)
                if((dir.Attributes & FileAttributes.ReparsePoint)!=0) return false;
            return true;
        }
        static DateTime Stamp(string text)
        {
            DateTimeOffset dt;
            if(String.IsNullOrEmpty(text) || !Regex.IsMatch(text,@"(?:Z|[+-]\d\d:\d\d)$")) return DateTime.MinValue;
            // Some versions use nanoseconds; the framework DateTime stores seven fractional digits.
            text=Regex.Replace(text,@"(\.\d{7})\d+(?=Z|[+-])","$1");
            return DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.None,out dt)?
                dt.UtcDateTime:DateTime.MinValue;
        }
        internal static string State(string status,bool killed,bool active,DateTime stamp,DateTime now)
        {
            if(killed) return "中断";
            var state=status.Replace("CASCADE_RUN_STATUS_","").Replace("CASCADE_STATUS_","");
            if(state=="CANCELED" || state=="CANCELLED" || state=="ABORTED") return "中断";
            if(state=="COMPLETED" || state=="DONE") return "完了";
            if(stamp<now.AddMinutes(-5)) return state=="IDLE" && !active ? "待機" : "不明";
            if(state=="WAITING_FOR_USER" || state=="WAITING_FOR_INPUT" || state=="ERROR" || state=="FAILED") return "要確認";
            if(state=="RUNNING" || state=="STREAMING" || state=="WORKING") return "作業中";
            return state=="IDLE" && !active ? "待機" : "不明";
        }
        // Use only the summary index. Never open raw conversations, messages or account files.
        static void Load(string path,string label,Dictionary<string,Row> rows,DateTime now)
        {
            if(!LocalFile(path)) return;
            const string sql="SELECT conversation_id,substr(title,1,160),last_modified_time,status,killed,not_fully_idle "+
                "FROM conversation_summaries WHERE step_count>0 OR length(trim(title))>0";
            IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
            try
            {
                if(sqlite3_open_v2(Utf8(path),out db,1|0x40000,IntPtr.Zero)!=0) return; // READONLY | PRIVATECACHE
                if(sqlite3_prepare_v2(db,Utf8(sql),-1,out stmt,IntPtr.Zero)!=0) return;
                while(sqlite3_step(stmt)==100)
                {
                    Guid id;
                    if(!Guid.TryParseExact(Column(stmt,0),"D",out id) || id==Guid.Empty) continue;
                    DateTime stamp=Stamp(Column(stmt,2));
                    if(stamp.Year<2000 || stamp>now.AddMinutes(2)) continue;
                    string key=id.ToString("D"), title=Feeds.Clean(Column(stmt,1),160);
                    Row prev;
                    if(rows.TryGetValue(key,out prev) && prev.Utc>=stamp) continue;
                    string state=State(Column(stmt,3),sqlite3_column_int(stmt,4)!=0,sqlite3_column_int(stmt,5)!=0,stamp,now);
                    rows[key]=new Row{Provider=Name,Id=key,Title=title.Length>0?title:"会話 "+key.Substring(0,8),
                        State=state,Model="",Utc=stamp,Detail=label+" の会話一覧に記録された状態"+
                            (state=="要確認" && Column(stmt,3).Contains("WAITING_FOR_")?" ・ 入力待ち":"")};
                }
            }
            finally
            {
                if(stmt!=IntPtr.Zero) sqlite3_finalize(stmt);
                if(db!=IntPtr.Zero) sqlite3_close(db);
            }
        }
        internal static List<Row> Scan()
        {
            var rows=new Dictionary<string,Row>();
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".gemini");
            DateTime now=DateTime.UtcNow;
            foreach(string folder in new[]{"antigravity-cli","antigravity","antigravity-ide"})
            {
                try
                {
                    Load(Path.Combine(root,folder,"conversation_summaries.db"),
                        folder=="antigravity-cli"?"CLI":folder=="antigravity-ide"?"IDE":"アプリ",rows,now);
                }
                catch(IOException) {} catch(UnauthorizedAccessException) {}
                catch(DllNotFoundException) { break; } catch(EntryPointNotFoundException) { break; }
            }
            return new List<Row>(rows.Values);
        }
        internal static string Executable()
        {
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"agy","bin","agy.exe");
            return LocalFile(path)?path:null;
        }
        sealed class Capture
        {
            readonly StreamReader input;
            readonly int limit;
            internal string Result;
            internal Capture(StreamReader stream,int max){input=stream;limit=max;}
            internal void Drain()
            {
                try
                {
                    var output=new StringBuilder();
                    char[] buf=new char[4096];
                    int n;
                    while((n=input.Read(buf,0,buf.Length))>0)
                        if(output.Length<=limit) output.Append(buf,0,n);
                    if(output.Length<=limit) Result=output.ToString();
                }
                catch(IOException) {} catch(ObjectDisposedException) {}
            }
        }
        static string Run(string exe,string args,string cwd,int maxMs,out string error)
        {
            error="";
            var info=new ProcessStartInfo(exe,args){WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            using(var p=Process.Start(info))
            {
                p.StandardInput.Close();
                var output=new Capture(p.StandardOutput,262144);
                var stderr=new Capture(p.StandardError,16384);
                var a=new Thread(output.Drain){IsBackground=true};
                var b=new Thread(stderr.Drain){IsBackground=true};
                a.Start(); b.Start();
                if(!p.WaitForExit(maxMs))
                {
                    try { p.Kill(); } catch(InvalidOperationException) {}
                    throw new TimeoutException();
                }
                if(!a.Join(1000) || !b.Join(1000)) throw new TimeoutException();
                error=stderr.Result??"";
                if(p.ExitCode!=0) { error+=" "+output.Result; return ""; }
                return output.Result??"";
            }
        }
        static bool Fraction(object value,out double fraction)
        {
            fraction=0;
            if(!(value is double || value is decimal || value is int || value is long)) return false;
            fraction=Convert.ToDouble(value,CultureInfo.InvariantCulture);
            return fraction>=0 && fraction<=1;
        }
        // Quota groups overlap across plans. Accept only a named, current plan from usage.
        internal static string Tier(string value)
        {
            if(String.IsNullOrWhiteSpace(value) || value.Length>64) return "";
            switch(value.Trim().ToLowerInvariant())
            {
                case "free": case "google ai free": return "Google AI Free";
                case "plus": case "google ai plus": return "Google AI Plus";
                case "pro": case "google ai pro": return "Google AI Pro";
                case "pro trial": case "google ai pro trial": return "Google AI Pro Trial";
                case "ultra": case "google ai ultra": return "Google AI Ultra";
                case "gemini team": return "Gemini Team";
                default: return "";
            }
        }
        static string CurrentPlan(Map data)
        {
            string found="";
            foreach(var key in new[]{"current_plan","plan","plan_name","plan_display_name"})
            {
                object raw=Feeds.Get(data,key);
                if(raw==null) continue;
                var tier=Tier(raw as string);
                if(tier=="" || (found!="" && found!=tier)) return "";
                found=tier;
            }
            var description=Feeds.Get(data,"description") as string;
            if(String.IsNullOrEmpty(description) || description.Length>4096) return found;
            foreach(var line in description.Split('\n'))
            {
                var match=Regex.Match(line.Trim(),@"^(?:(?:(?:your )?(?:current )?plan|現在のプラン|プラン)[ \t]*[:：][ \t]*|your current plan is )(.+?)\.?$",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                if(!match.Success) continue;
                var tier=Tier(match.Groups[1].Value);
                if(tier=="" || (found!="" && found!=tier)) return "";
                found=tier;
            }
            return found;
        }
        internal static List<Quota> Parse(string json,DateTime now)
        {
            string ignored;
            return Parse(json,now,out ignored);
        }
        internal static List<Quota> Parse(string json,DateTime now,out string plan)
        {
            plan="";
            var list=new List<Quota>();
            var root=Feeds.Parse(json);
            var command=Feeds.Get(root,"command") as Map;
            if(!String.Equals(Feeds.Get(root,"status") as string,"success",StringComparison.OrdinalIgnoreCase) ||
               !Object.Equals(Feeds.Get(command,"name"),"usage") ||
               !Object.Equals(Feeds.Get(root,"num_turns"),0)) return list;
            var data=Feeds.Get(command,"data") as Map;
            var groups=Feeds.Get(data,"groups") as object[];
            if(groups==null || groups.Length>64) return list;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(object g in groups)
            {
                var group=g as Map;
                string model=Feeds.Clean(Feeds.Get(group,"name") as string,48);
                var buckets=Feeds.Get(group,"buckets") as object[];
                if(model=="" || buckets==null || buckets.Length>64) continue;
                if(Regex.IsMatch(model,@"^Gemini(?: models)?$",RegexOptions.IgnoreCase)) model="Gemini";
                else if(Regex.IsMatch(model,@"^Claude (and|&) GPT(?: models)?$",RegexOptions.IgnoreCase)) model="Claude/GPT";
                foreach(object obj in buckets)
                {
                    var bucket=obj as Map;
                    double fraction;
                    if(!Fraction(Feeds.Get(bucket,"remaining_fraction"),out fraction)) continue;
                    string w=Feeds.Get(bucket,"window") as string;
                    string kind=w=="weekly"?"週間":w=="5h"?"5時間":w=="daily"?"日間":w=="monthly"?"月間":
                        Feeds.Clean(Feeds.Get(bucket,"name") as string,28);
                    if(kind=="") continue;
                    string reset=Feeds.Get(bucket,"reset_time") as string;
                    DateTime when=Stamp(reset);
                    if(!String.IsNullOrEmpty(reset) && when<=now) continue;
                    string label=model+" "+kind;
                    if(!seen.Add(label)) continue;
                    list.Add(new Quota{Provider=Name,Label=label,Detail="agy usage 公式の残量",
                        Remaining=100*fraction,Utc=now,ResetUtc=when});
                }
            }
            if(list.Count>0) plan=CurrentPlan(data);
            return list;
        }
        internal static List<Quota> Probe(out string status)
        {
            status="利用枠を取得できませんでした";
            var empty=new List<Quota>();
            try
            {
                string exe=Executable();
                if(exe==null){status="Antigravity CLI が見つかりません";return empty;}
                string folder=Path.Combine(Feeds.Root,"AntigravityMonitor");
                for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)
                    if(d.Exists && (d.Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException();
                Directory.CreateDirectory(folder);
                if(Directory.GetFileSystemEntries(folder).Length!=0){status="連携専用フォルダーが空ではありません";return empty;}
                string error;
                // The top-level help in some builds omits usage. Check the specific subcommand
                // before calling it. Never fall back to --print, prompts or a model request.
                string help=Run(exe,"help usage",folder,6000,out error)+"\n"+error;
                if(!Regex.IsMatch(help,@"(?im)^Usage:\s+agy(?:\.exe)?\s+usage\s+\[flags\]") ||
                    !Regex.IsMatch(help,@"(?m)^[ \t]+--json\b"))
                {status="agy usage --json 対応版が必要です";return empty;}
                string output=Run(exe,"usage --json",folder,20000,out error);
                if(output.TrimStart().StartsWith("{",StringComparison.Ordinal))
                {
                    string plan;
                    var values=Parse(output,DateTime.UtcNow,out plan);
                    if(values.Count>0 && plan=="")plan=AgInteractive.Probe(exe,folder);
                    if(plan!="") PlanCache.Observe(Name,plan);
                    if(values.Count>0){status="取得済み";return values;}
                    status="このアカウントの割合表示はありません";
                }
                if(Regex.IsMatch(error,@"(?i)\b(?:login|log in|sign in|unauthenticated|authentication required|not authenticated|not logged in)\b"))
                    status="Antigravity CLI のログインが必要です";
            }
            catch(TimeoutException) {status="Antigravity CLI がタイムアウトしました";}
            catch(Exception) { /* No account or terminal output in the UI or logs. */ }
            return empty;
        }
    }
}
