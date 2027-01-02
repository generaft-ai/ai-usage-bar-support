using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // Local account (service, slot) and shared member are distinct identities.
    // 01 uses profile logins or the two explicit work-AI meter sources.
    internal sealed class PersonalLimit
    {
        public string Label {get;set;}
        public double Remaining {get;set;}
        public long ResetTicks {get;set;}
        [ScriptIgnore] public DateTime ResetUtc {
            get{return new DateTime(ResetTicks,DateTimeKind.Utc);}
            set{ResetTicks=value==DateTime.MinValue?0:value.ToUniversalTime().Ticks;}
        }
    }
    internal sealed class PersonalEntry
    {
        public int Slot {get;set;}
        public string Provider {get;set;}
        public string Name {get;set;}
        public string Kind {get;set;}
        public string Path {get;set;}
        public string Key {get;set;}
        public string Profile {get;set;}
        public string Identity {get;set;}
        internal bool MuseLogin {get{return Provider=="Muse" && Kind=="login";}}
        [ScriptIgnore] internal PersonalReading Initial;
        public long Seen {get;set;}
        public List<PersonalLimit> Manual {get;set;}
        internal PersonalEntry Copy(){
            var e=(PersonalEntry)MemberwiseClone();
            if(Manual!=null)e.Manual=Manual.Select(x=>new PersonalLimit{Label=x.Label,Remaining=x.Remaining,ResetTicks=x.ResetTicks}).ToList();
            return e;
        }
    }
    // Never put a credential or a profile path on the home screen or in a Snapshot.
    internal sealed class PersonalReading
    {
        internal int Slot;
        internal string Name,Provider,Status,Kind;
        internal List<Quota> Quotas=new List<Quota>();
        internal PersonalReading At(DateTime now){
            var copy=(PersonalReading)MemberwiseClone();
            copy.Quotas=Quotas.Where(q=>q.Utc<=now.AddMinutes(2) && q.Fresh(now) &&
                (Kind!="claude" || q.Utc>=now.AddMinutes(-16)) && (Kind!="sakana" || q.Utc>=now.AddSeconds(-110))
                && (Kind!="login" || (Provider=="Muse"?ProfileRun.MuseReading(q,now):q.Utc>=now.AddMinutes(-15))))
                .Select(q=>new Quota{Provider=q.Provider,Label=q.Label,Detail=q.Detail,Remaining=q.Remaining,Utc=q.Utc,
                    ResetUtc=q.ResetUtc,WeeklyOnly=q.WeeklyOnly,MuseTokens=q.MuseTokens,MuseResetDate=q.MuseResetDate,
                    GrokResetClock=q.GrokResetClock,SakanaAwaitingStart=q.SakanaAwaitingStart,LocalPlan=q.LocalPlan}).ToList();
            if(Quotas.Count!=0 && copy.Quotas.Count==0)copy.Status="期限切れ";
            return copy;
        }
        internal static PersonalReading Read(PersonalEntry e,DateTime now,bool pending=false,ProfileRun.ReadMuse readMuse=null,ProfileRun.ReadLimits readLimits=null){
            var r=new PersonalReading{Slot=e.Slot,Name=e.Name,Provider=e.Provider,Kind=e.Kind,Status="確認中"};
            if(e.Kind=="manual"){
                foreach(var f in e.Manual){
                    var q=new Quota{Provider=e.Provider,Label=f.Label,Remaining=f.Remaining,Detail="手動入力",
                        Utc=new DateTime(e.Seen,DateTimeKind.Utc),ResetUtc=f.ResetUtc};
                    if(q.Fresh(now) && q.Utc<=now)r.Quotas.Add(q);
                }
                r.Status=r.Quotas.Count>0?"手入力":"期限切れ";
            }else if(!pending){
                try{
                    if(e.Kind=="login")return new ProfileRun(e,false).Fetch(readMuse,readLimits);
                    if(e.Kind=="sakana"){
                        string msg;
                        r.Quotas=SakanaUsage.Fetch(e.Key,out msg);
                        r.Status=r.Quotas.Count==0?"API の残量を確認できません":"Sakana API";
                    }else r.Quotas=ProfileSource.Read(e.Provider,e.Kind,e.Path,out r.Status);
                }catch{r.Status=e.MuseLogin?Allowance.Login:"取得元を確認してください";}
            }
            return r;
        }
    }
    internal sealed class PersonalBook
    {
        const string Prefix="Sessions.OwnAccounts.v1\n";
        const int Limit=1048576;
        internal const int Max=10;
        const int MaxEntries=(Max-1)*33+8; // Keep space for both work services in all 10 rows.
        static JavaScriptSerializer Codec(){return new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=10};}
        readonly string file;
        readonly ProfileRun.ReadMuse readMuse;
        readonly ProfileRun.ReadLimits readLimits;
        readonly object gate=new object();
        List<PersonalEntry> items=new List<PersonalEntry>();
        readonly Dictionary<PersonalEntry,PersonalReading> latest=new Dictionary<PersonalEntry,PersonalReading>();
        readonly Dictionary<PersonalEntry,DateTime> due=new Dictionary<PersonalEntry,DateTime>();
        readonly HashSet<PersonalEntry> pending=new HashSet<PersonalEntry>();
        internal bool Failed {get;private set;}
        internal PersonalBook():this(Path.Combine(Feeds.Root,"personal-usage-v1.bin")){}
        internal PersonalBook(string location,ProfileRun.ReadMuse readMuse=null,ProfileRun.ReadLimits readLimits=null){
            file=location;
            this.readMuse=readMuse;this.readLimits=readLimits;
            try{
                var f=new FileInfo(file);
                if(!f.Exists)return;
                if(f.Length<1 || f.Length>Limit*2 || ((f.Attributes|f.Directory.Attributes)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException();
                string raw=Desk.Unseal(File.ReadAllBytes(file));
                if(!raw.StartsWith(Prefix,StringComparison.Ordinal))throw new FormatException();
                var rows=Codec().Deserialize<List<PersonalEntry>>(raw.Substring(Prefix.Length));
                if(rows==null || rows.Count>MaxEntries)throw new FormatException();
                foreach(var entry in rows){
                    Validate(entry,false);
                    if(Find(entry.Slot,entry.Provider)!=null)throw new FormatException();
                    items.Add(entry);
                }
            }catch{items.Clear();Failed=true;}
        }
        static bool Same(string a,string b){return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        PersonalEntry Find(int slot,string provider){return items.FirstOrDefault(e=>e.Slot==slot && Same(e.Provider,provider));}
        internal PersonalEntry Get(int slot,string provider){
            lock(gate){var e=Find(slot,provider);return e==null?null:e.Copy();}
        }
        internal string RowName(int slot){
            lock(gate){var e=items.FirstOrDefault(x=>x.Slot==slot);return e==null?"":e.Name??"";}
        }
        static bool Clean(string s,int max){
            return s!=null && s.Length<=max && s.All(c=>!Char.IsControl(c) && Char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format);
        }
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static void Validate(PersonalEntry e,bool editing){
            Require(e!=null && (e.Slot>=2 || (e.Slot==1 && (e.Kind=="login" || (WorkAi.Known(e.Provider) && (e.Kind=="manual" || e.Kind=="json"))))) && e.Slot<=Max && Clean(e.Provider,30) && !String.IsNullOrWhiteSpace(e.Provider),"追加する AI と番号を確認してください。");
            Require(Clean(e.Name??"",14),"表示名は 14 文字以内にしてください。");
            switch(e.Kind){
                case "login":
                    Require(ProfileRun.Valid(e),"専用の接続を確認してください。");
                    Require(e.Initial==null || (e.Initial.Kind==e.Kind && e.Initial.Slot==e.Slot &&
                        e.Initial.Provider==e.Provider && e.Initial.Quotas!=null &&
                        e.Initial.Quotas.All(q=>q!=null && q.Provider==e.Provider)),"登録先と取得先が一致しません。");
                    break;
                case "manual":
                    Require(e.Manual!=null && e.Manual.Count>=1 && e.Manual.Count<=2,"残りの利用枠を入力してください。");
                    Require(e.Manual.Select(x=>x.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count()==e.Manual.Count,"同じ名前の利用枠は 1 つにしてください。");
                    foreach(var f in e.Manual){
                        Require(Clean(f.Label,24) && !String.IsNullOrWhiteSpace(f.Label) && f.Remaining>=0 && f.Remaining<=100,"枠の名前と残量（0～100％）を確認してください。");
                        if(editing && f.ResetUtc!=DateTime.MinValue)Require(f.ResetUtc>DateTime.UtcNow,"リセットは未来の時刻を選んでください。");
                    }
                    break;
                case "sakana":
                    Require(e.Provider=="Sakana" && SakanaLink.Valid(e.Key),"Sakana の残量照会用 API キーを確認してください。");
                    break;
                case "codex":case "claude":case "json":
                    Require(e.Kind=="json" || (e.Kind=="codex" && e.Provider=="Codex") || (e.Kind=="claude" && e.Provider=="Claude Code"),"この AI に対応する取得方法を選択してください。");
                    Require(Clean(e.Path,1024) && e.Path.Length>3 && Char.IsLetter(e.Path[0]) && e.Path[1]==':' &&
                        (e.Path[2]=='\\' || e.Path[2]=='/') && e.Path.LastIndexOf(':')==1,"この PC にある取得元を選んでください。");
                    break;
                default:throw new InvalidOperationException("取得方法を選んでください。");
            }
        }
        internal void Check(PersonalEntry e,bool remove){
            lock(gate){
                Require(!Failed,"アカウント設定を読み取れません。保存済みデータは変更していません。");
                var current=Find(e.Slot,e.Provider);
                if(remove){Require(current!=null,"削除する登録がありません。");return;}
                Validate(e,true);
                Require(current!=null || items.Count<MaxEntries,"登録できる件数に達しました。");
                var other=items.Where(x=>x!=current && Same(e.Provider,x.Provider));
                if(e.Kind=="login"){
                    ProfileRun.Locate(e);
                    if(e.MuseLogin && (e.Initial!=null || current==null || current.Profile!=e.Profile))
                        Require(e.Initial!=null && e.Initial.Quotas.Count==1 && ProfileRun.MuseReading(e.Initial.Quotas[0],DateTime.UtcNow),
                            "Muse の残量とリセット日時を確認できません。もう一度ログインしてください。");
                    Require(!items.Any(x=>x!=current && x.Profile==e.Profile),"別の番号に登録された接続です。");
                    Require(String.IsNullOrEmpty(e.Identity) || !other.Any(x=>x.Kind=="login" && x.Identity==e.Identity),"このアカウントは別の行で使用中です。");
                }else if(e.Kind=="sakana"){
                    Require(!other.Any(x=>x.Kind=="sakana" && x.Key==e.Key) && !SakanaLink.IsPrimary(e.Key),"登録済みのキーです。別のアカウントのキーを選んでください。");
                }else if(e.Kind!="manual"){
                    var path=Path.GetFullPath(e.Path).TrimEnd('\\');
                    Require(!other.Any(x=>x.Kind==e.Kind && Same(Path.GetFullPath(x.Path).TrimEnd('\\'),path)),"同じ取得元を別の行で使用しています。");
                    string error=ProfileSource.LocationError(e.Provider,e.Kind,e.Path);
                    Require(error=="",error);
                }
            }
        }
        internal void Save(PersonalEntry input,bool remove){
            lock(gate){
                Check(input,remove);
                var old=Find(input.Slot,input.Provider);
                var copy=items.Where(x=>x!=old).ToList();
                if(!remove){
                    var e=input.Copy();e.Name=(e.Name??"").Trim();
                    e.Seen=DateTime.UtcNow.Ticks;
                    if(old!=null && e.Kind=="manual" && old.Kind=="manual" && old.Name!=e.Name &&
                        old.Manual.Count==e.Manual.Count && e.Manual.Zip(old.Manual,(a,b)=>
                            a.Label==b.Label && a.Remaining==b.Remaining && a.ResetTicks==b.ResetTicks).All(s=>s))
                        e.Seen=old.Seen;
                    if(e.Kind!="manual")e.Manual=null;
                    if(e.Kind!="sakana")e.Key="";
                    if(e.Kind!="login"){e.Profile=null;e.Identity=null;}
                    if(e.Kind=="manual" || e.Kind=="sakana" || e.Kind=="login")e.Path="";
                    else e.Path=Path.GetFullPath(e.Path).TrimEnd('\\');
                    // Rename the row without changing other cells' observation times.
                    for(int i=0;i<copy.Count;i++){
                        if(copy[i].Slot!=e.Slot || copy[i].Name==e.Name)continue;
                        copy[i]=copy[i].Copy();copy[i].Name=e.Name;
                    }
                    copy.Add(e);
                }
                if(old!=null && old.Kind=="login" && (remove || old.Profile!=input.Profile)){
                    try{ProfileRun.Mark(old,true);}catch(DirectoryNotFoundException){}catch(FileNotFoundException){}
                    catch(IOException){if(Directory.Exists(Path.Combine(ProfileRun.Root,old.Profile)))throw;}
                }
                Desk.Write(file,Desk.Seal(Prefix+Codec().Serialize(copy)));
                if(!remove && input.Kind=="login")try{ProfileRun.Mark(input,false);}catch{}
                foreach(var x in items.Where(v=>!copy.Contains(v))){latest.Remove(x);due.Remove(x);}
                items=copy;
                Monitor.PulseAll(gate);
                if(!remove && input.Kind=="login" && input.Initial!=null){
                    var added=Find(input.Slot,input.Provider);
                    latest[added]=input.Initial.At(DateTime.UtcNow);latest[added].Name=added.Name;added.Initial=null;
                    due[added]=added.MuseLogin?ObserveMuse(latest[added],null,DateTime.UtcNow):
                        NextRead(latest[added],DateTime.UtcNow,input.Initial.Quotas.Count>0?300:60);
                }
            }
        }
        internal void RetryCleanup(){
            if(Failed)return;
            foreach(var e in ProfileRun.Abandoned())if(!items.Any(x=>x.Profile==e.Profile))ForgetLogin(e);
        }
        internal void ForgetLogin(PersonalEntry old){
            if(old==null || old.Kind!="login")return;
            ThreadPool.QueueUserWorkItem(delegate{
                for(int i=0;i<180;i++){
                    bool busy;
                    lock(gate){
                        if(items.Any(e=>e.Profile==old.Profile))return;
                        busy=pending.Any(e=>e.Profile==old.Profile);
                    }
                    if(!busy && ProfileRun.Remove(old))return;
                    Thread.Sleep(500);
                }
            });
        }
        // The open detail page reads one in-memory account. No network, no
        // profile lookup on disk, and no fallback to another row or the main AI.
        internal PersonalReading MuseView(int slot,DateTime now){
            lock(gate){
                var entry=Find(slot,"Muse");
                return entry==null || !entry.MuseLogin?null:Reading(entry,now);
            }
        }
        PersonalReading Reading(PersonalEntry entry,DateTime now){
            PersonalReading r;
            return latest.TryGetValue(entry,out r)?r.At(now):PersonalReading.Read(entry,now,true);
        }
        internal PersonalReading View(int slot,string service,DateTime now){
            lock(gate){
                var entry=Find(slot,service);
                return entry==null?null:Reading(entry,now);
            }
        }
        internal List<PersonalReading> View(DateTime now){
            lock(gate){
                var result=new List<PersonalReading>();
                foreach(var e in items)result.Add(Reading(e,now));
                return result;
            }
        }
        // A failed request can retain the preceding value of this exact profile
        // only. A sign-in request, unlink, replacement or reset invalidates it.
        internal static DateTime ObserveMuse(PersonalReading result,PersonalReading previous,DateTime now){
            bool live=result.Quotas.Count>0;
            bool login=result.Status==Allowance.Login;
            if(!live && previous!=null){
                result.Quotas=AutoQuota.Source.MusePrevious(previous.Quotas,result.Status,now);
                if(result.Quotas.Count!=0)result.Status="前回の値 ・ 公式 Web 再確認待ち";
            }
            var next=now.AddSeconds(live?240:login?600:120);
            if(result.Quotas.Count>0 && result.Quotas[0].ResetUtc<next)next=result.Quotas[0].ResetUtc;
            return next;
        }
        // The normal interval is an upper bound. Recheck at the first
        // reported reset even if another bucket still has time left.
        internal static DateTime NextRead(PersonalReading r,DateTime now,int seconds){
            var next=now.AddSeconds(seconds);
            foreach(var q in r.Quotas)
                if(q.ResetUtc!=DateTime.MinValue && q.ResetUtc<next)next=q.ResetUtc;
            return next<now.AddSeconds(10)?now.AddSeconds(10):next;
        }
        // Independent bounded workers. Completion is accepted only for the same
        // saved entry. Removing or replacing a source invalidates an in-flight read.
        // Only these two file inputs can contribute an asynchronous shareable
        // reading. Manual entries are immediate, other slots are private.
        static bool WorkFile(PersonalEntry e){
            return e.Slot==1 && e.Kind=="json" && WorkAi.Known(e.Provider);
        }
        int workRequest;
        internal bool WaitForWorkFiles(int milliseconds){
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            lock(gate){
                while(items.Any(e=>WorkFile(e) && !latest.ContainsKey(e))){
                    long remaining=milliseconds-elapsed.ElapsedMilliseconds;
                    if(remaining<=0)return false;
                    Monitor.Wait(gate,(int)remaining);
                }
                return true;
            }
        }
        internal void Poll(bool force,Action changed,bool freshWork=false){
            if(freshWork){
                // Never publish the previous sample as the result of a timed-out
                // read. The worker notifies WaitForWorkFiles even on read failure.
                lock(gate){
                    workRequest++;
                    foreach(var e in items.Where(WorkFile))latest.Remove(e);
                }
            }
            Poll(force,changed,!freshWork && UsageSchedule.Continuous?null:new HashSet<PersonalEntry>());
        }
        // Drain the bounded worker queue once. A slow account must not start a
        // second round for an earlier account whose short retry delay elapsed.
        void Poll(bool force,Action changed,HashSet<PersonalEntry> seen){
            lock(gate){
                var now=DateTime.UtcNow;
                if(force)due.Clear();
                foreach(var e in items.OrderByDescending(x=>seen!=null && WorkFile(x))
                    .ThenBy(x=>due.ContainsKey(x)?due[x]:DateTime.MinValue)){
                    if(pending.Count>=3)return;
                    if(e.Kind=="manual" || pending.Contains(e) || (e.Kind=="login" && pending.Any(v=>v.Profile==e.Profile)))continue;
                    // Leave a worker for other services even if all Muse slots
                    // become due at once after startup or a manual refresh.
                    if(e.MuseLogin && pending.Count(v=>v.MuseLogin)>=2)continue;
                    DateTime next;
                    if(!force && due.TryGetValue(e,out next) && next>now && next<now.AddMinutes(15))continue;
                    if(seen!=null && !seen.Add(e))continue;
                    pending.Add(e);
                    int request=workRequest;
                    ThreadPool.QueueUserWorkItem(delegate{
                        var result=PersonalReading.Read(e,DateTime.UtcNow,false,readMuse,readLimits);
                        lock(gate){
                            pending.Remove(e);
                            if(WorkFile(e) && request!=workRequest){
                                // An overlapping refresh needs a read that began after it.
                                if(seen!=null)seen.Remove(e);
                            }else if(items.Contains(e)){
                                if(e.MuseLogin){
                                    PersonalReading previous;
                                    latest.TryGetValue(e,out previous);
                                    due[e]=ObserveMuse(result,previous,DateTime.UtcNow);
                                }else due[e]=NextRead(result,DateTime.UtcNow,e.Kind=="login"?(result.Quotas.Count>0?300:180):
                                    e.Kind=="sakana"?(result.Quotas.Count>0?60:180):e.Kind=="json"?10:30);
                                latest[e]=result;
                            }
                            if(WorkFile(e))Monitor.PulseAll(gate);
                        }
                        if(changed!=null)changed();
                        Poll(false,changed,seen);
                    });
                }
            }
        }
    }
}
