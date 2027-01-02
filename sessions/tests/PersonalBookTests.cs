using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace UsageSessions
{
    // Synthetic fixtures only. No default PersonalBook, Snapshot.Load, live
    // Sakana connection, mail, or share publishing in this test executable.
    internal static class PersonalBookTests
    {
        static int checks;
        static void Check(bool ok,string description){
            if(!ok)throw new Exception("PersonalBook: "+description);
            checks++;
        }
        static void Reject(Action action,string description){
            try{action();}
            catch(InvalidOperationException){checks++;return;}
            throw new Exception("Accepted invalid input: "+description);
        }
        static PersonalEntry Manual(int slot,string provider,double value){
            return new PersonalEntry{Slot=slot,Provider=provider,Kind="manual",Name="LOCAL_ONLY_"+slot,
                Key="UNUSED",Path="UNUSED",Manual=new List<PersonalLimit>{
                    new PersonalLimit{Label="5時間",Remaining=value},
                    new PersonalLimit{Label="週間",Remaining=100-value,ResetUtc=DateTime.UtcNow.AddDays(2)}
                }};
        }
        static void Matrix(string folder){
            string file=Path.Combine(folder,"accounts.bin");
            var book=new PersonalBook(file);
            Check(PersonalBook.Max==10 && Feeds.Sources.Length==6 && !book.Failed &&
                !book.View(DateTime.UtcNow).Any() && !File.Exists(file),"empty start");
            for(int slot=2;slot<=10;slot++){
                for(int i=0;i<6;i++){
                    var e=Manual(slot,Feeds.Sources[i],(slot-2)*6+i);
                    book.Save(e,false);
                    e.Manual[0].Remaining=999;
                }
            }
            var views=book.View(DateTime.UtcNow);
            Check(views.Count==54 && views.All(v=>v.Slot>=2 && v.Slot<=10 && v.Quotas.Count==2),"all 54 additional cells");
            for(int slot=2;slot<=10;slot++){
                for(int i=0;i<6;i++){
                    string provider=Feeds.Sources[i];
                    var r=views.Single(x=>x.Slot==slot && x.Provider==provider);
                    int value=(slot-2)*6+i;
                    Check(r.Name=="LOCAL_ONLY_"+slot && r.Quotas.All(q=>q.Provider==provider) &&
                        r.Quotas[0].Remaining==value && r.Quotas[1].Remaining==100-value,"independent cell "+slot+" "+provider);
                }
            }
            var cell=book.Get(2,"codex");
            Check(cell!=null && cell.Key=="" && cell.Path=="","strip inapplicable secrets and paths");
            cell.Manual.Clear();
            views[0].Quotas.Clear();
            Check(book.Get(2,"Codex").Manual.Count==2 && book.View(DateTime.UtcNow).All(x=>x.Quotas.Count==2),"detached input, getter and view");
            byte[] saved=File.ReadAllBytes(file);
            Check(!Encoding.UTF8.GetString(saved).Contains("LOCAL_ONLY") &&
                !Encoding.Unicode.GetString(saved).Contains("LOCAL_ONLY") && Desk.Unseal(saved).Contains("LOCAL_ONLY_10"),
                "private settings are sealed for the current Windows user");
            var restored=new PersonalBook(file);
            Check(!restored.Failed && restored.View(DateTime.UtcNow).Count==54 &&
                restored.Get(10,"Sakana").Manual[0].Remaining==53,"reopen with all cells");
            var other=restored.Get(10,"Claude Code");
            var rename=restored.Get(10,"Sakana");
            rename.Name="Home";
            restored.Save(rename,false);
            Check(restored.Get(10,"Sakana").Seen==rename.Seen,"a rename alone is not a new usage observation");
            var replacement=Manual(10,"Sakana",100);
            replacement.Name="  Office  ";
            restored.Save(replacement,false);
            var after=restored.Get(10,"Claude Code");
            Check(restored.RowName(10)=="Office" && after.Name=="Office" && restored.RowName(9)=="LOCAL_ONLY_9" &&
                after.Seen==other.Seen && after.Manual[0].Remaining==other.Manual[0].Remaining &&
                after.Manual[1].ResetTicks==other.Manual[1].ResetTicks &&
                restored.Get(10,"Sakana").Manual[0].Remaining==100,"rename and replace one cell");
            restored.Save(replacement,true);
            Reject(()=>restored.Save(replacement,true),"double delete");
            restored=new PersonalBook(file);
            Check(restored.Get(10,"Sakana")==null && restored.Get(9,"Sakana")!=null &&
                restored.Get(10,"Claude Code").Seen==other.Seen && restored.RowName(10)=="Office" &&
                restored.View(DateTime.UtcNow).Count==53,"delete one cell only");
            // The primary Snapshot is the sole input to the quota sharing selector.
            var primary=new Snapshot();
            primary.Quotas.Add(new Quota{Provider="Codex",Label="5時間",Utc=DateTime.UtcNow,Remaining=91});
            var link=new AutoLink{Providers=Feeds.Sources,Quotas=true,NamedWindows=true};
            var share=AccountData.Select(primary,link,new ReceiptCache());
            Check(share.Count==1 && share[0].Provider=="Codex" && share[0].Kind=="quota" &&
                share[0].Text.Contains("91%") && !share[0].Text.Contains("LOCAL_ONLY"),"only primary quota selected for sharing");
            primary.Quotas.Clear();
            Check(!AccountData.Select(primary,link,new ReceiptCache()).Any(),"no fallback to personal entries for sharing");
            saved[0]^=0x40;
            File.WriteAllBytes(file,saved);
            var broken=new PersonalBook(file);
            Check(broken.Failed && !broken.View(DateTime.UtcNow).Any(),"corrupt settings fail closed");
            Reject(()=>broken.Save(replacement,false),"saving over corrupt file");
            Check(File.ReadAllBytes(file).SequenceEqual(saved),"preserve damaged settings for recovery");
        }
        static void Validation(string folder){
            var book=new PersonalBook(Path.Combine(folder,"validation.bin"));
            Reject(()=>book.Check(Manual(1,"Kimi",0),false),"primary slot");
            Reject(()=>book.Check(Manual(11,"Kimi",0),false),"eleventh slot");
            Reject(()=>book.Check(Manual(2," ",0),false),"blank provider");
            Reject(()=>book.Check(Manual(2,"Kimi\n",0),false),"control in provider");
            foreach(double value in new[]{-0.1,100.1,Double.NaN,Double.PositiveInfinity})
                Reject(()=>book.Check(Manual(2,"Codex",value),false),"invalid remaining");
            var e=Manual(2,"Kimi",30);
            e.Name="invisible\u202e";
            Reject(()=>book.Check(e,false),"directional control");
            e.Name="123456789012345";
            Reject(()=>book.Check(e,false),"long display name");
            e.Name="";
            e.Manual[1].Label=e.Manual[0].Label;
            Reject(()=>book.Check(e,false),"duplicate manual windows");
            e.Manual[1].Label="週間";
            e.Manual[1].ResetUtc=DateTime.UtcNow.AddMinutes(-3);
            Reject(()=>book.Check(e,false),"past reset");
            e.Manual[1].ResetUtc=DateTime.MinValue;
            e.Manual.Add(new PersonalLimit{Label="追加"});
            Reject(()=>book.Check(e,false),"more than two manual windows");
            e.Manual.Clear();
            Reject(()=>book.Check(e,false),"no manual windows");
            e.Path=folder;
            foreach(string kind in new[]{"unknown","codex","claude","sakana"}){
                e.Kind=kind;
                Reject(()=>book.Check(e,false),"wrong method for provider");
            }
            e.Provider="Sakana";e.Key="";
            Reject(()=>book.Check(e,false),"empty API key");
            e.Kind="json";
            foreach(string path in new[]{"relative.json",@"\\example.invalid\quota.json",Path.Combine(folder,"q.json")+":stream"}){
                e.Path=path;
                Reject(()=>book.Check(e,false),"invalid source path");
            }
            Check(!book.View(DateTime.UtcNow).Any(),"invalid inputs leave book empty");
        }
        static void Age(){
            DateTime now=DateTime.UtcNow;
            var e=Manual(2,"Grok",10);
            e.Seen=now.AddMinutes(-31).Ticks;
            var r=PersonalReading.Read(e,now);
            Check(r.Quotas.Single().Label=="週間","independent expiration for each manual limit");
            e.Manual[1].ResetUtc=now;
            Check(!PersonalReading.Read(e,now).Quotas.Any(),"do not show reset limit");
            e.Manual[1].ResetUtc=now.AddHours(1);e.Seen=now.AddDays(-1).Ticks;
            Check(!PersonalReading.Read(e,now).Quotas.Any(),"day old sample");
            e.Seen=now.AddMinutes(5).Ticks;
            Check(!PersonalReading.Read(e,now).Quotas.Any(),"future sample");
            e.Kind="sakana";e.Provider="Sakana";e.Key="";
            r=PersonalReading.Read(e,now,true);
            Check(!r.Quotas.Any() && r.Status=="確認中","pending does not use another account");
            r.Quotas.Add(new Quota{Provider="Sakana",Label="合計",Remaining=55,Utc=now});
            Check(r.At(now.AddSeconds(100)).Quotas.Count==1 && !r.At(now.AddSeconds(111)).Quotas.Any(),"Sakana cache timeout");
            r.Kind="claude";
            Check(r.At(now.AddMinutes(15)).Quotas.Count==1 && !r.At(now.AddMinutes(17)).Quotas.Any(),"Claude cache timeout");
        }
        static PersonalEntry Json(string folder,int slot,int remaining){
            string path=Path.Combine(folder,"feed-"+slot+".json");
            File.WriteAllText(path,"{\"provider\":\"Kimi\",\"updatedAt\":\""+DateTime.UtcNow.AddMinutes(-1).ToString("o")+
                "\",\"quotas\":[{\"label\":\"週間\",\"remaining\":"+remaining+"}]}");
            return new PersonalEntry{Slot=slot,Provider="Kimi",Kind="json",Path=path};
        }
        static void Until(Func<bool> ready,string description){
            var timer=Stopwatch.StartNew();
            while(!ready() && timer.ElapsedMilliseconds<5000)Thread.Sleep(10);
            Check(ready(),description);
        }
        static void Polling(string folder){
            string path=Path.Combine(folder,"poll.bin");
            var book=new PersonalBook(path);
            for(int i=2;i<=10;i++)book.Save(Json(folder,i,i),false);
            var duplicate=book.Get(2,"Kimi");
            duplicate.Path=duplicate.Path.ToUpperInvariant();
            duplicate.Slot=3;
            Reject(()=>book.Save(duplicate,false),"same source on another row");
            book=new PersonalBook(path);
            Check(book.View(DateTime.UtcNow).All(x=>x.Quotas.Count==0),"no synthetic fallback before polling");
            int callbacks=0;
            Action changed=()=>Interlocked.Increment(ref callbacks);
            book.Poll(false,changed);
            Until(()=>Interlocked.CompareExchange(ref callbacks,0,0)>=9,"single poll drains all batches");
            var first=book.View(DateTime.UtcNow);
            Check(first.Count==9 && first.All(x=>x.Quotas.Count==1 && x.Quotas[0].Remaining==x.Slot),"all sources polled independently");
            first[0].Quotas[0].Remaining=-1;
            first[1].Quotas.Clear();
            Check(book.View(DateTime.UtcNow).All(x=>x.Quotas.Single().Remaining==x.Slot),"cached result detached from view");
            Check(book.View(DateTime.UtcNow.AddHours(1)).All(x=>!x.Quotas.Any() && x.Status=="期限切れ"),"expire cached observations");
            Json(folder,10,78);
            book.Poll(false,changed);
            Check(book.View(DateTime.UtcNow).Single(x=>x.Slot==10).Quotas.Single().Remaining==10,"ordinary tick retains fresh sample");
            book.Poll(true,changed);
            Until(()=>Interlocked.CompareExchange(ref callbacks,0,0)>=18,"forced poll drains all batches");
            Check(book.View(DateTime.UtcNow).Single(x=>x.Slot==10).Quotas.Single().Remaining==78,"force updates last row");
            book.Save(Manual(10,"Kimi",20),false);
            book.Save(book.Get(2,"Kimi"),true);
            var last=book.View(DateTime.UtcNow);
            Check(last.Count==8 && last.All(x=>x.Slot!=2) && last.Single(x=>x.Slot==10).Quotas[0].Remaining==20,"discard obsolete cached readings");
        }
        static void WorkFileSharing(string folder){
            var book=new PersonalBook(Path.Combine(folder,"work.bin"));
            string path=Path.Combine(folder,"work-quota.json");
            Action<int> write=n=>File.WriteAllText(path,"{\"provider\":\"Gemini\",\"updatedAt\":\""+
                DateTime.UtcNow.AddMinutes(-1).ToString("o")+"\",\"quotas\":[{\"label\":\"週間\",\"remaining\":"+n+"}]}");
            write(80);
            book.Save(new PersonalEntry{Slot=1,Provider=WorkAi.Gemini,Kind="json",Path=path},false);
            var elapsed=Stopwatch.StartNew();
            Check(!book.WaitForWorkFiles(45) && elapsed.ElapsedMilliseconds<1500,"bounded wait for a missing work file read");
            var scope=new AutoLink{Quotas=true,Providers=new[]{WorkAi.Gemini}};
            Func<List<PromptItem>> refresh=()=>{
                book.Poll(true,null,true);
                Check(book.WaitForWorkFiles(2500),"file worker completes or returns failure");
                var snap=new Snapshot{Loaded=DateTime.Now};
                WorkMeters.Merge(snap,book,DateTime.UtcNow);
                return AccountData.ForShare(snap,scope);
            };
            Check(refresh().Single().Text=="週間   残り 80%","first work file published");
            write(13);
            Check(refresh().Single().Text=="週間   残り 13%","next publication uses new file amount");
            // Keep the first worker from committing its result until the
            // second request is registered. No file changes or timing races.
            int callbacks=0;
            Action completed=()=>Interlocked.Increment(ref callbacks);
            var gate=typeof(PersonalBook).GetField("gate",System.Reflection.BindingFlags.NonPublic|
                System.Reflection.BindingFlags.Instance).GetValue(book);
            lock(gate){
                book.Poll(true,completed,true);
                book.Poll(true,completed,true);
            }
            Until(()=>Interlocked.CompareExchange(ref callbacks,0,0)==2 && book.WaitForWorkFiles(0),
                "a request during a pending work file read receives its own fresh read");
            File.WriteAllText(path,"bad");
            Check(refresh().Count==0,"failed work file never republishes cache");
            book.Save(book.Get(1,WorkAi.Gemini),true);
            book.Save(Json(folder,2,39),false);
            Check(book.WaitForWorkFiles(0),"private slots do not delay publication");
        }
        static void CodexDisplay(){
            var now=DateTime.UtcNow;
            var week=new Quota{Provider="Codex",Label="7日",Remaining=29,Utc=now,ResetUtc=now.AddDays(5),WeeklyOnly=true};
            var fast=new Quota{Provider="Codex",Label="5時間",Remaining=85,Utc=now,ResetUtc=now.AddHours(2)};
            var model=new Quota{Provider="Codex",Label="model 5時間",Remaining=92,Utc=now};
            var pair=TeamGrid.CodexWindows(new[]{model,week});
            Check(pair[0]==null && pair[1]==week && TeamGrid.CodexShortStatus(pair[1])=="対象外","verified weekly-only, no substitution");
            var reading=new PersonalReading{Provider="Codex",Slot=2,Kind="login",Quotas=new List<Quota>{week}};
            Check(TeamGrid.CodexShortStatus(reading.At(now).Quotas.Single())=="対象外","extra account status");
            week.WeeklyOnly=false;
            Check(TeamGrid.CodexShortStatus(week)=="未取得" && TeamGrid.CodexShortStatus(null)=="未取得","unknown short window");
            week.Label="週間";
            pair=TeamGrid.CodexWindows(new[]{week,model,fast});
            Check(pair[0]==fast && pair[1]==week && TeamGrid.ResetStamp(model)=="未確認","distinct windows and absent reset");
            Check(TeamGrid.ResetStamp(pair[0])==fast.ResetUtc.ToLocalTime().ToString("M/d HH:mm",Activity.Iso)
                && TeamGrid.ResetStamp(pair[1])==week.ResetUtc.ToLocalTime().ToString("M/d HH:mm",Activity.Iso),"both reset dates");
        }
        public static void Main(){
            string root=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            string dir=Path.GetFullPath(Path.Combine(root,"personal-"+Guid.NewGuid().ToString("N")));
            if(!String.Equals(Path.GetDirectoryName(dir),root,StringComparison.OrdinalIgnoreCase) ||
                Directory.Exists(dir) || File.Exists(dir))throw new IOException("Unexpected fixture location");
            Directory.CreateDirectory(dir);
            try{
                Matrix(dir);Validation(dir);Age();Polling(dir);WorkFileSharing(dir);CodexDisplay();
                Console.WriteLine("Private account book: "+checks+" checks passed.");
            }finally{
                foreach(string file in Directory.GetFiles(dir))File.Delete(file);
                Directory.Delete(dir);
            }
        }
    }
}
