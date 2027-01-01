using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace UsageSessions
{
    // All service replies are synthetic. Use --timed for two normal polls five
    // minutes apart, with the same 10 second heartbeat as the tray. No login,
    // CLI process, web request, production registration or clock change.
    internal static class AccountRefreshTests
    {
        static readonly DateTime First=DateTime.UtcNow.Date.AddHours(DateTime.UtcNow.Hour).AddHours(2);
        static readonly Dictionary<string,int> homes=new Dictionary<string,int>();
        static readonly Dictionary<string,int> browsers=new Dictionary<string,int>();
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static volatile int phase;
        static int calls,webCalls;
        static string Json(object x){return new JavaScriptSerializer().Serialize(x);}
        static string Stamp(DateTime t){return t.ToString("yyyy-MM-ddTHH:mm:ssZ",Inv);}
        static long Unix(DateTime t){return (t.Ticks-621355968000000000L)/TimeSpan.TicksPerSecond;}
        static int Index(PersonalEntry e){return Array.IndexOf(Feeds.Sources,e.Provider)*10+e.Slot;}
        static string Owner(int i){return "fixture-"+i+"@example.invalid";}
        static void Check(bool ok,string message){if(!ok)throw new Exception("Account refresh: "+message);}
        static DateTime Reset(int i,int pass){return First.AddMinutes(i+pass*67);}
        static List<Quota> Service(ProfileRun run,out string status){
            status="fixture";
            // Use the profile's actual path as the key, not the requested slot.
            int i=homes[run.Home],step=phase;
            if(i!=Index(run.Entry) || run.Env["HOME"]!=run.Home)throw new InvalidDataException();
            if(!run.Login)Interlocked.Increment(ref calls);
            run.Identify(Owner(i));
            int used=i+step*10;
            DateTime now=DateTime.UtcNow,reset=Reset(i,step),week=reset.AddDays(2);
            switch(run.Entry.Provider){
                case "Codex": return CodexProfile.Parse(Feeds.Parse(Json(new{rateLimits=new{
                    primary=new{windowDurationMins=300,usedPercent=used,resetsAt=Unix(reset)},
                    secondary=new{windowDurationMins=10080,usedPercent=used+1,resetsAt=Unix(week)}}})),now);
                case "Claude Code": return Allowance.Parse(true,"Usage\nCurrent session\n██ "+used+
                    "% used\nResets "+reset.ToString("MMM d, HH:mm",Inv)+" (UTC)\nCurrent week (all models)\n██ "+
                    (used+1)+"% used\nResets "+week.ToString("MMM d, HH:mm",Inv)+" (UTC)");
                case "Grok": return GrokProfile.Parse(Json(new {status="ok",period="weekly",
                    usedPercent=used,resetsAt=Stamp(reset)}),now,out status);
                case "Kimi": return Kimi.Parse("Plan usage\n5h limit ███░ "+used+"% used  resets at "+Stamp(reset)+
                    "\nWeekly limit ░░██ "+(used+1)+"% used  resets at "+Stamp(week),now);
                case "Antigravity": return Antigravity.Parse(Json(new {status="success",num_turns=0,
                    command=new{name="usage",data=new{groups=new[]{new{name="Gemini models",buckets=new[]{
                        new{window="5h",remaining_fraction=(100-used)/100.0,reset_time=Stamp(reset)},
                        new{window="weekly",remaining_fraction=(99-used)/100.0,reset_time=Stamp(week)}}}}}}}),now);
                case "Sakana": return SakanaUsage.Parse(Json(new{billing_mode="subscription",window_seconds=18000,
                    window_usage=new{usage_percent=used,reset_at=Stamp(reset)},
                    weekly_usage=new{usage_percent=used+1,reset_at=Stamp(week)}}),now,out status);
                default:throw new InvalidDataException();
            }
        }
        static string When(DateTime utc){
            var t=utc.ToLocalTime();
            return t.ToString("H:mm",Inv)+"("+"日月火水木金土"[(int)t.DayOfWeek]+"曜日)にリセット";
        }
        static DuetCredits Credits(int n,int pass){
            int used=n+pass*10;
            return DuetCard.Parse(Json(new {duet=new[]{When(Reset(n,pass).AddDays(3)),"$"+used+" / $500 USD 使用済み",
                When(Reset(n,pass)),"$"+(used+1)+" / $75 USD 使用済み"}}),DateTime.UtcNow);
        }
        sealed class Browser : IDuetReader {
            internal bool MissingCredits;
            public string VerifiedPlan{get;private set;}
            public void Dispose(){}
            public string Failure{get{return "unverified";}}
            public Task<DuetCredits> Fetch(string path,string expected){
                int n=browsers[path];
                Interlocked.Increment(ref webCalls);
                VerifiedPlan=DuetOwner.SameWeb(expected,Owner(10+n))?"Ultra":"";
                return Task.FromResult(VerifiedPlan!="" && !MissingCredits?Credits(n,phase):null);
            }
        }
        static void Inspect(PersonalBook book,DuetFeed feed,int pass,DateTime after){
            var rows=book.View(DateTime.UtcNow);
            Check(rows.Count==60,"missing rows");
            foreach(string ai in Feeds.Sources)
                for(int n=1;n<=10;n++){
                    var row=rows.Single(r=>r.Provider==ai && r.Slot==n);
                    int i=Array.IndexOf(Feeds.Sources,ai)*10+n;
                    Check(row.Quotas.Count==(ai=="Grok"?1:2),ai+" "+n+" window count, "+row.Status);
                    for(int j=0;j<row.Quotas.Count;j++){
                        var q=row.Quotas[j];
                        Check(q.Provider==ai && Math.Abs(q.Remaining-(100-i-pass*10-j))<0.001 &&
                            q.ResetUtc==Reset(i,pass).AddDays(2*j) && q.Utc>=after,ai+" "+n+" window "+j+" / "+q.Percent+" / "+q.ResetUtc);
                    }
                }
            var credits=feed.View();
            for(int n=1;n<=10;n++){
                var q=credits.Single(x=>x.Slot==n).Value;
                Check(q!=null && q.Seen>=after && !q.Previous && q.Used==n+pass*10 && q.DayUsed==q.Used+1 &&
                    DuetHistory.ResetAt(q.Reset,q.Seen)==Reset(n,pass).AddDays(3) &&
                    DuetHistory.ResetAt(q.DayReset,q.Seen)==Reset(n,pass),"Duet "+n);
            }
            Console.WriteLine("Pass {0}: {1} x 01-10, {2} windows and 20 Duet balances/resets verified at {3:HH:mm:ss} UTC",
                pass,String.Join(", ",Feeds.Sources),rows.Sum(x=>x.Quotas.Count),DateTime.UtcNow);
        }
        static void Cycle(PersonalBook book,DuetFeed feed,bool timed){
            int completed=0;
            Action changed=()=>Interlocked.Increment(ref completed);
            var start=DateTime.UtcNow;
            var until=start.AddSeconds(timed?355:50);
            var next=DateTime.MinValue;
            bool second=phase==1;
            int target=second?120:60;
            while(DateTime.UtcNow<until){
                if(DateTime.UtcNow>=next){
                    bool force=second && !timed && next==DateTime.MinValue;
                    next=DateTime.UtcNow.AddSeconds(10);
                    book.Poll(force,changed);
                    feed.Tick(force);
                }
                Application.DoEvents();
                if(Volatile.Read(ref completed)>=60 && webCalls>=target/6)break;
                Thread.Sleep(20);
            }
            Check(calls==target && webCalls==target/6 && completed==60,"independent, bounded polling "+calls+"/"+webCalls+"/"+completed);
            Inspect(book,feed,phase,start);
            Console.WriteLine("Elapsed {0:0.00}s, {1} quota requests and {2} Web reads total.",(DateTime.UtcNow-start).TotalSeconds,calls,webCalls);
        }
        static void GuardCases(PersonalBook book,DuetFeed feed){
            var now=DateTime.UtcNow;
            var r=book.View(3,"Codex",now);
            r.Quotas[0].ResetUtc=now.AddSeconds(16);
            Check(PersonalBook.NextRead(r,now,300)==now.AddSeconds(16),"wake at short reset");
            var login=book.Get(3,"Codex");
            var wrong=new ProfileRun(login,false).Fetch(null,delegate(ProfileRun p,out string status){
                status="fixture";p.Identify(Owner(4));return r.Quotas;
            });
            Check(wrong.Quotas.Count==0 && book.View(3,"Codex",now).Quotas.Count==2,"wrong identity rejected");
            var other=book.Get(9,"Kimi");
            other.Profile=login.Profile;
            Check(PersonalReading.Read(other,now,false,null,Service).Quotas.Count==0,"owner marker mismatch");
            // Simulate a Web account change while the CLI remains unchanged.
            var link=feed.Store.Get(4);
            browsers[feed.Store.Browser(link)]=5;
            feed.Request(4);
            var end=DateTime.UtcNow.AddSeconds(6);
            while(link.State!="unverified" && DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(20);}
            Check(link.State=="unverified" && feed.View().Single(v=>v.Slot==4).Value==null &&
                feed.View().Single(v=>v.Slot==5).Value.Used==15,"changed Web profile suppressed only for 04");
        }
        static void PrimaryPlan(string folder){
            string web=Path.Combine(folder,"MainWeb"),owner=Owner(11)+"\norg";
            var book=new PersonalBook(Path.Combine(folder,"primary.bin"),null,Service);
            var store=new DuetStore(web);
            var x=store.New(1,DuetStore.Bind(1,null));
            x.Cli=DuetStore.Hash(owner);
            string path=store.Browser(x);
            browsers.Add(path,1);
            store.Save(x,Credits(1,0),DuetStore.Hash(Owner(11)));
            int count=0,checks=0;
            bool change=false;
            Func<AccountData> read=()=>AccountData.Local("Claude Code",Activity.Period(DateTime.Now),new ReceiptCache());
            using(var feed=new DuetFeed(book,()=>count++,web,(n,e)=>change && ++checks==2?Owner(12)+"\norg":owner,
                ()=>new Browser{MissingCredits=true})){
                Action poll=()=>{
                    int prior=count;
                    feed.Tick(true);
                    var until=DateTime.UtcNow.AddSeconds(6);
                    while(prior==count && DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(20);}
                    Check(count==prior+1,"primary plan poll");
                };
                Check(read().AwaitWeb,"primary waiting");
                poll();Check(read().Plan=="Ultra" && read().FromWeb,"independent of credits");
                browsers[path]=2;poll();Check(read().Plan=="","different website account");
                browsers[path]=1;poll();Check(read().Plan=="Ultra","same identity again");
                change=true;poll();Check(read().Plan=="","CLI switched during refresh");
                feed.Store.Remove(feed.Store.Get(1));feed.View();
                Check(!read().AwaitWeb && read().Plan=="","detach clears badge");
            }
        }
        [STAThread]
        static int Main(string[] args){
            string old=ProfileRun.Root;
            string folder=Path.Combine(Path.GetTempPath(),"sessions-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try{
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                ProfileRun.Root=Path.Combine(folder,"Profiles");
                var path=Path.Combine(folder,"accounts.bin");
                var book=new PersonalBook(path,null,Service);
                foreach(string ai in Feeds.Sources)
                    for(int n=1;n<=10;n++){
                        var entry=new PersonalEntry{Provider=ai,Slot=n};
                        var p=new ProfileRun(entry,true);
                        homes.Add(p.Home,Index(entry));
                        entry.Initial=p.Fetch(null,Service);
                        Check(entry.Initial.Quotas.Count>0,"fixture "+ai+" "+n+" "+entry.Initial.Status);
                        book.Save(entry,false);
                    }
                book=new PersonalBook(path,null,Service);
                Check(!book.Failed && book.View(DateTime.UtcNow).Count==60,"reload");
                string web=Path.Combine(folder,"Duet");
                var store=new DuetStore(web);
                for(int n=1;n<=10;n++){
                    var x=store.New(n,DuetStore.Bind(n,book.Get(n,"Claude Code")));
                    x.Cli=DuetStore.Hash(Owner(10+n)+"\norg");
                    browsers.Add(store.Browser(x),n);
                    store.Save(x,Credits(n,0),DuetStore.Hash(Owner(10+n)));
                }
                // Half of the rows have a working CLI, the rest only Web.
                using(var feed=new DuetFeed(book,()=>{},web,(n,e)=>n%2==0?Owner(Index(e))+"\norg":"",()=>new Browser())){
                    Cycle(book,feed,false);
                    phase=1;
                    Cycle(book,feed,args.Contains("--timed"));
                    GuardCases(book,feed);
                    Check(AccountData.Local("Claude Code",Activity.Period(DateTime.Now),new ReceiptCache()).Plan=="",
                        "isolated 01-10 logins cannot populate primary plan");
                }
                PrimaryPlan(folder);
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{
                ProfileRun.Root=old;
                Directory.Delete(folder,true);
            }
        }
    }
}
