using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // A user-selected source represents one account. Never call the primary
    // collector or fall back to another profile when this account has no data.
    internal static class ProfileSource
    {
        const string Uuid=@"[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}";
        static readonly Regex Rollout=new Regex(@"\Arollout-(?:\d{4}-\d\d-\d\dT\d\d-\d\d-\d\d-)?"+Uuid+
            @"(?:[_-]"+Uuid+@")?\.jsonl\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex EventTime=new Regex(@"\A\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,9})?(?:Z|[+-]\d\d:\d\d)\z");
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        const StringComparison Ignore=StringComparison.OrdinalIgnoreCase;
        const int MaxTail=131072;
        const string Unavailable="取得先を確認してください";

        // Called on registration only. A valid source with no recent observations
        // can be added before the first use. Do not scan Codex sessions on the UI thread.
        internal static string LocationError(string provider,string kind,string path){
            string error;
            Inspect(provider,kind,path,true,out error);
            return error;
        }

        internal static List<Quota> Read(string provider,string kind,string path,out string status)
        {
            return Inspect(provider,kind,path,false,out status);
        }

        static List<Quota> Inspect(string provider,string kind,string path,bool registering,out string status)
        {
            status=Unavailable;
            try
            {
                if(String.IsNullOrWhiteSpace(provider) || provider.Length>30 ||
                    !(kind=="json" || (kind=="codex" && provider=="Codex") || (kind=="claude" && provider=="Claude Code")))
                    throw new FormatException();
                path=(path??"").Replace('/','\\');
                if(kind!="json")path=path.TrimEnd('\\');
                if(!Regex.IsMatch(path,@"\A[A-Za-z]:\\"))throw new IOException();
                if(Primary(kind,path)){
                    status="1 番とは別の取得先を選択してください";
                    return new List<Quota>();
                }
                var source=Location(path,kind!="json");
                var now=DateTime.UtcNow;
                List<Quota> result;
                if(registering && kind=="codex"){
                    Location(Path.Combine(source,"sessions"),true);
                    result=new List<Quota>();
                }
                else result=kind=="json"?Feed(source,provider,now):kind=="codex"?Codex(source,now):Claude(source,now);
                status=registering?"":result.Count==0?"新しい記録を待っています":
                    result[0].Utc.ToLocalTime().ToString("M/d HH:mm",Inv)+" の記録";
                return result;
            }
            catch(FormatException){status="AI 名・利用枠・日時をご確認ください";}
            catch(UnauthorizedAccessException){status="読み取り権限をご確認ください";}
            catch(IOException){
                if(registering)status=kind=="codex"?"sessions がある別の Codex ホームを選択してください":
                    kind=="claude"?"plan-usage-history.json がある別の Claude フォルダーを選択してください":
                    "この PC に保存した残量 JSON を選択してください";
            }
            catch(Exception){} // Never display a path, log line or deserialization error.
            return new List<Quota>();
        }

        static bool Primary(string kind,string path){
            if(kind=="json")return String.Equals(path.Substring(0,path.LastIndexOf('\\')),Feeds.Folder,Ignore);
            if(kind=="codex"){
                string home=Environment.GetEnvironmentVariable("CODEX_HOME");
                if(home==null || !Regex.IsMatch(home,@"\A[A-Za-z]:[\\/]"))
                    home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
                return String.Equals(path,Path.GetFullPath(home).TrimEnd('\\'),Ignore);
            }
            // Mirror the directories ClaudeHistory considers for the main row.
            string roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return String.Equals(path,Path.Combine(roaming,"Claude"),Ignore) ||
                (path.StartsWith(local+"\\",Ignore) && Regex.IsMatch(path.Substring(local.Length+1),
                @"\A(?:Claude-Data\\claude_[^\\]*|Packages\\Claude_[^\\]*\\LocalCache\\Roaming\\Claude)\z",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern uint QueryDosDevice(string name,StringBuilder target,int length);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder name,uint capacity,uint flags);

        static bool Plain(FileAttributes flags,bool folder){
            return (flags&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Device|FileAttributes.Offline))
                ==(folder?FileAttributes.Directory:0) && ((uint)flags&0x00440000u)==0;
        }
        static string Location(string input,bool folder){
            string path=(input??"").Replace('/','\\');
            if(folder)path=path.TrimEnd('\\');
            if(path.Length<4 || path.Length>245 || !Regex.IsMatch(path,@"\A[A-Za-z]:\\"))throw new IOException();
            // Reject drive aliases and network redirectors before any filesystem access.
            var device=new StringBuilder(1024);
            if(QueryDosDevice(path.Substring(0,2),device,device.Capacity)==0 ||
                !(device.ToString().StartsWith(@"\Device\Harddisk",Ignore) ||
                  device.ToString().StartsWith(@"\Device\Ramdisk",Ignore)))throw new IOException();
            string current=path.Substring(0,3);
            foreach(var part in path.Substring(3).Split('\\')){
                if(part.Length==0 || part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    Regex.IsMatch(part,@"\A(?:CON|PRN|AUX|NUL|CLOCK\$|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|\z)",
                        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))throw new IOException();
                current=Path.Combine(current,part);
                if(!Plain(File.GetAttributes(current),folder || current!=path))throw new IOException();
            }
            if(!String.Equals(Path.GetFullPath(current),path,Ignore))throw new IOException();
            return path;
        }
        static DateTime Stamp(object input){
            string s=input as string;
            DateTimeOffset value;
            if(s==null || !EventTime.IsMatch(s) || !DateTimeOffset.TryParse(s,Inv,DateTimeStyles.None,out value))
                throw new FormatException();
            return value.UtcDateTime;
        }
        static List<Quota> Feed(string path,string provider,DateTime now){
            if(!path.EndsWith(".json",Ignore) || new FileInfo(path).Length>65536 ||
                Regex.IsMatch(Path.GetFileName(path),@"\A\.?(?:auth|credentials?|tokens?|secrets?)\.json\z",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))throw new FormatException();
            var doc=Feeds.Parse(Utf8.GetString(Sharing.ReadBytes(path)).TrimStart('\uFEFF'));
            if(!String.Equals(Feeds.Get(doc,"provider") as string,provider,Ignore))throw new FormatException();
            var time=Stamp(Feeds.Get(doc,"updatedAt"));
            if(time>now.AddMinutes(2))throw new FormatException();
            var items=Feeds.Get(doc,"quotas") as object[];
            if(items==null || items.Length>32)throw new FormatException();
            var result=new List<Quota>();
            var labels=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var entry in items){
                var item=entry as Map;
                string label=Feeds.Get(item,"label") as string;
                if(String.IsNullOrWhiteSpace(label) || label.Length>24 || Feeds.Clean(label,24)!=label ||
                    !labels.Add(label))throw new FormatException();
                double left=Feeds.Number(Feeds.Get(item,"remaining"));
                if(left<0 || left>100)throw new FormatException();
                var reset=Feeds.Get(item,"resetAt");
                var q=new Quota{Provider=provider,Label=label,Remaining=left,Utc=time,
                    ResetUtc=reset==null?DateTime.MinValue:Stamp(reset),Detail="JSON"};
                if(q.Fresh(now))result.Add(q);
            }
            return result;
        }

        static List<Quota> Claude(string folder,DateTime now){
            var path=Location(Path.Combine(folder,"plan-usage-history.json"),false);
            var doc=Feeds.Parse(Utf8.GetString(Sharing.ReadBytes(path)).TrimStart('\uFEFF'));
            var items=Feeds.Get(doc,"samples") as object[];
            if(items==null)throw new FormatException();
            var result=new List<Quota>();
            var latest=DateTime.MinValue;
            foreach(var item in items){
                var m=item as Map;
                var ms=Feeds.Get(m,"t");
                if(!(ms is long || ms is int) || Convert.ToInt64(ms)<=0 || Convert.ToInt64(ms)>=253402300799999L)continue;
                var time=Epoch.AddMilliseconds(Convert.ToInt64(ms));
                if(time<=latest || time<now.AddMinutes(-16) || time>now.AddMinutes(2))continue;
                var usage=Feeds.Get(m,"u") as Map;
                if(usage==null)continue;
                latest=time;result.Clear();
                foreach(var code in new[]{"fh","sd"}){
                    double used;
                    try{used=Feeds.Number(Feeds.Get(usage,code));}catch(FormatException){continue;}
                    if(used>=0 && used<=100)result.Add(new Quota{Provider="Claude Code",Utc=time,
                        Label=code=="fh"?"5時間":"7日",Remaining=100-used,Detail="Claude Desktop の利用履歴"});
                }
            }
            return result;
        }

        // Only the root and recent date folders of the selected sessions tree.
        // Inspect up to 12 tails (1.5 MiB total), never open an account file.
        static IEnumerable<FileInfo> RecentFiles(string sessions,DateTime now){
            var folders=new List<string>{sessions};
            for(int day=1;day>=-2;day--){
                string dir=sessions;
                foreach(var part in now.AddDays(day).ToString("yyyy-MM-dd",Inv).Split('-')){
                    dir=Path.Combine(dir,part);
                    var child=new DirectoryInfo(dir);
                    if(!child.Exists || !Plain(child.Attributes,true)){dir=null;break;}
                }
                if(dir!=null)folders.Add(dir);
            }
            return folders.SelectMany(dir=>new DirectoryInfo(dir).EnumerateFiles("rollout-*.jsonl").Take(2048))
                .Where(f=>Rollout.IsMatch(f.Name) && Plain(f.Attributes,false) && f.LastWriteTimeUtc>=now.AddDays(-1))
                .OrderByDescending(f=>f.LastWriteTimeUtc).Take(12);
        }
        static IEnumerable<string> Events(FileInfo file){
            byte[] bytes;int start=0;
            using(var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                var final=new StringBuilder(1024);
                uint size=GetFinalPathNameByHandle(stream.SafeFileHandle,final,(uint)final.Capacity,0);
                if(size==0 || size>=final.Capacity || !String.Equals(final.ToString(),@"\\?\"+file.FullName,Ignore))
                    throw new IOException();
                long length=stream.Length;
                bytes=new byte[(int)Math.Min(MaxTail,length)];
                stream.Position=length-bytes.Length;
                int n=0;
                while(n<bytes.Length){
                    int count=stream.Read(bytes,n,bytes.Length-n);
                    if(count==0)yield break;
                    n+=count;
                }
                if(length>bytes.Length){
                    int end=Array.IndexOf(bytes,(byte)'\n');
                    if(end<0)yield break;
                    start=end+1;
                }
            }
            int stop=bytes.Length;
            for(int i=stop-1;i>=start-1;i--){
                if(i>=start && bytes[i]!='\n')continue;
                int count=stop-i-1;stop=i;
                if(count<=0 || count>16384)continue;
                if(Contains(bytes,i+1,count,"\"token_count\"") && Contains(bytes,i+1,count,"\"event_msg\"") &&
                   Contains(bytes,i+1,count,"\"rate_limits\""))
                    yield return Utf8.GetString(bytes,i+1,count).TrimStart('\uFEFF');
            }
        }
        static bool Contains(byte[] bytes,int start,int count,string marker){
            int end=start+count-marker.Length;
            for(int i=start;i<=end;i++){
                if(bytes[i]!=marker[0])continue;
                int n=1;
                while(n<marker.Length && bytes[i+n]==marker[n])n++;
                if(n==marker.Length)return true;
            }
            return false;
        }
        static void Window(List<Quota> values,Map limits,string part,DateTime time,DateTime now){
            var win=Feeds.Get(limits,part) as Map;
            if(win==null)return;
            double used=Feeds.Number(Feeds.Get(win,"used_percent"));
            if(used<0 || used>100)throw new FormatException();
            string label=part;
            if(Feeds.Get(win,"window_minutes")!=null){
                double mins=Feeds.Number(Feeds.Get(win,"window_minutes"));
                if(mins<=0 || mins>525600 || mins%1!=0)throw new FormatException();
                label=mins%1440==0?(mins/1440).ToString(Inv)+"日":mins%60==0?(mins/60).ToString(Inv)+"時間":mins.ToString(Inv)+"分";
            }
            var id=Feeds.Get(limits,"limit_id") as string;
            if(!String.IsNullOrEmpty(id) && id!="codex"){
                if(!Regex.IsMatch(id,@"\A[A-Za-z0-9_.-]{1,24}\z"))throw new FormatException();
                label=id+" "+label;
            }
            var reset=DateTime.MinValue;
            var raw=Feeds.Get(win,"resets_at");
            if(raw!=null){
                var seconds=Feeds.Number(raw);
                if(seconds<=0 || seconds>=253402300799 || seconds%1!=0)return;
                reset=Epoch.AddSeconds(seconds);
            }
            var q=new Quota{Provider="Codex",Label=label,Remaining=100-used,Utc=time,ResetUtc=reset,
                Detail="Codex のローカル利用枠"};
            if(q.Fresh(now))values.Add(q);
        }
        static List<Quota> Codex(string folder,DateTime now){
            var result=new List<Quota>();
            var latest=DateTime.MinValue;
            foreach(var file in RecentFiles(Location(Path.Combine(folder,"sessions"),true),now)){
                try{
                    foreach(var line in Events(file)){
                        try{
                            var root=Feeds.Parse(line);
                            var msg=Feeds.Get(root,"payload") as Map;
                            if(Feeds.Get(root,"type") as string!="event_msg" || Feeds.Get(msg,"type") as string!="token_count")continue;
                            var time=Stamp(Feeds.Get(root,"timestamp"));
                            if(time<=latest || time<=now.AddDays(-1) || time>now.AddMinutes(2))continue;
                            var limits=Feeds.Get(msg,"rate_limits") as Map;
                            if(limits==null)continue;
                            var values=new List<Quota>();
                            Window(values,limits,"primary",time,now);
                            Window(values,limits,"secondary",time,now);
                            latest=time;result=values;
                        }catch(FormatException){}catch(ArgumentException){}catch(InvalidOperationException){}
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}catch(DecoderFallbackException){}
            }
            return result;
        }
    }
}
