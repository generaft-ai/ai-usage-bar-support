using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Mail;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Link sharing has its own grants. A legacy folder grant never enables a network transfer.
    internal sealed class MailLink
    {
        public string Deployment="",Id="",Token="",Public="",Private="",Name="",State="";
        public bool Sending,Quotas,Plans,Counts,Payments,Stopping;
        public string[] Providers=new string[0];
        public long Until;
        internal AutoLink Scope(){
            return new AutoLink{Plans=Plans,Payments=Payments,Quotas=Quotas,Counts=Counts,Providers=Providers,NamedWindows=true};
        }
    }
    internal sealed class MailSettings
    {
        public string Deployment="",Admin="",Owner="";
        public List<MailLink> Links=new List<MailLink>();
    }
    internal sealed class MailView
    {
        internal Peer Peer;
        internal List<PromptItem> Items=new List<PromptItem>();
        internal string Status;
        internal int Errors;
    }
    internal static class MailEnvelope
    {
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=49152,RecursionLimit=7};}
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static string B64(byte[] b){return Convert.ToBase64String(b).TrimEnd('=').Replace('/','_').Replace('+','-');}
        internal static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();}
        internal static string Token(){
            using(var r=RandomNumberGenerator.Create()){var b=new byte[32];r.GetBytes(b);return Hex(b);}
        }
        internal static string Pin(string pub){
            using(var h=SHA256.Create())return Hex(h.ComputeHash(Encoding.ASCII.GetBytes(pub)));
        }
        internal static void KeyPair(MailLink l){
            using(var rsa=new RSACng(2048)){
                var p=rsa.ExportParameters(false);
                if(!p.Exponent.SequenceEqual(new byte[]{1,0,1}))throw new CryptographicException();
                l.Public=B64(p.Modulus);l.Private=Convert.ToBase64String(rsa.Key.Export(CngKeyBlobFormat.GenericPrivateBlob));
            }
        }
        static RSAParameters PublicKey(string pub){
            if(!Regex.IsMatch(pub??"",@"\A[A-Za-z0-9_-]{342}\z"))throw new FormatException();
            byte[] n=Convert.FromBase64String(pub.Replace('-','+').Replace('_','/')+"==");
            if(n.Length!=256 || n[0]<128 || n[255]%2==0 || B64(n)!=pub)throw new FormatException();
            return new RSAParameters{Modulus=n,Exponent=new byte[]{1,0,1}};
        }
        static byte[] Compress(byte[] b){
            using(var m=new MemoryStream()){
                using(var gzip=new GZipStream(m,CompressionMode.Compress,true))gzip.Write(b,0,b.Length);
                return m.ToArray();
            }
        }
        static byte[] Expand(byte[] b){
            using(var stream=new GZipStream(new MemoryStream(b),CompressionMode.Decompress))
            using(var m=new MemoryStream()){
                var buf=new byte[4096];int n;
                while((n=stream.Read(buf,0,buf.Length))>0){
                    if(m.Length+n>49152)throw new FormatException();
                    m.Write(buf,0,n);
                }
                return m.ToArray();
            }
        }
        static readonly Regex Meter=new Regex(
            @"\A(?:(?<slot>枠 [1-8]|"+ClaudeQuotaLabel.Legacy+@"|(?<extra>"+ClaudeQuotaLabel.Extended+@"))|"+
            @"[0-9]{1,3}(?:日|時間)|週間|月間|(?:Claude/GPT|Gemini) (?:5時間|週間))   残り (?:100|[0-9]{1,2}(?:[.,][0-9])?)%\z",
            RegexOptions.CultureInvariant);
        static Match Check(PromptItem i,bool sending){
            if(i==null || !WorkAi.ShareItem(i) || Sharing.Check(i)!="" ||
               !String.IsNullOrEmpty(i.Session) || (i.Kind!="quota" && i.Kind!="account" && i.Kind!="activity"))
                throw new FormatException();
            if(i.Kind!="quota" || WorkAi.Known(i.Provider))return Match.Empty;
            var m=Meter.Match(i.Text);
            if(!m.Success || (m.Groups["extra"].Success && (!sending || i.Provider!="Claude Code" ||
                !ClaudeQuotaLabel.Extra(m.Groups["extra"].Value))))
                throw new FormatException();
            return m;
        }
        // Preserve the four-column v1 rows, including the old ordinal of each
        // unnamed Claude meter. New readers can restore the matching row's
        // explicit scope from the optional array inside the encrypted frame.
        internal static Frame ToFrame(MailLink l,List<PromptItem> items,DateTime now){
            if(items.Count>80)throw new FormatException();
            var frame=new Frame{v=1,id=l.Id,at=now.Ticks,rows=new string[items.Count][]};
            int slot=0;
            for(int n=0;n<items.Count;n++){
                var i=items[n];
                var meter=Check(i,true);
                if(!l.Providers.Contains(i.Provider) || (i.Kind=="quota" && !l.Quotas) ||
                   (i.Kind=="activity" && !l.Counts))throw new FormatException();
                if(i.Kind=="account"){
                    var a=AccountData.Parse(i);
                    if((!l.Plans && a.Plan!="") || (!l.Payments && (a.Jpy!=null || a.Usd!=null || a.Meter!=null || a.PaidDay!="")))throw new FormatException();
                }
                string text=i.Text;
                if(i.Provider=="Claude Code" && meter.Groups["slot"].Success){
                    slot++;
                    var extra=meter.Groups["extra"];
                    if(extra.Success){
                        if(slot>8)throw new FormatException();
                        if(frame.windows==null)frame.windows=new string[items.Count];
                        frame.windows[n]=extra.Value;
                        text="枠 "+slot.ToString(CultureInfo.InvariantCulture)+text.Substring(extra.Length);
                    }
                }
                frame.rows[n]=new[]{i.Provider,i.Kind,i.Utc.Ticks.ToString(CultureInfo.InvariantCulture),text};
            }
            return frame;
        }
        internal static string Pack(MailLink l,List<PromptItem> items,DateTime now){
            var f=ToFrame(l,items,now);
            var clear=Utf8.GetBytes(Json().Serialize(f.windows==null?(object)new {f.v,f.id,f.at,f.rows}:f));
            if(clear.Length>49152)throw new FormatException();
            var secret=ShareProtection.Generate();
            var cipher=ShareProtection.Seal(secret,Utf8.GetBytes(Convert.ToBase64String(Compress(clear))));
            using(var rsa=new RSACng()){
                rsa.ImportParameters(PublicKey(l.Public));
                var wrap=rsa.Encrypt(Utf8.GetBytes(secret),RSAEncryptionPadding.OaepSHA256);
                var result=Convert.ToBase64String(wrap.Concat(Utf8.GetBytes(cipher)).ToArray());
                if(result.Length>7000)throw new FormatException("共有量が上限を超えました。AI を減らしてください。");
                return result;
            }
        }
        internal sealed class Frame{
            public int v{get;set;}public string id{get;set;}public long at{get;set;}
            public string[][] rows{get;set;}public string[] windows{get;set;}
        }
        internal static List<PromptItem> Unpack(MailLink l,string blob,DateTime now){
            if(String.IsNullOrEmpty(blob) || blob.Length>7000)throw new FormatException();
            var b=Convert.FromBase64String(blob);
            if(b.Length<300)throw new FormatException();
            string key;
            using(var k=CngKey.Import(Convert.FromBase64String(l.Private),CngKeyBlobFormat.GenericPrivateBlob))
            using(var rsa=new RSACng(k))
                key=Utf8.GetString(rsa.Decrypt(b.Take(256).ToArray(),RSAEncryptionPadding.OaepSHA256));
            var json=Utf8.GetString(Expand(Convert.FromBase64String(ShareProtection.Unseal(key,Utf8.GetString(b,256,b.Length-256)))));
            return FromFrame(l,Json().Deserialize<Frame>(json),now);
        }
        internal static List<PromptItem> FromFrame(MailLink l,Frame f,DateTime now){
            if(f==null || f.id!=l.Id || f.v!=1 || f.rows==null || f.rows.Length>80 ||
               (f.windows!=null && f.windows.Length!=f.rows.Length) ||
               f.at<now.AddDays(-1).Ticks || f.at>now.AddMinutes(2).Ticks)throw new FormatException();
            var result=new List<PromptItem>();
            for(int n=0;n<f.rows.Length;n++){
                var a=f.rows[n];
                if(a==null || a.Length!=4)throw new FormatException();
                var i=new PromptItem{Provider=a[0],Kind=a[1],Utc=new DateTime(Int64.Parse(a[2],CultureInfo.InvariantCulture),DateTimeKind.Utc),
                    Text=a[3],SharedUtc=new DateTime(f.at,DateTimeKind.Utc)};
                var meter=Check(i,false);
                if(f.windows!=null && f.windows[n]!=null){
                    var slot=meter.Groups["slot"].Value;
                    if(i.Provider!="Claude Code" || !slot.StartsWith("枠 ",StringComparison.Ordinal) ||
                       !ClaudeQuotaLabel.Extra(f.windows[n]))throw new FormatException();
                    i.Text=f.windows[n]+i.Text.Substring(slot.Length);
                }
                result.Add(i);
            }
            return result;
        }
    }

    internal sealed class MailRelay
    {
        internal const string AwaitingData="許諾済・データ待ち";
        readonly object gate=new object();
        readonly string root,path;
        readonly Func<string,object,Map> rpc;
        readonly Dictionary<string,MailView> received=new Dictionary<string,MailView>();
        readonly Dictionary<string,DateTime> due=new Dictionary<string,DateTime>();
        readonly HashSet<string> working=new HashSet<string>();
        static readonly MailRelay local=new MailRelay(Feeds.Root,RelayHttp.Post);
        internal static MailRelay Local{get{return local;}}
        internal MailRelay(string dir,Func<string,object,Map> transport){
            root=dir;path=Path.Combine(root,"mail-links.v1");rpc=transport;
        }
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=1000000};}
        internal MailSettings Load(){
            lock(gate){
                if(!File.Exists(path))return new MailSettings();
                var box=Json().Deserialize<Map>(Sharing.ReadPrivate(path));
                var s=Json().Deserialize<MailSettings>(ShareProtection.ReadSettings(root,(string)box["sealed"]));
                if(s==null || s.Links==null || s.Links.Count>40)throw new FormatException();return s;
            }
        }
        void Save(MailSettings cfg){
            Directory.CreateDirectory(root);
            Sharing.WritePrivate(path,new {version=1,@sealed=ShareProtection.ProtectSettings(root,Json().Serialize(cfg))});
        }
        static string Email(string value){
            value=(value??"").Trim();
            if(value.Length>254 || !Regex.IsMatch(value,@"\A[A-Za-z0-9_.+'-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\z") || new MailAddress(value).Address!=value)
                throw new FormatException("メールアドレスを確認してください。");
            return value;
        }
        internal string Configure(string deploy,string key){
            string d=RelayHttp.Deployment(deploy.Trim());
            if(!Regex.IsMatch(key,@"\A[a-f0-9]{64}\z"))throw new FormatException();
            var owner=Email((string)rpc(d,new {op="ping",admin=key})["owner"]);
            lock(gate){var s=Load();s.Admin=key;s.Deployment=d;s.Owner=owner;Save(s);}
            return owner;
        }
        internal void Disconnect(){
            lock(gate){var s=Load();s.Admin=s.Owner=s.Deployment="";Save(s);}
        }
        internal void Invite(string name,string address){
            string to=Email(address);
            if(String.IsNullOrWhiteSpace(name) || name.Length>32 || name.Any(Char.IsControl) || name.Contains("@") || name=="自分")throw new FormatException();
            var l=new MailLink{Id=Guid.NewGuid().ToString("N"),Token=MailEnvelope.Token(),Name=name,State="送信を確認中",Until=DateTime.UtcNow.AddHours(48).Ticks};
            MailEnvelope.KeyPair(l);
            string admin;
            lock(gate){
                var s=Load();admin=s.Admin;
                if(admin=="" || s.Links.Count>=40 || s.Links.Any(t=>!t.Sending && t.Name==name))throw new InvalidOperationException("招待設定、件数、同名の登録を確認してください。");
                l.Deployment=s.Deployment;s.Links.Add(l);Save(s);
                working.Add(l.Id);
            }
            try{
                rpc(l.Deployment,new {op="invite",admin=admin,id=l.Id,claim=MailEnvelope.Token(),read=l.Token,to=to,pub=l.Public});
                Status(l.Id,"許諾待ち");
            }catch{Status(l.Id,"送信要確認");throw;}
            finally{lock(gate)working.Remove(l.Id);}
        }
        internal MailLink Preview(string fragment){
            if(!Regex.IsMatch(fragment??"",@"\A[A-Za-z0-9_-]{24,180}\.[a-f0-9]{32}\.[a-f0-9]{64}\.[a-f0-9]{64}\z"))throw new FormatException();
            var parts=fragment.Split('.');
            var r=rpc(parts[0],new {op="preview",id=parts[1],claim=parts[2]});
            var pub=(string)r["pub"];
            if(MailEnvelope.Pin(pub)!=parts[3])throw new FormatException();
            return new MailLink{Sending=true,Name=Email((string)r["owner"]),Deployment=parts[0],Id=parts[1],Public=pub,Token=MailEnvelope.Token()};
        }
        // Check only the approved, already selected payload. An empty field
        // means "unconfirmed", whereas zero remaining is a valid observation.
        internal static bool NeedsRefresh(MailLink grant,Snapshot data,List<PromptItem> rows,DateTime now){
            if(data.Loaded==DateTime.MinValue || data.Loaded.ToUniversalTime()<now.AddMinutes(-30) ||
                rows.Any(i=>i.Utc<now.AddMinutes(-30)))return true;
            foreach(var provider in grant.Providers){
                var available=rows.Where(i=>i.Provider==provider);
                if(grant.Quotas && !available.Any(i=>i.Kind=="quota"))return true;
                if(grant.Counts && !available.Any(i=>i.Kind=="activity"))return true;
                if(WorkAi.Known(provider) || (!grant.Plans && !grant.Payments))continue;
                var accounts=available.Where(i=>i.Kind=="account").Select(AccountData.Parse).ToList();
                if(grant.Plans && !accounts.Any(a=>a.Plan!=""))return true;
                if(grant.Payments && !accounts.Any(a=>a.Jpy.HasValue || a.Usd.HasValue || a.Meter.HasValue))return true;
            }
            return false;
        }
        internal bool Accept(MailLink l,string fragment,int days,Snapshot data){
            if(!l.Sending || (days!=7 && days!=30) || l.Providers.Length==0 || l.Providers.Any(p=>!WorkAi.ShareSources.Contains(p))
               || (l.Providers.Any(WorkAi.Known) && !l.Quotas && !l.Counts)
               || !(l.Counts || l.Quotas || l.Plans || l.Payments))throw new FormatException();
            var parts=fragment.Split('.');
            if(parts.Length!=4 || parts[0]!=l.Deployment || parts[1]!=l.Id || MailEnvelope.Pin(l.Public)!=parts[3])throw new FormatException();
            l.Until=DateTime.UtcNow.AddDays(days).Ticks;l.State="許諾の確認中";l.Stopping=true;
            var rows=AccountData.ForShare(data,l.Scope());
            string blob=MailEnvelope.Pack(l,rows,DateTime.UtcNow);
            bool needsRefresh=NeedsRefresh(l,data,rows,DateTime.UtcNow);
            lock(gate){
                var s=Load();if(s.Links.Count>=40 || s.Links.Any(t=>t.Id==l.Id))throw new InvalidOperationException("同じ招待は重複登録できません。");
                s.Links.Add(l);Save(s);working.Add(l.Id);
            }
            try{
                rpc(l.Deployment,new {op="accept",id=l.Id,claim=parts[2],write=l.Token,days=days,blob=blob});
                lock(gate){
                    var s=Load();var t=s.Links.Single(x=>x.Id==l.Id);
                    if(t.State!="許諾の確認中")return false; // A stop requested while accepting wins.
                    t.Stopping=false;t.State=rows.Count==0?AwaitingData:"共有中";Save(s);
                    if(rows.Count==0)due.Remove(l.Id);
                    else due[l.Id]=DateTime.UtcNow.AddMinutes(5);
                }
            }catch{Status(l.Id,"未確認・送信停止");throw;}
            finally{lock(gate)working.Remove(l.Id);}
            return needsRefresh;
        }
        void Status(string id,string value){
            lock(gate){
                var s=Load();var t=s.Links.FirstOrDefault(l=>l.Id==id);
                if(t!=null && t.State!=value){t.State=value;Save(s);}
            }
        }
        internal List<MailView> Inbox(){
            lock(gate){
                var result=new List<MailView>();
                if(!File.Exists(path))return result;
                foreach(var l in Load().Links.Where(l=>!l.Sending)){
                    MailView v;
                    if(!received.TryGetValue(l.Id,out v) || l.Stopping || l.Until<=DateTime.UtcNow.Ticks){
                        v=new MailView{Status=l.Stopping?"解除中":l.Until<=DateTime.UtcNow.Ticks && l.State!="共有終了"?"期限を確認":l.State,Errors=l.State.Contains("要確認")?1:0};
                    }
                    result.Add(new MailView{Peer=new Peer{Name="招待 / "+l.Name,Enabled=true,Folder="link",Secret="encrypted"},
                        Status=v.Status,Items=v.Items,Errors=v.Errors});
                }
                return result;
            }
        }
        internal void Stop(string id){
            MailLink l;bool busy;
            lock(gate){
                var s=Load();l=s.Links.Single(x=>x.Id==id);
                l.Stopping=true;l.State="停止中";Save(s);received.Remove(id);
                busy=!working.Add(id);
            }
            if(busy)return; // In-flight sync finishes first; Tick retries the tombstone.
            try{
                if(l.Sending)rpc(l.Deployment,new {op="stop",id=id,write=l.Token});
                else rpc(l.Deployment,new {op="remove",id=id,read=l.Token});
                Forget(id);
            }catch(Exception error){
                if(RelayHttp.Expired(error)){Forget(id);return;}
                Status(id,"停止中・通信を確認");throw;
            }finally{lock(gate)working.Remove(id);}
        }
        internal void Forget(string id){
            lock(gate){
                var s=Load();
                if(s.Links.Any(x=>x.Id==id && !x.Stopping))throw new InvalidOperationException();
                s.Links.RemoveAll(x=>x.Id==id);Save(s);received.Remove(id);due.Remove(id);
            }
        }
        internal void SyncOne(MailLink item,Snapshot snap){
            MailLink l;
            lock(gate){
                l=Load().Links.FirstOrDefault(x=>x.Id==item.Id);
                if(l==null || working.Contains(item.Id) || (!l.Stopping && l.State=="共有終了"))return;
                if(snap==null && l.Sending && !MaintenanceDue(l,DateTime.UtcNow))return;
                if(!l.Stopping && l.Until>DateTime.UtcNow.Ticks)working.Add(l.Id);
                else if(!l.Stopping && !l.Sending)working.Add(l.Id);
                else {l.Stopping=true;}
            }
            if(l.Stopping){Stop(l.Id);return;}
            try{
                string state;long expires=0;
                var v=new MailView();
                if(l.Sending){
                    var rows=AccountData.ForShare(snap,l.Scope());
                    // The invitation may arrive before the first CLI scan finishes.
                    // Recheck locally at the next tick without uploading empty frames.
                    if(rows.Count==0 && l.State==AwaitingData){
                        lock(gate)due.Remove(l.Id);
                        return;
                    }
                    var blob=MailEnvelope.Pack(l,rows,DateTime.UtcNow);
                    lock(gate){
                        var grant=Load().Links.FirstOrDefault(x=>x.Id==l.Id);
                        if(grant==null || grant.Stopping || grant.Until<=DateTime.UtcNow.Ticks){
                            due.Remove(l.Id);return;
                        }
                    }
                    rpc(l.Deployment,new {op="put",id=l.Id,write=l.Token,blob=blob});
                    state=rows.Count==0?AwaitingData:"共有中";
                }else{
                    var r=rpc(l.Deployment,new {op="get",id=l.Id,read=l.Token});
                    string flag=(string)r["state"];
                    if(r.ContainsKey("until")){
                        long millis;
                        if(!Int64.TryParse(r["until"] as string,out millis))throw new FormatException();
                        expires=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(millis).Ticks;
                        if(expires>DateTime.UtcNow.AddDays(31).Ticks || expires<=DateTime.UtcNow.Ticks)throw new FormatException();
                    }
                    if(flag=="active"){
                        // An already displayed grant can be revoked between refreshes.
                        // The relay's get response includes a sealed payload. Do not
                        // open it or import new readings during a revocation check.
                        if(snap==null)return;
                        v.Items=MailEnvelope.Unpack(l,(string)r["blob"],DateTime.UtcNow);
                        state=v.Items.Count==0?AwaitingData:"受信中";
                    }else if(flag=="waiting")state="許諾待ち";
                    else if(flag=="stopped")state="共有終了";
                    else throw new FormatException();
                }
                lock(gate){
                    var s=Load();var t=s.Links.Single(x=>x.Id==l.Id);
                    if(t.Stopping)return;
                    if(!l.Sending){v.Status=state;received[l.Id]=v;}
                    if(state==AwaitingData){
                        if(l.Sending)due.Remove(l.Id);
                        else due[l.Id]=DateTime.UtcNow.AddMinutes(1);
                    }
                    bool save=t.State!=state;
                    if(expires>0 && expires!=t.Until){t.Until=expires;save=true;}
                    else if(expires==0 && (state=="受信中" || state==AwaitingData) && t.Until==l.Until && t.State!="受信中" && t.State!=AwaitingData && t.Until<DateTime.UtcNow.AddDays(2.1).Ticks){
                        t.Until=DateTime.UtcNow.AddDays(30).Ticks;save=true;
                    }
                    t.State=state;if(save)Save(s);
                }
            }catch(Exception error){
                lock(gate){
                    received.Remove(l.Id);
                    if(RelayHttp.Expired(error)){Status(l.Id,"共有終了");return;}
                    Status(l.Id,l.Sending?"送信要確認":"受信要確認");
                }
                throw;
            }finally{lock(gate)working.Remove(l.Id);}
        }
        DateTime next,nextMaintenance;
        Task active;
        Snapshot requested;
        internal static bool MaintenanceDue(MailLink l,DateTime now){
            return l.Stopping || (l.Sending && l.Until<=now.Ticks);
        }
        // "manual" refreshes the inbox, e.g. from the invitation list. Only a
        // completed product usage scan may also bypass the sender interval.
        internal Task Tick(Snapshot snap,bool manual=false,bool freshUsage=false){
            bool maintenance=snap==null;
            if(maintenance)freshUsage=false;
            lock(gate){
                if(active!=null){
                    if(!freshUsage)return Task.FromResult(false);
                    // A maintenance read or earlier request is in progress.
                    // Retain just the newest scan. The worker reloads the grants
                    // before sending, so a stop or expiry still takes precedence.
                    requested=snap;
                    return active;
                }
                if(!File.Exists(path) || (!manual && !freshUsage && DateTime.UtcNow<(maintenance?nextMaintenance:next)))return Task.FromResult(false);
                if(maintenance)nextMaintenance=DateTime.UtcNow.AddSeconds(20);
                else next=DateTime.UtcNow.AddSeconds(20);
                return active=Task.Run(()=>Drain(snap,manual,freshUsage));
            }
        }
        void Drain(Snapshot snap,bool manual,bool freshUsage){
            for(;;){
                bool maintenance=snap==null;
                try{
                    var cfg=Load();
                    // Publish our new readings before we start receiving peers.
                    foreach(var l in cfg.Links.OrderByDescending(x=>freshUsage && x.Sending)){
                        lock(gate){
                            DateTime then;
                            if(maintenance && !MaintenanceDue(l,DateTime.UtcNow)){
                                MailView shown;
                                if(l.Sending || !received.TryGetValue(l.Id,out shown) || shown.Items.Count==0 ||
                                    (due.TryGetValue(l.Id,out then) && then>DateTime.UtcNow))continue;
                            }
                            if(!maintenance && !l.Stopping && (l.State=="共有終了" ||
                                (!freshUsage && due.TryGetValue(l.Id,out then) && then>DateTime.UtcNow && (!manual || l.Sending))))continue;
                            if(l.Stopping && due.TryGetValue(l.Id,out then) && then>DateTime.UtcNow && then<DateTime.UtcNow.AddSeconds(65))continue;
                            due[l.Id]=DateTime.UtcNow.AddSeconds(l.Stopping?60:l.Sending?300:l.State=="許諾待ち"?60:120);
                        }
                        try{SyncOne(l,snap);}catch{}
                    }
                }catch{}
                lock(gate){
                    if(requested==null){active=null;return;}
                    snap=requested;requested=null;freshUsage=true;
                    next=DateTime.UtcNow.AddSeconds(20);
                }
            }
        }
    }
}
