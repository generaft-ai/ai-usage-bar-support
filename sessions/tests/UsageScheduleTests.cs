using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UsageSessions
{
    internal static class UsageScheduleTests
    {
        static int checks;
        static void Check(bool ok,string message)
        {
            if(!ok)throw new Exception("Usage schedule: "+message);
            checks++;
        }
        static void Timing()
        {
            var clock=new UsageSchedule();
            var day=new DateTime(2027,1,31,0,0,0,DateTimeKind.Local);
            int calls=0;
            for(int i=0;i<2*86400;i+=10){
                var now=day.AddSeconds(i);
                if(!clock.Take(now))continue;
                Check(now.Minute==0 && now.Second==0 && (now.Hour==9 || now.Hour==18),"local slot only");
                calls++;
            }
            Check(calls==4,"two updates per day, including a month boundary");
            clock=new UsageSchedule();
            Check(!clock.Take(day.AddHours(8).AddMinutes(59).AddSeconds(59)),"not early");
            Check(clock.Take(day.AddHours(9).AddSeconds(59)),"late timer within minute");
            Check(!clock.Take(day.AddHours(9)),"no repeat on rollback");
            Check(!clock.Take(day.AddHours(18).AddMinutes(1)),"no catch-up after sleep");
            Check(!new UsageSchedule().Take(day.AddHours(14)),"normal startup is local only");
            Check(clock.Take(day.AddDays(1).AddHours(9)),"next day");
        }
        static void Passes()
        {
            var clock=new UsageSchedule();
            var local=clock.BeginRead(false,false);
            Check(!local.Probe && !local.Share,"normal startup and local edits");
            clock.Request();
            var first=clock.BeginRead(false,true);
            Check(first.Probe && !first.Share,"manual or scheduled poll before quota completion");
            var pending=clock.BeginRead(false,true);
            Check(!pending.Probe && !pending.Share,"partial result does not probe or publish");
            var last=clock.BeginRead(false,false);
            Check(!last.Probe && last.Share,"publish once the readings are available");
            Check(!clock.BeginRead(false,false).Share,"completion cannot republish");
            clock.Request();clock.Request();
            var manual=clock.BeginRead(false,false);
            Check(manual.Probe && manual.Share && !clock.BeginRead(false,false).Probe,"coalesced manual refresh");
            var live=clock.BeginRead(true,true);
            Check(live.Probe && live.Share,"continuous mode retains the previous cadence");
        }
        static void LocalSetting(string root)
        {
            string file=Path.Combine(root,UsageSchedule.Setting);
            Check(!UsageSchedule.ReadContinuous(root),"new installation");
            File.WriteAllText(file,"continuous\r\n",new UTF8Encoding(true));
            Check(UsageSchedule.ReadContinuous(root),"explicit local override");
            foreach(var invalid in new[]{"","false","continuous\nother",new string(' ',65)+"continuous"}){
                File.WriteAllText(file,invalid);
                Check(!UsageSchedule.ReadContinuous(root),"invalid setting keeps scheduled mode");
            }
            File.WriteAllBytes(file,new byte[]{0xff,0xfe,0xff});
            Check(!UsageSchedule.ReadContinuous(root) && !UsageSchedule.ReadContinuous(@"\\invalid\share"),"invalid encoding or network location");
        }
        static void Maintenance(string root)
        {
            var now=new DateTime(2027,1,1,10,0,0,DateTimeKind.Utc);
            var link=new MailLink{Sending=true,Until=now.AddHours(1).Ticks};
            Check(!MailRelay.MaintenanceDue(link,now),"no regular mail publication");
            Check(MailRelay.MaintenanceDue(link,now.AddHours(1)),"expired sender is stopped");
            link.Sending=false;
            Check(!MailRelay.MaintenanceDue(link,now),"no regular inbox sync");
            link.Stopping=true;
            Check(MailRelay.MaintenanceDue(link,now),"retry a pending stop");

            string shelf=Path.Combine(root,"app"),peer=Path.Combine(root,"peer");
            Directory.CreateDirectory(shelf);Directory.CreateDirectory(peer);
            int collected=0,written=0,cleared=0;
            Snapshot observed=null;
            var store=new AutoShare.Store(shelf,()=>now,(snap,grant)=>{
                collected++;observed=snap;
                return new List<PromptItem>{new PromptItem{Provider="Codex",Kind="activity",Text="synthetic",Utc=now}};
            },(folder,id,invite,items,create)=>{
                if(items.Count==0)cleared++;else written++;
            });
            var snapshot=new Snapshot();
            store.Start(new AutoLink{Name="fixture",Folder=peer,Invite=new string('b',32),
                Providers=new[]{"Codex"},UntilUtc=now.AddDays(1),Counts=true},snapshot);
            now=now.AddMinutes(30);
            store.Tick(null);
            Check(collected==1 && written==1 && cleared==0,"maintenance bypasses normal folder publication");
            store.Tick(snapshot);
            Check(collected==2 && written==2,"requested refresh publishes authorized data");
            var updated=new Snapshot{Loaded=now};
            now=now.AddSeconds(10);
            store.Tick(updated);
            Check(written==2 && observed==snapshot,"continuous mode still throttles rapid sends");
            store.Tick(updated,true);
            Check(collected==3 && written==3 && observed==updated,"requested update sends the latest snapshot within five minutes");
            now=now.AddDays(1);
            store.Tick(null);
            store.Tick(updated,true);
            Check(cleared==1 && store.Active==0 && collected==3,"expiry clears shared data and blocks forced publication");
        }
        public static void Main()
        {
            string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"schedule-test-"+Guid.NewGuid().ToString("N"))).FullName;
            try{
                Timing();Passes();LocalSetting(root);Maintenance(root);
                Console.WriteLine("Usage schedule: "+checks+" offline checks passed.");
            }finally{Directory.Delete(root,true);}
        }
    }
}
