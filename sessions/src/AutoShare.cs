using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal sealed class AutoLink
    {
        internal string Name="", Folder="", Invite="", Id="", Secret="";
        internal ShareTask[] Tasks=new ShareTask[0];
        internal string[] Providers=new string[0];
        internal bool Plans, Payments, Counts, Quotas;
        internal bool NamedWindows; // New mail grants only. Not persisted in legacy settings.
        internal DateTime UntilUtc;
    }

    internal static class AutoShare
    {
        internal const int MaxLinks=16;
        internal const string FileName="auto-share.local.json";
        static readonly Store Local=new Store(Feeds.Root,()=>DateTime.UtcNow,
            (data,link)=>AccountData.ForShare(data,link),
            (folder,id,invite,items,create,key)=>Sharing.Publish(folder,id,invite,items,create,key));
        internal static List<AutoLink> Load() { return Local.Load(); }
        internal static void Start(AutoLink link,Snapshot data) { Local.Start(link,data); }
        internal static bool Stop(string id) { return Local.Stop(id); }
        internal static void Tick(Snapshot data,bool freshUsage=false) { Local.Tick(data,freshUsage); }
        internal static string Status(string id) { return Local.Status(id); }
        internal static int Active { get { return Local.Active; } }

        // This type is used only inside a DPAPI-protected activation file. Neither a
        // received snapshot nor an invitation is an activation or a settings source.
        sealed class Record
        {
            public string Name,Folder,Invite,Id,Until,Secret;
            public ShareTask[] Tasks;
            public string[] Providers;
            public bool Plans,Payments,Counts,Quotas;
            public Record() { }
        }
        static Record Pack(AutoLink link)
        {
            return new Record {Name=link.Name,Folder=link.Folder,Invite=link.Invite,Id=link.Id,
                Secret=link.Secret,Tasks=link.Tasks,Until=link.UntilUtc.ToString("o",CultureInfo.InvariantCulture),Providers=link.Providers,
                Plans=link.Plans,Payments=link.Payments,Counts=link.Counts,Quotas=link.Quotas};
        }
        static AutoLink Unpack(Record r)
        {
            return new AutoLink {Name=r.Name,Folder=r.Folder,Invite=r.Invite,Id=r.Id,
                Secret=r.Secret??"",Tasks=r.Tasks??new ShareTask[0],UntilUtc=DateTime.ParseExact(r.Until,"o",CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind),
                Providers=r.Providers,Plans=r.Plans,Payments=r.Payments,Counts=r.Counts,Quotas=r.Quotas};
        }
        internal sealed class Store
        {
            readonly object gate=new object();
            readonly string root,file;
            readonly byte[] entropy,protectedEntropy;
            readonly Func<DateTime> clock;
            readonly Func<Snapshot,AutoLink,List<PromptItem>> collect;
            readonly Action<string,string,string,List<PromptItem>,bool,string> publish;
            readonly Dictionary<string,DateTime> next=new Dictionary<string,DateTime>();
            readonly Dictionary<string,string> messages=new Dictionary<string,string>();
            readonly HashSet<string> stopping=new HashSet<string>();
            bool invalid;
            internal volatile int Active;
            internal Store(string path,Func<DateTime> now,Func<Snapshot,AutoLink,List<PromptItem>> reader,
                Action<string,string,string,List<PromptItem>,bool> writer)
                :this(path,now,reader,(folder,id,invite,items,create,key)=>{
                    if(key!="")throw new FormatException();
                    writer(folder,id,invite,items,create);
                }){}
            internal Store(string path,Func<DateTime> now,Func<Snapshot,AutoLink,List<PromptItem>> reader,
                Action<string,string,string,List<PromptItem>,bool,string> writer)
            {
                root=Path.GetFullPath(path).TrimEnd('\\');
                file=Path.Combine(root,FileName);
                entropy=Encoding.UTF8.GetBytes("AIUsageBar.Sessions/AutoShare/1\n"+Environment.MachineName+"\n"+file.ToUpperInvariant());
                protectedEntropy=Encoding.UTF8.GetBytes("AIUsageBar.Sessions/AutoShare/2\n"+Environment.MachineName+"\n"+file.ToUpperInvariant());
                clock=now;collect=reader;publish=writer;
            }
            static bool Overlap(string a,string b)
            {
                return (a+"\\").StartsWith(b+"\\",StringComparison.OrdinalIgnoreCase) ||
                    (b+"\\").StartsWith(a+"\\",StringComparison.OrdinalIgnoreCase);
            }
            static void Folder(string path)
            {
                Sharing.ValidateSource(path);
                if (!Directory.Exists(path)) throw new IOException("共有用の既存フォルダーを選択してください。");
            }
            void Validate(AutoLink link,List<AutoLink> peers,bool start)
            {
                if (link==null) throw new FormatException();
                link.Name=(link.Name??"").Trim();
                if (link.Name=="" || link.Name.Length>48 || link.Name.Any(Char.IsControl))
                    throw new FormatException("相手の表示名を入力してください。");
                link.Invite=Invitation.Normalize(link.Invite);
                if (String.IsNullOrEmpty(link.Invite) || !Regex.IsMatch(link.Invite,@"\A[0-9a-f]{32}\z"))
                    throw new FormatException("相手から届いた招待コードが必要です。");
                if (!Regex.IsMatch(link.Id??"", @"\A[0-9a-f]{32}\z")) throw new FormatException();
                var now=clock();
                if (link.UntilUtc.Kind!=DateTimeKind.Utc || (start && link.UntilUtc<=now) ||
                    link.UntilUtc>now.AddDays(90).AddMinutes(5)) throw new FormatException("共有期限は今から90日以内で指定してください。");
                if(link.Secret!="" && (!ShareProtection.Valid(link.Secret) || peers.Any(x=>x.Secret==link.Secret)))
                    throw new FormatException("この相手専用の有効な共有鍵を使ってください。");
                if (link.Tasks==null || link.Tasks.Length>ShareTask.Limit)throw new FormatException();
                if (!link.Plans && !link.Payments && !link.Counts && !link.Quotas && link.Tasks.Length==0)
                    throw new FormatException("共有する項目を選択してください。");
                if (link.Providers==null || link.Providers.Length==0 || link.Providers.Length>WorkAi.ShareSources.Length)
                    throw new FormatException("共有する AI を選択してください。");
                var providers=new List<string>();
                foreach (var value in link.Providers)
                {
                    string name=WorkAi.ShareSources.FirstOrDefault(s=>String.Equals(s,(value??"").Trim(),StringComparison.OrdinalIgnoreCase));
                    if (name==null) throw new FormatException("対応していない AI です。");
                    if (!providers.Contains(name)) providers.Add(name);
                }
                link.Providers=providers.ToArray();
                if(providers.Any(WorkAi.Known) && !link.Counts && !link.Quotas)
                    throw new FormatException("Copilot と Gemini は残量または会話数を選んでください。");
                ShareTask.Validate(link);
                link.Folder=(link.Folder??"").Replace('/','\\').TrimEnd('\\');
                if (!Regex.IsMatch(link.Folder,@"\A[A-Za-z]:\\.+") ||
                    !String.Equals(Path.GetFullPath(link.Folder),link.Folder,StringComparison.OrdinalIgnoreCase) ||
                    Overlap(link.Folder,root)) throw new IOException("アプリの保存先とは別の共有専用フォルダーを選択してください。");
                if (peers.Count>=MaxLinks) throw new FormatException("自動共有は16件までです。");
                if (peers.Any(p=>p.Id==link.Id || p.Invite==link.Invite || Overlap(p.Folder,link.Folder)))
                    throw new FormatException("登録済みの招待コードか共有先です。相手ごとに別のフォルダーを使ってください。");
                // A disconnected folder must not prevent the user from stopping a link.
                if (start) Folder(link.Folder);
            }
            static JavaScriptSerializer Json()
            {
                return new JavaScriptSerializer {MaxJsonLength=Sharing.MaxBytes,RecursionLimit=8};
            }
            List<AutoLink> Read()
            {
                var result=new List<AutoLink>();
                string raw;
                try { raw=Sharing.ReadPrivate(file); }
                catch (FileNotFoundException) { return result; }
                catch (DirectoryNotFoundException) { return result; }
                byte[] clear=null;
                try
                {
                    var js=Json();
                    var outer=js.DeserializeObject(raw) as Dictionary<string,object>;
                    if(outer==null || outer.Count!=2)throw new FormatException();
                    bool protectedLinks=Object.Equals(outer["version"],2);
                    if(!protectedLinks && !Object.Equals(outer["version"],1))throw new FormatException();
                    byte[] cipher=Convert.FromBase64String((string)outer["protectedLinks"]);
                    clear=ProtectedData.Unprotect(cipher,protectedLinks?protectedEntropy:entropy,DataProtectionScope.CurrentUser);
                    var entries=js.Deserialize<Record[]>(new UTF8Encoding(false,true).GetString(clear));
                    if (entries==null || entries.Length>MaxLinks) throw new FormatException();
                    foreach (var entry in entries)
                    {
                        var link=Unpack(entry);
                        Validate(link,result,false);
                        result.Add(link);
                    }
                    if(result.Any(p=>p.Secret!="")!=protectedLinks)throw new FormatException();
                    return result;
                }
                catch (Exception) { throw new InvalidDataException("自動共有の設定を確認できないため、更新を停止しました。"); }
                finally { if (clear!=null) Array.Clear(clear,0,clear.Length); }
            }
            void Save(List<AutoLink> links)
            {
                var clear=new UTF8Encoding(false,true).GetBytes(Json().Serialize(links.Select(Pack).ToArray()));
                try
                {
                    bool secured=links.Any(p=>p.Secret!="");
                    var cipher=ProtectedData.Protect(clear,secured?protectedEntropy:entropy,DataProtectionScope.CurrentUser);
                    Sharing.WritePrivate(file,new {version=secured?2:1,protectedLinks=Convert.ToBase64String(cipher)});
                }
                finally { Array.Clear(clear,0,clear.Length); }
            }
            internal List<AutoLink> Load()
            {
                lock (gate) return Read();
            }
            internal string Status(string id)
            {
                lock (gate)
                {
                    if (invalid) return "設定の読み取りエラー ・ 更新を停止中";
                    string text;
                    return id!=null && messages.TryGetValue(id,out text)?text:"更新待ち";
                }
            }
            void Send(AutoLink link,Snapshot data,bool create)
            {
                if (data==null) throw new ArgumentNullException("data");
                // Only the scopes are needed to generate a snapshot. Keep the local alias,
                // invitation and output location out of the item generator.
                var items=collect(data,new AutoLink {Providers=(string[])link.Providers.Clone(),Plans=link.Plans,
                    Payments=link.Payments,Counts=link.Counts,Quotas=link.Quotas,UntilUtc=link.UntilUtc});
                if (items==null || items.Any(x=>x==null || !link.Providers.Contains(x.Provider) || !WorkAi.ShareItem(x) ||
                    !(x.Kind=="quota" && link.Quotas || x.Kind=="activity" && link.Counts ||
                      x.Kind=="account" && (link.Plans || link.Payments))))
                    throw new FormatException("共有の選択に含まれない項目があります。");
                Folder(link.Folder);
                if (clock()>=link.UntilUtc) throw new InvalidOperationException("共有期限を過ぎました。");
                ShareTask.Append(data,link,items);
                publish(link.Folder,link.Id,link.Invite,items,create,link.Secret);
                var now=clock();
                messages[link.Id]=(items.Count==0?"対象データなし ・ ":"更新済み ・ ")+now.ToLocalTime().ToString("M/d HH:mm");
                next[link.Id]=now.AddMinutes(5);
            }
            bool Clear(AutoLink link)
            {
                try
                {
                    Folder(link.Folder);
                    publish(link.Folder,link.Id,link.Invite,new List<PromptItem>(),false,link.Secret);
                    return true;
                }
                catch (Exception) { return false; }
            }
            internal void Start(AutoLink link,Snapshot data)
            {
                lock (gate)
                {
                    var peers=Read();
                    if (link==null) throw new ArgumentNullException("link");
                    link.Id=Guid.NewGuid().ToString("N");
                    Validate(link,peers,true);
                    Send(link,data,true);
                    peers.Add(link);
                    try { Save(peers); }
                    catch (Exception)
                    {
                        messages.Remove(link.Id);next.Remove(link.Id);
                        bool cleared=Clear(link);
                        throw new IOException(cleared?"設定を保存できず、初回の共有内容を空にしました。":
                            "設定を保存できませんでした。初回のファイルが残っている可能性があります。");
                    }
                    invalid=false;
                    Active=peers.Count;
                }
            }
            internal bool Stop(string id)
            {
                lock (gate)
                {
                    var peers=Read();
                    var link=peers.FirstOrDefault(p=>p.Id==id);
                    if (link==null) return false;
                    stopping.Add(id);
                    peers.Remove(link);
                    Save(peers);
                    Active=peers.Count;
                    stopping.Remove(id);next.Remove(id);
                    bool cleared=Clear(link);
                    messages[id]=cleared?"停止済み":"停止済み ・ 共有先に前回の内容が残っている可能性があります";
                    return cleared;
                }
            }
            internal void Tick(Snapshot data,bool freshUsage=false)
            {
                lock (gate)
                {
                    try
                    {
                        var peers=Read();
                        var now=clock();
                        var expired=peers.Where(p=>p.UntilUtc<=now || stopping.Contains(p.Id)).ToArray();
                        if (expired.Length>0)
                        {
                            foreach (var p in expired) peers.Remove(p);
                            Save(peers);
                            foreach (var p in expired)
                            {
                                stopping.Remove(p.Id);next.Remove(p.Id);
                                messages[p.Id]=Clear(p)?"停止済み":"停止済み ・ 前回分の消去を確認できません";
                            }
                        }
                        invalid=false;
                        Active=peers.Count;
                        if(data==null)return; // Maintenance only. Never publish a stale snapshot.
                        foreach (var p in peers)
                        {
                            DateTime due;
                            if (!freshUsage && next.TryGetValue(p.Id,out due) && now<due) continue;
                            next[p.Id]=now.AddMinutes(5);
                            try { Send(p,data,false); }
                            catch (Exception) { messages[p.Id]="更新できません ・ 共有先と設定を確認してください"; }
                        }
                    }
                    catch (Exception) { invalid=true;Active=-1; }
                }
            }
        }
    }
}
