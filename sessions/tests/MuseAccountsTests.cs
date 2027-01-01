using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace UsageSessions
{
    // All accounts, meter responses and profile directories are synthetic.
    // Exercise the real account queue without WebView2 or network requests.
    internal static class MuseAccountsTests
    {
        static int checks;
        static void Check(bool ok,string name){
            if(!ok)throw new Exception("Muse accounts: "+name);
            checks++;
        }
        static void Reject(Action action,string name){
            try{action();}
            catch(IOException){checks++;return;}
            catch(InvalidDataException){checks++;return;}
            catch(InvalidOperationException){checks++;return;}
            throw new Exception("Unexpected acceptance: "+name);
        }
        static void Until(Func<bool> ready,string name){
            Check(SpinWait.SpinUntil(ready,8000),name);
        }
        static readonly DateTime Epoch=DateTime.UtcNow;
        static Quota Sample(int slot,int round){
            return new Quota{Provider="Muse",Label="週間枠",Detail="Muse 公式 Web",Utc=DateTime.UtcNow,
                Remaining=slot+round,MuseTokens=(slot+round)+"万",ResetUtc=Epoch.AddHours(slot+round)};
        }
        static PersonalReading Initial(int slot,int round){
            return new PersonalReading{Provider="Muse",Slot=slot,Kind="login",Quotas={Sample(slot,round)}};
        }
        static void Timing(){
            var sample=Initial(3,0);
            var q=sample.Quotas.Single();
            var now=q.Utc;
            Check(PersonalBook.ObserveMuse(sample,null,now)==now.AddMinutes(4),"normal interval");
            var unavailable=new PersonalReading{Status=Allowance.Unavailable};
            Check(PersonalBook.ObserveMuse(unavailable,sample,now)==now.AddMinutes(2) &&
                unavailable.Quotas.Single().Detail.StartsWith("前回 "),"retry despite cached value");
            Check(sample.At(now.AddMinutes(29)).Quotas.Single().MuseTokens=="3万" &&
                !sample.At(now.AddMinutes(30)).Quotas.Any(),"bounded cache");
            var login=new PersonalReading{Status=Allowance.Login};
            Check(PersonalBook.ObserveMuse(login,sample,now)==now.AddMinutes(10) && !login.Quotas.Any(),"login expires immediately");
            q.ResetUtc=now.AddSeconds(10);
            Check(PersonalBook.ObserveMuse(sample,null,now)==q.ResetUtc && !sample.At(q.ResetUtc).Quotas.Any(),"refresh at reset");
            q.ResetUtc=DateTime.MinValue;
            Check(!sample.At(now).Quotas.Any(),"reject missing web reset");
        }
        static readonly List<PersonalEntry> created=new List<PersonalEntry>();
        static readonly Dictionary<string,int> folders=new Dictionary<string,int>();
        static PersonalEntry New(int slot,int round){
            var e=new PersonalEntry{Slot=slot,Provider="Muse",Name="Demo "+slot};
            var run=new ProfileRun(e,true);
            created.Add(e);
            string path=run.MuseFolder;
            Check(Path.GetDirectoryName(path)==run.Home && Directory.Exists(path) &&
                new ProfileRun(e.Copy(),false).MuseFolder==path,"dedicated profile "+slot);
            folders.Add(path,slot);
            e.Initial=Initial(slot,round);
            return e;
        }
        static readonly ManualResetEventSlim resume=new ManualResetEventSlim(false);
        static int callbacks,active,peak,round;
        static Quota Read(string path,out string status){
            int slot;
            lock(folders){
                slot=folders[path];
                peak=Math.Max(peak,Interlocked.Increment(ref active));
            }
            try{
                int generation=round;
                if(!resume.Wait(15000))throw new IOException("test timeout");
                status="sample";
                if(generation==40 && slot==4){status=Allowance.Unavailable;return null;}
                if(generation==40 && slot==5){status=Allowance.Login;return null;}
                return Sample(slot,generation);
            }finally{Interlocked.Decrement(ref active);}
        }
        static void Changed(){Interlocked.Increment(ref callbacks);}
        static PersonalReading At(PersonalBook book,int slot){
            return book.View(DateTime.UtcNow).Single(x=>x.Provider=="Muse" && x.Slot==slot);
        }
        static void Expect(PersonalBook book,int slot,int generation){
            var q=At(book,slot).Quotas.Single();
            Check(q.Remaining==slot+generation && q.MuseTokens==(slot+generation)+"万" &&
                q.ResetUtc==Epoch.AddHours(slot+generation) && q.ResetUtc.Kind==DateTimeKind.Utc,"independent balance and reset "+slot);
        }
        static void Exercise(string root){
            Check(!Feeds.Sources.Contains("Muse") && Feeds.QuotaSources.Contains("Muse"),"meter only");
            foreach(int invalid in new[]{0,1,11})
                Reject(()=>new ProfileRun(new PersonalEntry{Provider="Muse",Slot=invalid},true),"invalid slot");
            var file=Path.Combine(root,"accounts.bin");
            var book=new PersonalBook(file,Read);
            for(int slot=2;slot<=10;slot++){
                var e=New(slot,0);
                book.Save(e,false);
                e.Initial.Quotas.Clear();
                Expect(book,slot,0);
            }
            var wrong=book.Get(2,"Muse");wrong.Slot=3;
            Reject(()=>book.Save(wrong,false),"owner slot mismatch");
            Check(!ProfileRun.Remove(wrong),"cross-slot deletion");
            wrong=book.Get(2,"Muse");wrong.Provider="Grok";
            Reject(()=>new ProfileRun(wrong,false),"owner provider mismatch");
            wrong=New(2,10);wrong.Initial=Initial(3,10);
            Reject(()=>book.Save(wrong,false),"wrong initial slot");
            wrong.Initial=Initial(2,10);wrong.Initial.Quotas[0].ResetUtc=DateTime.MinValue;
            Reject(()=>book.Save(wrong,false),"missing timestamp");
            wrong.Initial=null;
            Reject(()=>book.Save(wrong,false),"replacement without a reading");
            Expect(book,2,0);
            Check(!Desk.Unseal(File.ReadAllBytes(file)).Contains("MuseTokens"),"readings not persisted");
            book=new PersonalBook(file,Read);
            Check(!book.Failed && book.View(DateTime.UtcNow).Count==9 &&
                book.View(DateTime.UtcNow).All(r=>!r.Quotas.Any()),"restart without borrowed data");
            var feed=Path.Combine(root,"synthetic.json");
            File.WriteAllText(feed,"{\"provider\":\"Kimi\",\"updatedAt\":\""+Epoch.ToString("o")+
                "\",\"quotas\":[{\"label\":\"Sample\",\"remaining\":12}]}");
            var other=new PersonalEntry{Provider="Kimi",Name="Demo 2",Slot=2,Kind="json",Path=feed};
            book.Save(other,false);
            round=20;
            book.Poll(false,Changed);
            Until(()=>Volatile.Read(ref active)==2 && Volatile.Read(ref callbacks)>=1,"other service advances while two reads wait");
            Check(book.View(DateTime.UtcNow).Single(x=>x.Provider=="Kimi").Quotas.Single().Remaining==12,"reserved worker");
            resume.Set();
            Until(()=>Volatile.Read(ref callbacks)==10,"all batches drained");
            Check(peak==2,"bounded Muse workers");
            book.Save(other,true);
            for(int slot=2;slot<=10;slot++)Expect(book,slot,20);
            var stamp=At(book,4).Quotas.Single().Utc;
            round=40;
            book.Poll(true,Changed);
            Until(()=>Volatile.Read(ref callbacks)==19,"second poll");
            var held=At(book,4).Quotas.Single();
            Check(held.Detail.StartsWith("前回 ") && held.Utc==stamp,"temporary failure retains original timestamp");
            Expect(book,4,20);
            Check(At(book,5).Status==Allowance.Login && !At(book,5).Quotas.Any(),"one expired login clears only its cell");
            for(int slot=6;slot<=10;slot++)Expect(book,slot,40);
            var replacement=New(2,60);
            resume.Reset();
            round=50;
            book.Poll(true,Changed);
            Until(()=>Volatile.Read(ref active)==2,"two pending");
            book.Save(replacement,false);
            book.Save(book.Get(3,"Muse"),true);
            resume.Set();
            Until(()=>Volatile.Read(ref callbacks)==28,"pending responses received");
            Check(book.Get(3,"Muse")==null && !book.View(DateTime.UtcNow).Any(x=>x.Slot==3),"late read cannot restore deleted profile");
            Expect(book,2,60);
            for(int slot=4;slot<=10;slot++)Expect(book,slot,50);
            Check(ProfileRun.Abandoned().Count()==3,"discarded, replaced and removed profiles marked");
            var restored=new PersonalBook(file,Read);
            Check(!restored.Failed && restored.Get(2,"Muse").Profile==replacement.Profile && restored.Get(3,"Muse")==null,"replacement survived restart");
        }
        public static void Main(){
            var root=Path.Combine(Path.GetTempPath(),"Sessions-accounts-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(root) || File.Exists(root))throw new IOException();
            ProfileRun.Root=Path.Combine(root,"Profiles");
            Directory.CreateDirectory(root);
            try{
                Timing();Exercise(root);
                Console.WriteLine("Muse additional accounts: "+checks+" offline checks passed.");
            }finally{
                resume.Set();
                foreach(var e in created)ProfileRun.Remove(e);
                File.Delete(Path.Combine(root,"accounts.bin"));
                File.Delete(Path.Combine(root,"synthetic.json"));
                if(Directory.Exists(ProfileRun.Root))Directory.Delete(ProfileRun.Root);
                Directory.Delete(root);
            }
        }
    }
}
