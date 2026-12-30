using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace UsageSessions
{
    internal static class AutoShareTests
    {
        static void Assert(bool value,string label)
        {
            if (!value) throw new Exception("Automatic sharing: "+label);
        }
        static void Reject(Action action,string label)
        {
            try { action(); }
            catch (FormatException) { return; }
            catch (IOException) { return; }
            catch (InvalidDataException) { return; }
            throw new Exception("Accepted: "+label);
        }
        static void Run(string folder)
        {
            string root=Path.Combine(folder,"private"), other=Path.Combine(folder,"other"), dest=Path.Combine(folder,"peer");
            string path=Path.Combine(root,AutoShare.FileName);
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(other);
            Directory.CreateDirectory(dest);
            var now=new DateTime(2026,12,1,8,0,0,DateTimeKind.Utc);
            var snapshot=new Snapshot();
            int writes=0, clears=0;
            bool refused=false, mismatch=false, invalid=false;
            Func<AutoLink> sample=()=>new AutoLink {Name="Local alias only",Folder=dest,
                Providers=new[]{"codex","Codex"},Invite=new string('B',32),UntilUtc=now.AddDays(1),Counts=true};
            Func<Snapshot,AutoLink,List<PromptItem>> collect=(data,link)=>{
                Assert(link.Name=="" && link.Folder=="" && link.Invite=="" && link.Id=="","scope projection");
                return new List<PromptItem>{new PromptItem {Provider=mismatch?"Kimi":"Codex",
                    Kind=invalid?"prompt":"activity",Utc=now,Text="Synthetic"}};
            };
            Action<string,string,string,List<PromptItem>,bool> publish=(dir,id,code,items,create)=>{
                Assert(dir==dest && code==new string('b',32) && Guid.ParseExact(id,"N")!=Guid.Empty,"normalization");
                if (items.Count==0)
                {
                    Assert(!create,"no new tombstone");
                    clears++;
                }
                else
                {
                    if (refused) throw new IOException();
                    writes++;
                }
            };
            Func<string,AutoShare.Store> open=r=>new AutoShare.Store(r,()=>now,collect,publish);
            var store=open(root);
            store.Tick(snapshot);
            Assert(!store.Load().Any() && writes==0 && !File.Exists(path),"default off");
            foreach (Action<AutoLink> bad in new Action<AutoLink>[] {
                l=>l.Invite="",l=>l.Invite="wrong",l=>l.Name=" ",l=>l.Providers=null,l=>l.Providers=new[]{"Not supported"},
                l=>l.Counts=false,l=>l.Folder=root,l=>l.Folder=folder,l=>l.Folder="relative",
                l=>l.Folder=Path.Combine(folder,"missing"),l=>l.UntilUtc=now.AddDays(91),l=>l.UntilUtc=now
            })
            {
                var link=sample();bad(link);
                Reject(()=>store.Start(link,snapshot),"invalid link");
            }
            mismatch=true; Reject(()=>store.Start(sample(),snapshot),"provider outside opt-in"); mismatch=false;
            invalid=true; Reject(()=>store.Start(sample(),snapshot),"message content"); invalid=false;
            refused=true; Reject(()=>store.Start(sample(),snapshot),"publication error"); refused=false;
            Assert(writes==0 && !store.Load().Any(),"failed starts are inactive");
            var active=sample();active.Id="never-accept-inbound-id";
            store.Start(active,snapshot);
            var loaded=open(root).Load().Single();
            Assert(writes==1 && loaded.Id==active.Id && loaded.Providers.SequenceEqual(new[]{"Codex"}) &&
                loaded.UntilUtc==active.UntilUtc && loaded.Name==active.Name,"encrypted round trip");
            string text=File.ReadAllText(path);
            Assert(!text.Contains(loaded.Name) && !text.Contains(loaded.Invite) && !text.Contains(loaded.Id),"private values protected");
            Reject(()=>store.Start(sample(),snapshot),"duplicate invite and destination");
            File.WriteAllText(Path.Combine(other,AutoShare.FileName),text);
            Reject(()=>open(other).Load(),"wrong protection context");
            File.WriteAllText(path,"{\"version\":1,\"links\":[]}");
            store.Tick(snapshot);
            Assert(writes==1 && store.Status(active.Id).Contains("停止"),"plaintext cannot opt in");
            Reject(()=>store.Start(sample(),snapshot),"fail closed on invalid settings");
            File.WriteAllText(path,text);
            now=now.AddMinutes(4);
            store.Tick(snapshot);Assert(writes==1,"throttle");
            now=now.AddMinutes(1);
            store.Tick(snapshot);Assert(writes==2,"periodic publish");
            Directory.Delete(dest);
            Assert(!store.Stop(active.Id) && !open(root).Load().Any(),"offline stop persists");
            Directory.CreateDirectory(dest);
            now=now.AddMinutes(7);
            store.Tick(snapshot);Assert(writes==2,"no restart after reconnect");
            var expiring=sample();
            expiring.UntilUtc=now.AddMinutes(1);
            store.Start(expiring,snapshot);
            now=now.AddMinutes(2);
            open(root).Tick(snapshot);
            Assert(writes==3 && clears==1 && !open(root).Load().Any(),"expiration clears before next tick");
            active=sample();
            store.Start(active,snapshot);
            Assert(store.Stop(active.Id) && !open(root).Load().Any() && clears==2,"explicit stop");

            // Exercise the actual local writer with a synthetic quota-only snapshot. This scope
            // never requests receipts, pricing, subscriptions or a scan of real sessions.
            var real=new AutoShare.Store(root,()=>now,(snap,scope)=>AccountData.ForShare(snap,scope),
                (directory,id,code,items,create)=>Sharing.Publish(directory,id,code,items,create));
            var quotaOnly=sample();
            quotaOnly.Counts=false;
            quotaOnly.Quotas=true;
            snapshot.Quotas.Add(new Quota{Provider="Codex",Label="PRIVATE_LABEL",Remaining=41,Detail="PRIVATE_DETAILS",Utc=DateTime.UtcNow});
            snapshot.Quotas.Add(new Quota{Provider="Grok",Label="5時間",Remaining=22,Detail="not selected",Utc=DateTime.UtcNow});
            real.Start(quotaOnly,snapshot);
            var published=Path.Combine(dest,"usage-"+quotaOnly.Id+Sharing.Extension);
            string outgoing=File.ReadAllText(published);
            Assert(outgoing.Contains("Codex") && outgoing.Contains("41%") && !outgoing.Contains("Grok") &&
                !outgoing.Contains("PRIVATE_") && !outgoing.Contains(quotaOnly.Name),"export minimization");
            Assert(real.Stop(quotaOnly.Id) && !File.ReadAllText(published).Contains("Codex"),"actual tombstone");
        }
        public static void Main()
        {
            string root=Path.Combine(Environment.CurrentDirectory,"auto-test-"+Guid.NewGuid().ToString("N"));
            try { Run(root); Console.WriteLine("Automatic sharing fixtures passed"); }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
