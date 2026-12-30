using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal sealed class PromptItem
    {
        internal string Provider="", Session="", Text="", Kind="prompt";
        internal DateTime Utc;
        // Validated live snapshot timestamp, for display only. Not serialized.
        internal DateTime SharedUtc;
    }
    internal sealed class Peer
    {
        internal string Name="", Folder="", Invite="", Secret="";
        internal bool Enabled;
    }

    // Only full, explicitly reviewed snapshots. No networking, background copying,
    // serialized session IDs, or retention of imported messages in local settings.
    internal static class Sharing
    {
        internal const int MaxItems=100, MaxText=8000, MaxBytes=1048576, MaxPeers=64;
        internal const int MaxFiles=100, MaxPeerItems=500;
        internal const string Extension=".ai-share.json";
        const string Schema="ai-usage-bar.prompts", Settings="share-peers.json";
        const string BillingSchema="ai-usage-bar.billing", BillingSettings="billing.json";
        const int MaxBills=2048;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
        static readonly Regex Secret=new Regex(
            @"AUBK1\.|-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----|(?:sk[-_]|xai-|gh[pousr]_|github_pat_|glpat-|xox[baprs]-|AIza|AKIA|ASIA)[a-z0-9_-]{12,}"+
            @"|\bBearer\s+[^\s]{6,}|\beyJ[a-z0-9_-]{6,}\.[a-z0-9_-]{6,}\.[a-z0-9_-]{6,}"+
            @"|(?:api[-_ ]?key|secret|password|passphrase|passwd|token|authorization|cookie|パスワード|秘密鍵|認証情報|トークン|APIキー)[""'\s]*(?:[:=：]|は)\s*[""']?\S+"+
            @"|[a-z0-9._%+-]{1,64}@[a-z0-9.-]{1,120}\.[a-z]{2,}|(?:[a-z]:[\\/]+users[\\/]|/(?:home|Users)/)[^/\\\s]+",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
        static bool UnsafeText(string s)
        {
            if (s.Any(c=>Char.IsControl(c) && c!='\n' && c!='\r' && c!='\t') ||
                Regex.IsMatch(s,@"[\u202A-\u202E\u2066-\u2069\u200B\uFEFF]")) return true;
            try { Utf8.GetByteCount(s); return Secret.IsMatch(s); }
            catch (EncoderFallbackException) { return true; }
            catch (RegexMatchTimeoutException) { return true; }
        }
        internal static string CheckBase(PromptItem item)
        {
            if (item==null || (item.Kind!="prompt" && item.Kind!="template" && item.Kind!="manual" && item.Kind!="quota" &&
                item.Kind!="task" && item.Kind!="billing" && item.Kind!="activity" && item.Kind!="account")) return "共有の種類が不正です。";
            string name=item.Provider;
            if(item.Kind=="template" && name!="共通")return "定型文の形式が不正です。";
            if (String.IsNullOrWhiteSpace(name) || name.Length>48 || name!=name.Trim() ||
                !Regex.IsMatch(name,@"\A[\p{L}\p{N} _+().-]+\z") || UnsafeText(name)) return "AI 名を確認してください。";
            if (item.Utc.Kind!=DateTimeKind.Utc || item.Utc.Year<1970 || item.Utc>DateTime.UtcNow.AddMinutes(2))
                return "共有する日時が不正です。";
            if (String.IsNullOrWhiteSpace(item.Text)) return "本文が空です。";
            if (item.Text.Length>MaxText) return "本文は 8,000 文字以内にしてください。";
            if (UnsafeText(item.Text)) return "認証情報・個人情報の可能性がある文字列や不正な文字を除いてください。";
            return "";
        }
        internal static string Check(PromptItem item)
        {
            Bill unused;
            return Check(item,out unused);
        }
        static string Check(PromptItem item,out Bill bill)
        {
            bill=null;
            string reason=CheckBase(item);
            if (reason!="") return reason;
            try
            {
                if (item.Kind=="billing") bill=Bill.Parse(item);
                if (item.Kind=="activity") Activity.Parse(item);
                if (item.Kind=="account") AccountData.Parse(item);
            }
            catch (FormatException) { return item.Kind=="billing" ? "料金の形式が不正です。" : "活動記録の形式が不正です。"; }
            return "";
        }
        static void ValidateInvite(string invite)
        {
            if (!String.IsNullOrEmpty(invite) && !Regex.IsMatch(invite,@"\A[a-f0-9]{32}\z"))
                throw new FormatException("招待 ID が不正です。");
        }
        static string Key(PromptItem x)
        {
            return x.Kind+"\n"+x.Provider+"\n"+x.Utc.Ticks.ToString(CultureInfo.InvariantCulture)+"\n"+x.Text;
        }
        static List<PromptItem> ValidateItems(List<PromptItem> items)
        {
            if (items==null || items.Count<1 || items.Count>MaxItems) throw new FormatException("共有は 1 ～ 100 件です。");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            var bills=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unique=new List<PromptItem>();
            foreach (var item in items)
            {
                Bill bill;
                string reason=Check(item,out bill);
                if (reason!="") throw new FormatException(reason);
                if (bill!=null && !bills.Add(bill.Provider+"\n"+bill.Month))
                    throw new FormatException("同じ AI と対象月の料金を複数含めることはできません。");
                if (seen.Add(Key(item))) unique.Add(item);
            }
            return unique;
        }

        // A path must be explicitly supplied by the local user. A shared file has
        // no fields that resolve to paths, commands, accounts or external URLs.
        static string Local(string input)
        {
            if (String.IsNullOrEmpty(input) || input.Length>245 || !Regex.IsMatch(input,@"\A[A-Za-z]:[\\/]"))
                throw new IOException("ローカルの絶対パスを選択してください。");
            string path=input.Replace('/','\\').TrimEnd('\\');
            if (path.Length<4) throw new IOException("ドライブ直下ではなく専用の場所を選択してください。");
            foreach (string part in path.Substring(3).Split('\\'))
            {
                if (part.Length==0 || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    Regex.IsMatch(part,@"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|\z)",RegexOptions.IgnoreCase))
                    throw new IOException("パスに使用できない文字があります。");
            }
            if (!Paths.Equals(Path.GetFullPath(path),path)) throw new IOException("パスが不正です。");
            return path;
        }
        static void RequireLocalDrive(string path)
        {
            var type=new DriveInfo(path.Substring(0,3)).DriveType;
            if (type!=DriveType.Fixed && type!=DriveType.Removable && type!=DriveType.Ram)
                throw new IOException("ネットワークドライブは使えません。");
        }
        [StructLayout(LayoutKind.Sequential)]
        struct AttributeTag { public uint Attributes, Tag; }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr sec,uint mode,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int infoClass,out AttributeTag info,uint size);
        // FILE_ATTRIBUTE_RECALL_ON_OPEN and RECALL_ON_DATA_ACCESS are not named
        // in the .NET Framework enum. Never trigger cloud hydration for a peer.
        const uint Unavailable=0x00040000|0x00400000|(uint)(FileAttributes.Offline|FileAttributes.Device);
        const uint NoRecall=0x00100000, OpenReparse=0x00200000, BackupSemantics=0x02000000;
        internal static bool LocalAttributes(uint attributes,uint tag)
        {
            if ((attributes&Unavailable)!=0) return false;
            if ((attributes&(uint)FileAttributes.ReparsePoint)==0) return true;
            // Only IO_REPARSE_TAG_CLOUD and CLOUD_1 through CLOUD_F.
            return (tag & 0xffff0fffU)==0x9000001aU;
        }
        static bool LocalHandle(SafeFileHandle handle)
        {
            AttributeTag record;
            return !handle.IsInvalid && GetFileInformationByHandleEx(handle,9,out record,8)
                && LocalAttributes(record.Attributes,record.Tag);
        }
        static FileAttributes Attributes(string path)
        {
            FileAttributes attributes=File.GetAttributes(path);
            if (((uint)attributes&Unavailable)!=0)
                throw new IOException("オンライン専用の場所は使えません。端末に保存済みの場所を選択してください。");
            if ((attributes&FileAttributes.ReparsePoint)!=0)
                using (var metadata=CreateFile(path,0,7,IntPtr.Zero,3,OpenReparse|BackupSemantics|NoRecall,IntPtr.Zero))
                    if (!LocalHandle(metadata)) throw new IOException("リンクや未取得のファイルは使えません。");
            return attributes;
        }
        static void Folder(string path,bool create)
        {
            RequireLocalDrive(path);
            string parent=path.Substring(0,3);
            foreach (string part in path.Substring(3).Split('\\'))
            {
                if (part=="") continue;
                parent=Path.Combine(parent,part);
                if (create && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                if ((Attributes(parent)&FileAttributes.Directory)==0) throw new IOException("フォルダーを確認してください。");
            }
        }
        static bool IsDirectory(string path)
        {
            Folder(Path.GetDirectoryName(path),false);
            return (Attributes(path)&FileAttributes.Directory)!=0;
        }
        static string SharePath(string path)
        {
            string result=Local(path);
            if (!result.EndsWith(Extension,StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(result).Length<=Extension.Length)
                throw new IOException("拡張子 .ai-share.json の共有ファイルを選択してください。");
            return result;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder name,uint capacity,uint flags);
        static void CheckHandle(FileStream stream,string path)
        {
            var actual=new StringBuilder(1024);
            uint length=GetFinalPathNameByHandle(stream.SafeFileHandle,actual,(uint)actual.Capacity,0);
            if (length==0 || length>=actual.Capacity || !Paths.Equals(actual.ToString(),@"\\?\"+path))
                throw new IOException("ファイルの実際の場所を確認できません。");
        }
        internal static byte[] ReadBytes(string path)
        {
            path=Local(path);
            if (IsDirectory(path)) throw new IOException("共有ファイルを選択してください。");
            using (var handle=CreateFile(path,0x80000000,1,IntPtr.Zero,3,NoRecall,IntPtr.Zero))
            {
                if (!LocalHandle(handle)) throw new IOException("端末に保存されているファイルを選択してください。");
                using (var stream=new FileStream(handle,FileAccess.Read))
                {
                    CheckHandle(stream,path);
                    if (stream.Length<2 || stream.Length>MaxBytes) throw new FormatException("ファイルは 1 MiB 以内です。");
                    byte[] bytes=new byte[(int)stream.Length];
                    int offset=0;
                    while (offset<bytes.Length)
                    {
                        int n=stream.Read(bytes,offset,bytes.Length-offset);
                        if (n<=0) throw new IOException("ファイルを読み取れません。");
                        offset+=n;
                    }
                    return bytes;
                }
            }
        }
        static string Read(string path)
        {
            string text=Utf8.GetString(ReadBytes(path));
            return text.Length>0 && text[0]=='\uFEFF'?text.Substring(1):text;
        }
        static void Write(string path,object value,bool settings,bool live=false,string secret="")
        {
            string folder=Path.GetDirectoryName(path);
            Folder(folder,settings && !live);
            if (File.Exists(path) && (!settings || IsDirectory(path)))
                throw new IOException("同じ名前のファイルがあります。別の名前で保存してください。");
            var serializer=new JavaScriptSerializer {MaxJsonLength=MaxBytes*6,RecursionLimit=10};
            byte[] bytes=Utf8.GetBytes(serializer.Serialize(value));
            if(secret!="")
            {
                if(bytes.Length>MaxBytes){Array.Clear(bytes,0,bytes.Length);throw new FormatException("共有件数を減らしてください。");}
                string sealedDoc;
                try{sealedDoc=ShareProtection.Seal(secret,bytes);}
                finally{Array.Clear(bytes,0,bytes.Length);}
                bytes=Utf8.GetBytes(sealedDoc);
            }
            if (bytes.Length>MaxBytes) throw new FormatException("1 MiB を超えます。共有件数を減らしてください。");
            string temp=Local(Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp"));
            bool owned=false;
            try
            {
                using (var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    owned=true;
                    CheckHandle(stream,temp);
                    stream.Write(bytes,0,bytes.Length);
                    stream.Flush(true);
                }
                Folder(folder,false);
                if (settings && File.Exists(path))
                {
                    if (IsDirectory(path)) throw new IOException("設定の保存先を確認してください。");
                    File.Replace(temp,path,null);
                }
                else File.Move(temp,path);
                owned=false;
            }
            finally { if (owned && File.Exists(temp)) File.Delete(temp); }
        }

        static List<Map> Payload(IEnumerable<PromptItem> items)
        {
            var payload=new List<Map>();
            foreach (var item in items)
            {
                var row=new Map {{"provider",item.Provider},{"utc",item.Utc.ToString("o",CultureInfo.InvariantCulture)},{"text",item.Text}};
                if (item.Kind!="prompt") row.Add("kind",item.Kind);
                payload.Add(row);
            }
            return payload;
        }
        internal static void Export(string path,List<PromptItem> items) { Export(path,items,""); }
        internal static void Export(string path,List<PromptItem> items,string invite,string secret="")
        {
            ValidateInvite(invite);
            if(secret=="" && items!=null && items.Any(i=>i!=null && i.Kind=="template"))throw new FormatException("定型文の共有には暗号化が必要です。");
            var doc=new Map {{"schema",Schema},{"version",1},{"items",Payload(ValidateItems(items))}};
            if (!String.IsNullOrEmpty(invite)) doc.Add("invite",invite);
            Write(SharePath(path),doc,false,false,secret);
        }
        sealed class SnapshotFile
        {
            internal string Invite="";
            internal List<PromptItem> Items;
            internal string Link="";
            internal DateTime Synced;
        }
        internal static string ReadPrivate(string path){return Read(Local(path));}
        internal static void WritePrivate(string path,object settings){Write(Local(path),settings,true);}
        const string LiveSchema="ai-usage-bar.live";
        static void OnlyMetrics(List<PromptItem> items,bool sealedFile)
        {
            if(items==null || items.Any(i=>i==null || (i.Kind!="account" && i.Kind!="activity" && i.Kind!="quota" && !(sealedFile && i.Kind=="task" && ShareTask.IsSummary(i))) ||
                !Feeds.Sources.Contains(i.Provider)))throw new FormatException("自動共有の対象外です。");
        }
        internal static void Publish(string folder,string id,string invite,List<PromptItem> items,bool create,string secret="")
        {
            ValidateInvite(id);ValidateInvite(invite);
            if(String.IsNullOrEmpty(id) || String.IsNullOrEmpty(invite) || id==invite)throw new FormatException();
            string root=Local(folder);Folder(root,false);
            string path=SharePath(Path.Combine(root,"usage-"+id+Extension));
            OnlyMetrics(items,secret!="");
            if(!create && File.Exists(path))
            {
                var previous=Open(path,secret);
                if(previous.Link!=id || previous.Invite!=invite)throw new IOException("別の共有ファイルです。");
            }
            var value=new Map{{"schema",LiveSchema},{"version",1},{"link",id},{"invite",invite},
                {"synced",DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture)},{"items",Payload(items.Count>0?ValidateItems(items):items)}};
            Write(path,value,!create,true,secret);
        }
        static SnapshotFile Open(string path,string secret="")
        {
            var text=Read(SharePath(path));
            if(secret!="")text=ShareProtection.Unseal(secret,text);
            var reader=new Reader(text);
            var result=new SnapshotFile();
            reader.Document(false,result);
            if(secret=="" && result.Items.Any(i=>i.Kind=="template"))throw new FormatException("定型文の共有には暗号化が必要です。");
            if(result.Link!="")OnlyMetrics(result.Items,secret!="");
            if(result.Link=="" || result.Items.Count!=0)result.Items=ValidateItems(result.Items);
            return result;
        }
        internal static List<PromptItem> Import(string path) { var s=Open(path);return s.Link!="" && s.Synced<DateTime.UtcNow.AddDays(-1)?new List<PromptItem>():s.Items; }
        internal static string InviteOf(string path,string secret="") { return Open(path,secret).Invite; }

        // Never enumerate or import the local billing store as a shared snapshot.
        internal static List<PromptItem> ReadBills(string root)
        {
            var result=new SnapshotFile();
            try
            {
                var reader=new Reader(Read(Local(Path.Combine(Local(root),BillingSettings))));
                reader.Document(false,result,true);
                return result.Items;
            }
            catch (FileNotFoundException) { return new List<PromptItem>(); }
            catch (DirectoryNotFoundException) { return new List<PromptItem>(); }
        }
        internal static void WriteBills(string root,List<Bill> bills)
        {
            if (bills.Count>MaxBills) throw new FormatException("料金の登録件数が上限を超えました。");
            var items=Payload(bills.Select(b=>b.Item()));
            Write(Local(Path.Combine(Local(root),BillingSettings)),new {schema=BillingSchema,version=1,items=items},true);
        }

        static void ValidatePeer(Peer peer)
        {
            if (peer==null || String.IsNullOrWhiteSpace(peer.Name) || peer.Name.Length>48 ||
                peer.Name.Any(Char.IsControl) || UnsafeText(peer.Name)) throw new FormatException("表示名は 48 文字以内の別名にしてください。");
            ValidateInvite(peer.Invite);
            if(peer.Secret!="" && !ShareProtection.Valid(peer.Secret))throw new FormatException("共有鍵が不正です。");
            if (String.IsNullOrEmpty(peer.Folder))
            {
                if (String.IsNullOrEmpty(peer.Invite) && peer.Secret=="") throw new FormatException("共有先を選択してください。");
            }
            else Local(peer.Folder);
        }
        internal static List<PromptItem> ReadPeer(Peer peer,out int errors)
        {
            errors=0;
            var results=new List<PromptItem>();
            if (peer==null || !peer.Enabled || String.IsNullOrEmpty(peer.Folder)) return results;
            var keys=new HashSet<string>(StringComparer.Ordinal);
            try
            {
                ValidatePeer(peer);
                string path=Local(peer.Folder);
                bool directory=IsDirectory(path);
                IEnumerable<string> files=directory ? Directory.EnumerateFiles(path,"*"+Extension,SearchOption.TopDirectoryOnly)
                    .Take(MaxFiles+1).OrderByDescending(f=>Path.GetFileName(f).StartsWith("usage-",StringComparison.OrdinalIgnoreCase)).AsEnumerable() : new[]{path};
                int count=0;
                foreach (string file in files)
                {
                    if (++count>MaxFiles) { errors++; break; }
                    try
                    {
                        var snapshot=Open(file,peer.Secret);
                        if(snapshot.Link!="" && snapshot.Synced<DateTime.UtcNow.AddDays(-1))continue;
                        if (snapshot.Invite!=(peer.Invite??"")) { if (!directory) errors++; continue; }
                        foreach (var item in snapshot.Items)
                        {
                            if (!keys.Add(Key(item))) continue;
                            if (results.Count>=MaxPeerItems) { errors++; return results; }
                            item.SharedUtc=snapshot.Synced;
                            results.Add(item);
                        }
                    }
                    catch (Exception e) { if (!Recoverable(e)) throw; errors++; }
                }
            }
            catch (Exception e) { if (!Recoverable(e)) throw; errors++; }
            return results;
        }
        static bool Recoverable(Exception e)
        {
            return e is IOException || e is FormatException || e is UnauthorizedAccessException ||
                e is ArgumentException || e is NotSupportedException || e is System.Security.SecurityException;
        }
        internal static List<Peer> Load() { return LoadAt(Feeds.Root); }
        internal static void ValidateSource(string path)
        {
            path=Local(path);
            if(!IsDirectory(path))SharePath(path);
        }
        internal static void Save(List<Peer> peers) { SaveAt(Feeds.Root,peers); }
        internal static List<Peer> LoadAt(string root)
        {
            try
            {
                string path=Path.Combine(Local(root),Settings);
                string text=Read(path);
                bool secured=text.StartsWith("{\"version\":2,\"protectedPeers\":\"",StringComparison.Ordinal);
                if(secured)
                {
                    var box=new Reader(text).ProtectedPeers();
                    text=ShareProtection.ReadSettings(root,box);
                }
                var data=new Reader(text).Document(true,null,false,secured);
                foreach (var peer in data) ValidatePeer(peer);
                if(secured && !data.Any(x=>x.Secret!=""))throw new FormatException();
                return data;
            }
            catch (FileNotFoundException) { return new List<Peer>(); }
            catch (DirectoryNotFoundException) { return new List<Peer>(); }
        }
        internal static void SaveAt(string root,List<Peer> peers)
        {
            if (peers==null || peers.Count>MaxPeers) throw new FormatException("登録は 64 件までです。");
            foreach (var peer in peers)
            {
                ValidatePeer(peer);
                // New selections and every read check the filesystem separately.
                // An offline peer must not prevent disabling other members.
            }
            var settings=peers.Select(p=>{
                var row=new Map {{"name",p.Name},{"folder",p.Folder??""},{"enabled",p.Enabled},{"invite",p.Invite??""}};
                if(p.Secret!="")row.Add("secret",p.Secret);
                return row;
            }).ToArray();
            object doc=new {version=1,peers=settings};
            var secrets=peers.Where(x=>x.Secret!="").Select(x=>x.Secret).ToArray();
            if(secrets.Length>0)
            {
                if(secrets.Distinct().Count()!=secrets.Length)throw new FormatException("相手ごとに別の共有鍵を使ってください。");
                string json=new JavaScriptSerializer {MaxJsonLength=MaxBytes,RecursionLimit=10}.Serialize(doc);
                string box=ShareProtection.ProtectSettings(root,json);
                doc=new {version=2,protectedPeers=box};
            }
            Write(Path.Combine(Local(root),Settings),doc,true);
        }

        // Schema-specific, fixed depth. Reject extra or duplicate fields, trailing
        // content, implicit type coercion, and non-standard JSON escape sequences.
        sealed class Reader
        {
            readonly string source;
            int pos;
            internal Reader(string data) { source=data; }
            static FormatException Invalid() { return new FormatException("共有ファイルの形式または版が不正です。"); }
            void Space() { while (pos<source.Length && " \t\r\n".IndexOf(source[pos])>=0) pos++; }
            bool Take(char c)
            {
                Space();
                if (pos>=source.Length || source[pos]!=c) return false;
                pos++; return true;
            }
            void Need(char c) { if (!Take(c)) throw Invalid(); }
            bool Word(string literal)
            {
                Space();
                if (source.Length-pos<literal.Length || String.CompareOrdinal(source,pos,literal,0,literal.Length)!=0) return false;
                pos+=literal.Length; return true;
            }
            string Str(int max)
            {
                Need('"');
                var b=new StringBuilder();
                while (pos<source.Length && b.Length<=max)
                {
                    char c=source[pos++];
                    if (c=='"')
                    {
                        string value=b.ToString();
                        try { Utf8.GetByteCount(value); } catch (EncoderFallbackException) { throw Invalid(); }
                        return value;
                    }
                    if (c<32) throw Invalid();
                    if (c=='\\')
                    {
                        if (pos==source.Length) throw Invalid();
                        c=source[pos++];
                        if (c=='u')
                        {
                            ushort unit;
                            if (source.Length-pos<4 || !UInt16.TryParse(source.Substring(pos,4),NumberStyles.AllowHexSpecifier,
                                CultureInfo.InvariantCulture,out unit)) throw Invalid();
                            pos+=4; c=(char)unit;
                        }
                        else
                        {
                            int j="\"\\/bfnrt".IndexOf(c);
                            if (j<0) throw Invalid();
                            c="\"\\/\b\f\n\r\t"[j];
                        }
                    }
                    b.Append(c);
                }
                throw Invalid();
            }
            void Object(Action<string> field)
            {
                Need('{');
                var fields=new HashSet<string>(StringComparer.Ordinal);
                do
                {
                    string key=Str(16);
                    if (!fields.Add(key)) throw Invalid();
                    Need(':'); field(key);
                } while (Take(','));
                Need('}');
            }
            List<T> Array<T>(Func<T> entry,int max)
            {
                var list=new List<T>();
                Need('[');
                if (Take(']')) return list;
                do
                {
                    if (list.Count==max) throw Invalid();
                    list.Add(entry());
                } while (Take(','));
                Need(']'); return list;
            }
            PromptItem Item()
            {
                var item=new PromptItem();
                string stamp=null;
                Object(key=>{
                    switch(key)
                    {
                        case "provider": item.Provider=Str(48); break;
                        case "text": item.Text=Str(MaxText); break;
                        case "kind": item.Kind=Str(8); break;
                        case "utc":
                            stamp=Str(32);
                            if (!DateTime.TryParseExact(stamp,new[]{"yyyy-MM-dd'T'HH:mm:ss'Z'","yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"},
                                CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out item.Utc))
                                throw Invalid();
                            break;
                        default: throw Invalid();
                    }
                });
                if (item.Kind=="billing" && stamp!=item.Utc.ToString("o",CultureInfo.InvariantCulture)) throw Invalid();
                return item;
            }
            internal string ProtectedPeers()
            {
                string box=null;bool version=false;
                Object(key=>{
                    if(key=="version"){Need('2');version=true;}
                    else if(key=="protectedPeers")box=Str(MaxBytes);
                    else throw Invalid();
                });
                Space();
                if(pos!=source.Length || box==null || !version)throw Invalid();
                return box;
            }
            Peer PeerEntry(bool secured)
            {
                var p=new Peer();
                Object(key=>{
                    switch(key)
                    {
                        case "name":p.Name=Str(48);break;
                        case "folder":p.Folder=Str(245);break;
                        case "secret":if(!secured)throw Invalid();p.Secret=Str(96);if(p.Secret=="")throw Invalid();break;
                        case "invite":p.Invite=Str(32);break;
                        case "enabled":if (Word("true")) p.Enabled=true; else if (!Word("false")) throw Invalid();break;
                        default:throw Invalid();
                    }
                });
                return p;
            }
            internal List<Peer> Document(bool settings,SnapshotFile file,bool billing=false,bool secured=false)
            {
                List<Peer> peers=null;
                bool schema=false, version=false,live=false;
                Object(key=>{
                    if (key=="version") { Need('1'); version=true; }
                    else if (settings && key=="peers") peers=Array(()=>PeerEntry(secured),MaxPeers);
                    else if (!settings && key=="schema"){
                        string id=Str(32);live=!billing && id==LiveSchema;
                        schema=live || id==(billing ? BillingSchema : Schema);
                    }
                    else if (!settings && !billing && key=="link"){
                        file.Link=Str(32);ValidateInvite(file.Link);if(file.Link=="")throw Invalid();
                    }
                    else if (!settings && !billing && key=="synced"){
                        if(!DateTime.TryParseExact(Str(32),"o",CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out file.Synced) ||
                            file.Synced.Kind!=DateTimeKind.Utc || file.Synced.Year<1970 || file.Synced>DateTime.UtcNow.AddMinutes(2))throw Invalid();
                    }
                    else if (!settings && key=="items") file.Items=Array(Item,billing ? MaxBills : MaxItems);
                    else if (!settings && !billing && key=="invite")
                    {
                        file.Invite=Str(32);
                        if (file.Invite.Length==0) throw Invalid();
                        ValidateInvite(file.Invite);
                    }
                    else throw Invalid();
                });
                Space();
                if (pos!=source.Length || !version || (settings ? peers==null : !schema || file.Items==null)) throw Invalid();
                if(!settings && (live!=(file.Link!="") || live!=(file.Synced!=DateTime.MinValue) ||
                    (live && (file.Invite=="" || file.Link==file.Invite))))throw Invalid();
                return peers;
            }
        }
    }
}
