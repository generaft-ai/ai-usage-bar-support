using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace UsageSessions
{
    // Isolated, synthetic store. Do not open WebView or load the desktop history.
    internal static class DuetStoreTests
    {
        static int checks;
        static void Check(bool condition,string label){
            if(!condition)throw new Exception("DuetStore: "+label);
            checks++;
        }
        static void Reject(Action action,string label){
            try{action();}
            catch(IOException){checks++;return;}
            catch(UnauthorizedAccessException){checks++;return;}
            catch(InvalidOperationException){checks++;return;}
            catch(ArgumentOutOfRangeException){checks++;return;}
            throw new Exception("DuetStore accepted "+label);
        }
        static string When(DateTime utc){
            var t=utc.ToLocalTime();
            return "日月火水木金土"[(int)t.DayOfWeek]+"曜 "+t.ToString("HH:mm",CultureInfo.InvariantCulture);
        }
        static DuetCredits Sample(int n,DateTime time){
            return new DuetCredits{Seen=time,Reset=When(time.AddDays(3)),DayReset=When(time.AddHours(20)),
                Used=n+0.25m,Limit=500+n,DayUsed=n+0.75m,DayLimit=75+n};
        }
        static PersonalEntry Account(int slot){
            return new PersonalEntry{Provider="Claude Code",Slot=slot,Kind="login",Profile=slot.ToString("x32"),
                Identity=DuetStore.Hash("Claude test "+slot)};
        }
        static string Bind(int n){return DuetStore.Bind(n,Account(n));}
        static string Principal(int n){return DuetStore.Hash("Duet test "+n);}
        static string SlotFile(DuetStore s,int n){
            return Path.Combine(s.Root,"slot"+n.ToString("00",CultureInfo.InvariantCulture)+".bin");
        }
        static DuetCell Cell(DuetStore s,int n,DateTime now){
            return s.View(Bind,now).Single(c=>c.Slot==n);
        }
        static void Gone(string dir){
            Check(SpinWait.SpinUntil(()=>!Directory.Exists(dir),6000),"private directory cleanup");
        }
        static void Bindings(){
            Reject(()=>DuetStore.Bind(0,null),"slot zero");
            Reject(()=>DuetStore.Bind(11,null),"slot eleven");
            Reject(()=>DuetStore.Bind(2,Account(1)),"different slot");
            var account=Account(1);
            account.Provider="Codex";
            Reject(()=>DuetStore.Bind(1,account),"different provider");
            Check(DuetStore.Bind(1,null)!=DuetStore.Bind(2,null) && Bind(1)!=DuetStore.Bind(1,null),"independent identities");
            account=Account(2);
            account.Name="renamed";
            Check(DuetStore.Bind(2,account)==Bind(2),"display name is not an identity");
            account.Identity=Principal(1);
            Check(DuetStore.Bind(2,account)!=Bind(2),"identity changed");
            account=Account(2);account.Profile=Account(3).Profile;
            Check(DuetStore.Bind(2,account)!=Bind(2),"profile changed");
        }
        static void Fill(DuetStore s,DateTime stamp){
            Check(!s.Failed && s.Rows.Count==0,"starts empty");
            Reject(()=>s.New(0,Bind(1)),"invalid slot");
            Reject(()=>s.New(1,"bad"),"invalid binding");
            var dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=1;i<=10;i++){
                var next=s.New(i,Bind(i));
                string dir=s.Find(next),web=s.Browser(next);
                Check(Path.GetDirectoryName(dir)==s.Root && Path.GetDirectoryName(web)==dir && dirs.Add(dir),"separate home");
                Check(Directory.GetAccessControl(dir).AreAccessRulesProtected,"private directory security");
                Directory.CreateDirectory(web);
                File.WriteAllText(Path.Combine(web,"test.txt"),"synthetic");
                Check(s.Get(i)==null,"staged home is not live");
                s.Save(next,Sample(i,stamp),Principal(i));
                Check(s.Get(i)==next && !next.Previous && next.Last.WebProfile && !next.Last.Previous,"live sample");
                var entry=File.ReadAllBytes(SlotFile(s,i));
                string plain=Desk.Unseal(entry);
                Check(plain.Contains(next.Id) && plain.Contains(Bind(i)) && plain.Contains(Principal(i)) &&
                    !Encoding.UTF8.GetString(entry).Contains(next.Id) && !Encoding.Unicode.GetString(entry).Contains(Bind(i)),
                    "protected slot record");
                var sample=File.ReadAllBytes(Path.Combine(dir,"sample.bin"));
                Check(Desk.Unseal(sample).StartsWith(next.Id+"\n",StringComparison.Ordinal) &&
                    !Encoding.UTF8.GetString(sample).Contains(next.Id),"protected sample with owner");
                s.Discard(next);
                Check(!next.Retired && Directory.Exists(dir),"active owner survives discard");
            }
            Check(s.Rows.Count==10 && s.View(Bind,DateTime.UtcNow).Count==10,"ten slots");
        }
        static void Reload(DuetStore s,DateTime stamp){
            DateTime now=DateTime.UtcNow;
            var loaded=new DuetStore(s.Root);
            Check(!loaded.Failed && loaded.Rows.Count==10,"restored ten links");
            for(int i=1;i<=10;i++){
                var cell=Cell(loaded,i,now);
                Check(cell.Linked && cell.Value!=null && cell.Value.Previous && cell.Value.WebProfile &&
                    DuetHistory.Same(cell.Value,Sample(i,stamp)) && cell.Value.Seen==stamp,"own previous sample");
                Check(loaded.Get(i).Id==s.Get(i).Id && loaded.Get(i).Principal==Principal(i) &&
                    loaded.Browser(loaded.Get(i))==s.Browser(s.Get(i)),"same owner after restart");
            }
            var changed=loaded.View(n=>n==4?DuetStore.Bind(n,null):Bind(n),now);
            Check(changed.Single(c=>c.Slot==4).Value==null && changed.Single(c=>c.Slot==4).Status=="再連携" &&
                changed.Where(c=>c.Slot!=4).All(c=>c.Value!=null),"one rebound slot, no crossover");
            Check(loaded.View(n=>Bind(11-n),now).All(c=>c.Value==null),"all bindings swapped");
            Check(s.View(Bind,stamp.AddMinutes(11)).All(c=>c.Value!=null && c.Value.Previous),"aged live observations labelled previous");
            Check(s.View(Bind,stamp.AddHours(12)).All(c=>c.Value==null),"cache expires after twelve hours");
            var one=s.Get(1);
            var before=one.Last;
            s.Observe(one,Sample(21,stamp.AddHours(-13)));
            Check(one.Last==before,"expired observation ignored");
            var reset=Sample(21,stamp);reset.DayReset=When(stamp.AddHours(1));
            s.Observe(one,reset);
            Check(Cell(s,1,stamp.AddHours(2)).Value==null,"daily reset ends cache before twelve hours");
            s.Observe(one,before);
        }
        static void Stage(DuetStore s,DateTime stamp){
            var old=s.Get(3);
            string oldDir=s.Find(old),pointer=SlotFile(s,3);
            byte[] prior=File.ReadAllBytes(pointer);
            var next=s.New(3,Bind(3));
            var nextDir=s.Find(next);
            Reject(()=>s.Save(next,Sample(20,stamp),Principal(1)),"duplicate principal");
            Reject(()=>s.Save(next,Sample(20,stamp),"bad"),"invalid principal");
            Reject(()=>s.Save(next,Sample(20,stamp.AddHours(-13)),Principal(3)),"expired replacement");
            Reject(()=>s.Save(old,Sample(20,stamp),Principal(3)),"same object replaced in place");
            using(var locked=new FileStream(pointer,FileMode.Open,FileAccess.Read,FileShare.Read))
                Reject(()=>s.Save(next,Sample(20,stamp),Principal(3)),"locked slot file");
            Check(File.ReadAllBytes(pointer).SequenceEqual(prior) && s.Get(3)==old && !old.Retired &&
                new DuetStore(s.Root).Get(3).Id==old.Id && !Directory.EnumerateFiles(s.Root,"*.tmp").Any(),"atomic rollback");
            s.Discard(next);Gone(nextDir);
            Check(next.Retired && Directory.Exists(oldDir) && s.Get(3)==old,"cancel preserves prior connection");
            Reject(()=>s.Save(next,Sample(20,stamp),Principal(3)),"retired login completion");
            Reject(()=>s.Browser(next),"retired browser");
            var fresh=s.New(3,Bind(3));
            s.Save(fresh,Sample(20,stamp),Principal(3));
            Gone(oldDir);
            s.Observe(old,Sample(25,stamp));
            Reject(()=>s.Remove(old),"stale unlink");
            var current=new DuetStore(s.Root);
            Check(old.Retired && s.Get(3)==fresh && current.Get(3).Id==fresh.Id &&
                DuetHistory.Same(current.Get(3).Last,Sample(20,stamp)),"retired observer cannot update new owner");
        }
        static void Corruption(DuetStore s,DateTime stamp){
            string dir=s.Find(s.Get(7)),other=s.Find(s.Get(8));
            string sample=Path.Combine(dir,"sample.bin");
            var saved=File.ReadAllBytes(sample);
            try{
                File.WriteAllBytes(sample,File.ReadAllBytes(Path.Combine(other,"sample.bin")));
                var moved=new DuetStore(s.Root);
                Check(!moved.Failed && moved.Get(7).Last==null && moved.Get(8).Last!=null,"misplaced sample not used");
                File.WriteAllBytes(sample,new byte[]{1,2,3});
                Check(new DuetStore(s.Root).Get(7).Last==null,"corrupt sample ignored");
                var stale=DuetHistory.Encode(Sample(7,stamp.AddHours(-13)));
                File.WriteAllBytes(sample,Desk.Seal(s.Get(7).Id+"\n"+Convert.ToBase64String(stale)));
                Check(new DuetStore(s.Root).Get(7).Last==null,"expired cache rejected on load");
            }finally{File.WriteAllBytes(sample,saved);}
            var bad=new DuetLink{Slot=8,Id=s.Get(7).Id};
            Reject(()=>s.Find(bad),"marker belongs to another slot");
            bad.Id="..";
            Reject(()=>s.Find(bad),"invalid directory identifier");
            string marker=Path.Combine(dir,"duet-owner.bin");
            var original=File.ReadAllBytes(marker);
            try{
                File.WriteAllBytes(marker,File.ReadAllBytes(Path.Combine(other,"duet-owner.bin")));
                Reject(()=>s.Find(s.Get(7)),"changed owner");
                var failed=new DuetStore(s.Root);
                Check(failed.Failed && failed.Rows.Count==0,"owner mismatch fails closed");
                Reject(()=>failed.New(7,Bind(7)),"write after integrity failure");
                failed.CleanStaged();
                Check(File.Exists(Path.Combine(dir,"web","test.txt")),"invalid owner prevents cleanup");
            }finally{File.WriteAllBytes(marker,original);}
            string file=SlotFile(s,7);
            saved=File.ReadAllBytes(file);
            try{
                File.WriteAllBytes(file,File.ReadAllBytes(SlotFile(s,8)));
                Check(new DuetStore(s.Root).Failed,"wrong slot metadata");
                File.WriteAllBytes(file,new byte[]{1,2,3});
                Check(new DuetStore(s.Root).Failed,"corrupt slot metadata");
            }finally{File.WriteAllBytes(file,saved);}
            Check(new DuetStore(s.Root).Rows.Count==10,"restored originals");
        }
        static void Cleanup(DuetStore s){
            string foreign=Path.Combine(s.Root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(foreign);
            string marker=Path.Combine(foreign,"duet-owner.bin");
            File.WriteAllBytes(marker,File.ReadAllBytes(Path.Combine(s.Find(s.Get(1)),"duet-owner.bin")));
            var staged=s.New(9,Bind(9));
            string orphan=s.Find(staged);
            var restarted=new DuetStore(s.Root);
            restarted.CleanStaged();
            Gone(orphan);
            Check(File.Exists(marker) && restarted.Rows.Values.All(x=>Directory.Exists(restarted.Find(x))),
                "only orphan with own valid marker is removed");
            File.Delete(marker);Directory.Delete(foreign,false);
            var link=s.Get(10);
            string home=s.Find(link);
            s.Remove(link);Gone(home);
            Check(link.Retired && s.Get(10)==null && !File.Exists(SlotFile(s,10)) && new DuetStore(s.Root).Rows.Count==9,
                "unlink one of ten");
            Reject(()=>s.Remove(link),"second unlink");
            string[] dirs=s.Rows.Values.Select(s.Find).ToArray();
            foreach(var item in s.Rows.Values.ToArray())s.Remove(item);
            foreach(var d in dirs)Gone(d);
            Check(!Directory.EnumerateFileSystemEntries(s.Root).Any(),"no active or staged data left");
        }
        static void Main(){
            Bindings();
            string root=Path.Combine(Path.GetTempPath(),"Duet-test-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(root))throw new IOException();
            var store=new DuetStore(root);
            var stamp=DateTime.UtcNow.AddMinutes(-1);
            Fill(store,stamp);
            Reload(store,stamp);
            Stage(store,stamp);
            Corruption(store,stamp);
            Cleanup(store);
            Directory.Delete(root,false);
            Console.WriteLine("Duet profile store: "+checks+" offline checks passed.");
        }
    }
}
