using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace UsageSessions
{
    internal static class TeamBoardTests
    {
        static int checks;
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception("Team overview: "+label);
            checks++;
        }
        static bool Rejected(Action run)
        {
            try{run();return false;}
            catch(FormatException){return true;}
            catch(InvalidOperationException){return true;}
        }
        static void CheckMove()
        {
            string root=Path.Combine(Path.GetTempPath(),"sessions-enclosure-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var now=DateTime.UtcNow;
                var peer=new Peer{Name="Demo",Enabled=true,Invite=Guid.NewGuid().ToString("N"),
                    Folder=Path.Combine(root,"sample"+Sharing.Extension)};
                var content=new List<PromptItem>{
                    new PromptItem{Kind="task",Provider="Kimi",Text="SyntheticOneOffOnly",Utc=now}};
                Sharing.Export(peer.Folder,content,peer.Invite);
                byte[] original=File.ReadAllBytes(peer.Folder);
                Sharing.SaveAt(root,new List<Peer>{peer});
                var rows=TeamUpgrade.SnapshotOf(peer);
                Check(rows.Count==1 && rows[0].Text==content[0].Text,"one file review");
                rows[0].Text="different";
                Check(Rejected(()=>TeamUpgrade.CopyVerified(root,peer,rows)) && Sharing.LoadAt(root)[0].Secret=="","changed contents");
                var clone=TeamUpgrade.CopyVerified(root,peer,TeamUpgrade.SnapshotOf(peer));
                int errors;
                var saved=Sharing.LoadAt(root).Single();
                Check(Sharing.ReadPeer(saved,out errors).Single().Text==content[0].Text && errors==0 && clone.Secret==saved.Secret &&
                    ShareProtection.Valid(clone.Secret) && saved.Invite==peer.Invite && saved.Folder!=peer.Folder,"verify saved key and encrypted data");
                Check(File.ReadAllBytes(peer.Folder).SequenceEqual(original) && !File.ReadAllText(saved.Folder).Contains(content[0].Text),"original preserved");
                Check(!TeamUpgrade.CanCopy(saved) && Rejected(()=>TeamUpgrade.CopyVerified(root,peer,content)),"no duplicate migration");
                peer.Enabled=false;
                Check(Rejected(()=>TeamUpgrade.SnapshotOf(peer)),"disabled registration");
                peer.Enabled=true;peer.Folder=root;
                Check(!TeamUpgrade.CanCopy(peer),"folder not eligible");
                var id=Guid.NewGuid().ToString("N");
                peer.Folder=Path.Combine(root,"usage-"+id+Sharing.Extension);
                var metrics=new Activity{Provider="Codex",Month=Activity.Period(now.ToLocalTime()),Count=2,Days=1,Utc=now};
                Sharing.Publish(root,id,peer.Invite,new List<PromptItem>{metrics.Item()},true);
                Check(Rejected(()=>TeamUpgrade.SnapshotOf(peer)),"no permanent copy of live data");
            }
            finally
            {
                foreach(var file in Directory.GetFiles(root)) File.Delete(file);
                Directory.Delete(root);
            }
        }
        static void Main()
        {
            var now=DateTime.UtcNow;
            string period=Activity.Period(now.ToLocalTime());
            var peer=new Peer{Name="Example",Folder="fixture",Secret=ShareProtection.Generate(),Enabled=true};
            var account=new AccountData{Provider="Kimi",Month=period,Plan="Sample",Jpy=100,Usd=11.25m,
                PaidDay=period+"-01",Stamp=now.AddMinutes(-2)};
            var accountItem=account.Item();
            var live=new PromptItem{Provider="Kimi",Kind="task",Text="待機   確認済み",Utc=now.AddDays(-2),SharedUtc=now};
            var quota=new PromptItem{Provider="Kimi",Kind="quota",Text="週間   残り 41%",Utc=now.AddMinutes(-8)};
            var count=new Activity{Provider="Kimi",Month=period,Count=7,Days=3,Utc=now}.Item();
            var manual=new Bill{Provider="Grok",Month=period,Plan="Synthetic",Currency="USD",Fee=7,Usage=9,Estimate=true,Utc=now}.Item();
            var input=new List<PromptItem>{
                live,quota,count,manual,accountItem,
                new PromptItem{Provider="Kimi",Kind="prompt",Text="SECRET",Utc=now},
                new PromptItem{Provider="Codex",Kind="template",Text="SECRET",Utc=now},
                new PromptItem{Provider="Grok",Kind="manual",Text="SECRET",Utc=now}
            };
            var lines=TeamBoard.Build(peer,input,0,now);
            Check(lines.Count==2 && lines.All(x=>x.Encrypted && !x.Detail.Contains("SECRET")),"exclude unsent content");
            var k=lines.Single(x=>x.Provider=="Kimi");var g=lines.Single(x=>x.Provider=="Grok");
            Check(k.Task.Contains("確認済み") && k.Quota=="41%" && k.Count=="7" && k.Plan=="Sample" &&
                k.Paid=="¥100 / $11.25" && k.Updated==now && !k.Alert,"current figures and timestamps");
            Check(g.Plan=="Synthetic" && g.Paid=="—" && g.Detail.Contains("従量見積") && g.Count=="—","estimates not billed");
            var totals=TeamBoard.Totals(lines);
            Check(totals.Contains("¥100 / $11.25") && totals.Contains("会話 7 件（1 行）") && totals.Contains("記録 1 件"),"filtered account totals");
            Check(TeamBoard.Totals(TeamBoard.Filter(lines,"Example","Grok",0)).Contains("支払済み —"),"unknown not zero");
            Check(TeamBoard.Filter(lines,null,null,3).Single()==k && TeamBoard.Filter(lines,"Different",null,0).Count==0,"task and member selection");
            var second=new TeamBoard.LineItem{Name="Other",Provider="Grok",Dollars=1.5m,Alert=true};
            var mixed=lines.Concat(new[]{second}).ToList();
            Check(TeamBoard.Totals(mixed).Contains("¥100 / $12.75") && TeamBoard.Filter(mixed,null,null,1).Single()==second &&
                TeamBoard.Filter(mixed,null,null,2).Single()==second,"independent currencies and protection filters");
            Check(TeamBoard.Build(peer,new List<PromptItem>{live},0,now).Single().Updated==now,"live sync time");
            var running=new PromptItem{Kind="task",Provider="Kimi",Text="作業中   進行中",Utc=now,SharedUtc=now};
            var ask=new PromptItem{Kind="task",Provider="Kimi",Text="要確認   要確認",Utc=now,SharedUtc=now};
            var fresh=TeamBoard.Build(peer,new List<PromptItem>{running,ask},0,now);
            Check(TeamBoard.Filter(fresh,null,null,4).Single().RunningRecords==1 && fresh[0].Alert,"recent auto task states");
            var older=TeamBoard.Build(peer,new List<PromptItem>{running},0,now.AddMinutes(31));
            Check(!TeamBoard.Filter(older,null,null,4).Any() && older[0].Alert,"stale status not active");
            running.SharedUtc=DateTime.MinValue;
            Check(!TeamBoard.Filter(TeamBoard.Build(peer,new List<PromptItem>{running},0,now),null,null,4).Any(),"one-off task not active");
            Check(TeamBoard.Build(peer,new List<PromptItem>{manual},0,now.AddMonths(1)).Single().Provider=="","exclude other months");
            quota.Utc=now.AddHours(-2);
            Check(TeamBoard.Build(peer,input,0,now).Single(x=>x.Provider=="Kimi").Quota.Contains("過去"),"age disclosure");
            account.Plan="Conflict";
            input.Add(account.Item());
            var conflict=TeamBoard.Build(peer,input,0,now).Single(x=>x.Provider=="Kimi");
            Check(conflict.Alert && conflict.Paid=="競合" && conflict.Plan=="競合","do not merge equal-time conflicts");
            Check(TeamBoard.Totals(new List<TeamBoard.LineItem>{conflict}).Contains("支払済み —"),"conflict excluded from total");
            peer.Secret="";
            Check(TeamBoard.Build(peer,input,1,now).All(x=>x.Alert && x.Protection=="平文"),"legacy and partial");
            peer.Enabled=false;
            Check(TeamBoard.Build(peer,input,0,now).Single().Task=="受け取り停止","disabled data excluded");
            peer.Enabled=true;peer.Folder="";
            Check(TeamBoard.Build(peer,input,0,now).Single().Task=="受取先未設定","no source");
            CheckMove();
            Console.WriteLine("Team overview: "+checks+" checks passed.");
        }
    }
}
