using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions
{
    // Isolated profile and controls, no browser launch, organisation, e-mail or credentials.
    internal static class WorkMeterTests
    {
        const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
        static int checks;
        static void Check(bool ok,string label){
            if(!ok)throw new Exception(label);
            checks++;
        }
        static T Get<T>(object target,string field){
            return (T)target.GetType().GetField(field,Private).GetValue(target);
        }
        static void Values(){
            double n;
            foreach(string s in new[]{"75","75%","75％","残り 75%","使用済み 15/60","使用率：25％",
                "25% used","45 of 60 remaining","残り４５／６０","１５／６０ クレジット使用済み","75% left"})
                Check(WorkMeters.TryLeft(s,out n) && n==75,"value "+s);
            foreach(string s in new[]{"","--","101","-1","45/60","60/0 used","used 61/60",
                "25 credits","20 クレジット","3 prompts","残り 2","7% 12%","残り 4% used","2026/12/31","20%/30%","1,000","NaN"})
                Check(!WorkMeters.TryLeft(s,out n),"invalid "+s);
            Check(WorkMeters.TryLeft("100% 使用済み",out n) && n==0,"exhausted");
            Check(WorkMeters.TryLeft("0% used",out n) && n==100,"unused");
            Check(WorkMeters.TryLeft("1/3 used",out n) && n==66.667,"ratio");
            Check(WorkMeters.Url(WorkAi.Gemini)=="https://gemini.google.com/app" &&
                WorkMeters.Url(WorkAi.Copilot)=="https://account.microsoft.com/services","fixed destinations");
        }
        static void RoundTrip(string root){
            var path=Path.Combine(root,"book.bin");
            var book=new PersonalBook(path);
            string[] names={WorkAi.Copilot,WorkAi.Gemini};
            for(int slot=1;slot<=10;slot++){
                foreach(string ai in names){
                    bool ms=ai==WorkAi.Copilot;
                    using(var page=new PersonalEditor(slot,ai,names.ToList(),book,null)){
                        var boxes=Get<TextBox[]>(page,"values");
                        boxes[0].Text=ms?"使用済み "+slot+"/50":(slot*3)+"% remaining";
                        if(!ms){
                            Get<CheckBox>(page,"second").Checked=true;
                            boxes[1].Text="使用率 20%";
                            var clock=Get<DateTimePicker[]>(page,"resets")[1];
                            clock.Value=DateTime.Now.AddHours(4);clock.Checked=true;
                        }
                        typeof(PersonalEditor).GetMethod("SaveCell",Private).Invoke(page,null);
                        Check(page.Result!=null && page.Result.Provider==ai && page.Result.Slot==slot,"editor target");
                        Check(page.Result.Manual[0].Label==(ms?"月間":"5時間"),"default bucket");
                        Check(page.Result.Manual.Count==(ms?1:2),"window count");
                        book.Save(page.Result,false);
                    }
                }
            }
            book=new PersonalBook(path);
            var readings=book.View(DateTime.UtcNow);
            Check(!book.Failed && readings.Count==20,"reload");
            foreach(var r in readings){
                bool ms=r.Provider==WorkAi.Copilot;
                Check(r.Quotas.First().Remaining==(ms?100-2*r.Slot:r.Slot*3),"independent balance");
                if(!ms)Check(r.Quotas[1].Label=="週間" && r.Quotas[1].Remaining==80 && r.Quotas[1].ResetUtc>DateTime.UtcNow,"weekly");
            }
            var snap=new Snapshot{Loaded=DateTime.Now};
            snap.Quotas.Add(new Quota{Provider="Antigravity",Label="Gemini 5時間",Detail="test",Utc=DateTime.UtcNow,Remaining=18});
            snap.Quotas.Add(new Quota{Provider=WorkAi.Gemini,Label="5時間",Detail="JSON",Utc=DateTime.UtcNow,Remaining=94});
            WorkMeters.Merge(snap,book,DateTime.UtcNow);
            Check(snap.Quotas.Count==4 && snap.Quotas[0].Remaining==18,"no mixing");
            var items=AccountData.Select(snap,new AutoLink{Providers=names,Quotas=true},new ReceiptCache());
            Check(items.Count==3 && items.Any(i=>i.Text=="月間   残り 98%") && items.Any(i=>i.Text=="5時間   残り 3%"),"01 only");
            Check(snap.Quotas.Where(WorkMeters.Shareable).All(q=>!Desk.Usable(q,DateTime.UtcNow)),"no forecast");
            WorkMeters.Merge(snap,book,DateTime.UtcNow.AddMinutes(45));
            Check(snap.Quotas.Count==2 && snap.Quotas.Last().Label=="週間","expired hidden");
            book.Save(book.Get(1,WorkAi.Gemini),true);
            Check(book.View(1,WorkAi.Gemini,DateTime.UtcNow)==null && book.View(2,WorkAi.Gemini,DateTime.UtcNow).Quotas[0].Remaining==6,"unlink only one");
            string file=Path.Combine(root,"personal.json");
            File.WriteAllText(file,"{\"provider\":\"Gemini\",\"updatedAt\":\""+DateTime.UtcNow.ToString("o")+
                "\",\"quotas\":[{\"label\":\"週間\",\"remaining\":61}]}");
            book.Save(new PersonalEntry{Provider=WorkAi.Gemini,Kind="json",Name="",Slot=1,Path=file},false);
            using(var signal=new AutoResetEvent(false)){
                book.Poll(false,()=>signal.Set());
                Check(signal.WaitOne(6000),"read selected file");
            }
            var fresh=new Snapshot{Loaded=DateTime.Now};
            WorkMeters.Merge(fresh,book,DateTime.UtcNow);
            var own=fresh.Quotas.Single(x=>x.Provider==WorkAi.Gemini);
            Check(own.Detail==WorkMeters.PrimaryFile && own.Remaining==61 && WorkMeters.Shareable(own),"01 file");
            Check(!WorkMeters.Shareable(new Quota{Provider=WorkAi.Gemini,Label="個別",Detail=WorkMeters.PrimaryFile}),"no free text");
        }
        [STAThread] static int Main(){
            string dir=Path.Combine(Path.GetTempPath(),"work-meter-"+Guid.NewGuid().ToString("N"));
            const BindingFlags ns=BindingFlags.NonPublic|BindingFlags.Static;
            typeof(Feeds).GetField("Root",ns).SetValue(null,dir);
            typeof(Feeds).GetField("Folder",ns).SetValue(null,Path.Combine(dir,"feeds"));
            ProfileRun.Root=Path.Combine(dir,"Profiles");
            Check(Feeds.Root==dir && !Directory.Exists(dir),"isolated");
            Application.EnableVisualStyles();
            try{
                Values();RoundTrip(dir);
                Console.WriteLine("Work meters: "+checks+" passed");
                return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        }
    }
}
