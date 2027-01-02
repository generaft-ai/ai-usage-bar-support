using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UsageSessions
{
    internal static class TeamUsageTests
    {
        static int count;
        static void Check(bool condition,string what)
        {
            if(!condition)throw new Exception("Team usage: "+what);
            count++;
        }
        static readonly DateTime now=DateTime.UtcNow;
        static readonly Peer peer=new Peer{Name="Example",Folder="fixture",Enabled=true,Secret=ShareProtection.Generate()};
        static PromptItem Q(string text,int age=0,bool live=false)
        {
            return new PromptItem{Provider="Codex",Kind="quota",Text=text,Utc=now.AddMinutes(-age),SharedUtc=live?now:DateTime.MinValue};
        }
        static MemberUsage Build(params PromptItem[] values)
        {
            return MemberUsage.Build(peer,values.ToList(),0,now);
        }
        static MemberUsage ReadProjection(Peer recipient,out int errors)
        {
            var rows=Sharing.ReadPeer(recipient,out errors);
            return MemberUsage.Build(recipient,rows,errors,DateTime.UtcNow);
        }
        static void CheckGroupedWindows()
        {
            Func<string,double,Quota> cli=(label,value)=>new Quota{Provider="Claude Code",Label=label,Remaining=value,Utc=now,Detail="Claude Code /usage の表示値から計算"};
            var general=cli("7日",74);var fable=cli("Fable",42);
            var list=new List<Quota>{general,fable};
            var groups=TeamGrid.GroupMeters("Claude Code",list,true);
            Check(groups.Count==2 && groups[0].Name=="Opus" && groups[1].Name==TeamGrid.Family,"two stable Claude sections");
            Check(groups[0].Values.Single()==general && TeamGrid.ReportScope(general).Contains("全モデル共通"),"weekly limit remains common");
            Check(groups[1].Values.Single()==fable && TeamGrid.ReportScope(fable).Contains("Fable / Mythos"),"Fable represents shared weekly allowance");
            Check(TeamGrid.GroupMeters("Claude Code",new List<Quota>{general},true)[1].Values.Count==0,"no derived balance");
            list.Add(cli("Mythos",42));list.Add(cli("Opus",26));list.Add(cli("5時間",30));
            var meters=TeamGrid.DisplayMeters(list);
            Check(meters.Count==4 && list.Count==5 && meters.Contains(fable),"one shared family observation, original list intact");
            var joint=cli("Fable/Mythos",40);list.Add(joint);list.Add(cli("Fable/Mythos 5時間",90));
            meters=TeamGrid.DisplayMeters(list);
            Check(meters.Count==5 && meters.Contains(joint) && !meters.Contains(fable),"explicit joint observation and separate periods");
            Check(TeamGrid.Fits(TeamGrid.Scope(joint),2) && !TeamGrid.Fits(TeamGrid.Scope(joint),1),"weekly filter");
            Check(TeamGrid.GroupMeters("Claude Code",meters,false).First().Values.First().Label=="Opus","explicit Opus is visible");
            var ag=new[]{"Gemini 5時間","Gemini 週間","Claude/GPT 週間","Claude/GPT 5時間"}.Select(l=>new Quota{Provider="Antigravity",Label=l}).ToList();
            Check(TeamGrid.GroupMeters("Antigravity",ag,true).All(g=>g.Values.Count==2 && g.Values.First().Label.EndsWith("5時間")),"periods under real AG groups");
            var fish=new[]{"週間","5時間"}.Select(l=>new Quota{Provider="Sakana",Label=l,Detail="Sakana AI Console"}).ToList();
            Check(TeamGrid.GroupMeters("Sakana",fish,true).Single().Name=="プラン枠","Sakana period pair");
            fish.ForEach(q=>q.Detail="JSON");
            Check(!TeamGrid.GroupMeters("Sakana",fish,true).Any(),"custom feed not attributed to plan");
            var parts=new[]{"1:30 (火)にリセット","$125.25 / $250 USD 使用済み","24 時間の上限","9:27 (金)にリセット","$0 / $15 USD 使用済み"};
            var d=DuetMonitor.Parse(parts,50.1,0,now);
            Check(d!=null && d.Limit-d.Used==124.75m && d.DayLimit-d.DayUsed==15m && d.Reset=="火曜 1:30","separate Duet balances");
            Check(!d.Fresh(now.AddMinutes(2)) && !d.Fresh(now.AddSeconds(-1)),"credit observation expires");
            Check(DuetMonitor.Parse(parts,50.1,1,now)==null && DuetMonitor.Parse(parts,Double.NaN,0,now)==null,"inconsistent or invalid bar");
            Check(DuetMonitor.Parse(parts.Take(3).ToArray(),50.1,0,now)==null,"incomplete pair");
            foreach(var bad in new[]{"$0 / $0 USD 使用済み","$15.01 / $15 USD 使用済み","$0 / $15 CAD 使用済み","$0 / $15 USD 残り","$0 / $15 USD 使用済み extra"}){
                parts[4]=bad;
                Check(DuetMonitor.Parse(parts,50.1,0,now)==null,"ambiguous amount rejected");
            }
            var snap=new Snapshot{Quotas=new List<Quota>{general,fable},Duet=d,ShowDuet=true};
            var shared=AccountData.Select(snap,new AutoLink{Providers=new[]{"Claude Code"},Quotas=true,NamedWindows=true},new ReceiptCache());
            Check(shared.Count==2 && shared.All(i=>i.Kind=="quota" && !i.Text.Contains("$") && !i.Text.Contains("Duet")),"Duet is not sent to members");
        }
        static void CheckEncryptedRoundTrip()
        {
            string temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            string root=Path.GetFullPath(Path.Combine(temp,"usage-fixture-"+Guid.NewGuid().ToString("N")));
            if(!String.Equals(Path.GetDirectoryName(root),temp,StringComparison.OrdinalIgnoreCase) ||
                Directory.Exists(root) || File.Exists(root))throw new IOException("Unsafe fixture location.");
            string cfg=Path.Combine(root,"settings"),dest=Path.Combine(root,"shared");
            Directory.CreateDirectory(root);
            try
            {
                Directory.CreateDirectory(cfg);Directory.CreateDirectory(dest);
                string invite=Guid.NewGuid().ToString("N"),secret=ShareProtection.Generate();
                var recipient=new Peer{Name="Fixture",Folder=dest,Invite=invite,Enabled=true,Secret=secret};
                Sharing.SaveAt(cfg,new List<Peer>{recipient});
                var link=new AutoLink{Name="Fixture",Folder=dest,Invite=invite,Secret=secret,UntilUtc=now.AddDays(1),
                    Providers=new[]{"Kimi"},Quotas=true};
                var clock=now;
                var store=new AutoShare.Store(cfg,()=>clock,
                    (data,scope)=>AccountData.Select(data,scope,new ReceiptCache()),
                    (folder,id,code,items,create,key)=>Sharing.Publish(folder,id,code,items,create,key));
                var snap=new Snapshot();
                snap.Quotas.Add(new Quota{Provider="Kimi",Label="5時間",Remaining=0,Utc=now,Detail="PrivateSource"});
                snap.Quotas.Add(new Quota{Provider="Grok",Label="週間",Remaining=42,Utc=now});
                snap.Rows.Add(new Row{Provider="Kimi",Title="PrivateTitle",State="作業中",Id="Synthetic",Utc=now});
                store.Start(link,snap);
                string path=Path.Combine(dest,"usage-"+link.Id+Sharing.Extension);
                var file=File.ReadAllText(path);
                Check(file.Contains("sealed") && !file.Contains("Kimi") && !file.Contains(secret),"encrypted metrics");
                Check(!File.ReadAllText(Path.Combine(cfg,"share-peers.json")).Contains(secret),"protected settings");
                // A separate, intentionally shared prompt can coexist with a live
                // snapshot. It must not enter even a tooltip or affect freshness.
                Sharing.Export(Path.Combine(dest,"single"+Sharing.Extension),new List<PromptItem>{
                    new PromptItem{Kind="prompt",Provider="Kimi",Text="PrivatePrompt",Utc=now}},invite,secret);
                int errors;
                var saved=Sharing.LoadAt(cfg).Single();
                var records=Sharing.ReadPeer(saved,out errors);
                Check(errors==0 && records.Count==2 && records.Any(x=>x.Kind=="prompt") &&
                    records.Single(x=>x.Kind=="quota").Provider=="Kimi","granted provider and metric only");
                var projection=MemberUsage.Build(saved,records,errors,DateTime.UtcNow);
                var cell=projection.Cells.Single();
                var quota=cell.Quotas.Single();
                Check(projection.Status=="自動共有" && projection.Encrypted && !projection.Alert &&
                    quota.Utc==now && quota.Remaining==0 && quota.Label=="5時間","live zero through encrypted reader");
                Check(cell.Conversations==null && !cell.RunningKnown && cell.Plan=="—" && cell.Paid=="—",
                    "unshared fields remain unknown");
                Check(!String.Join(" ",projection.Name,projection.Status,cell.Info,quota.Info).Contains("Private"),
                    "no private content in projection");
                var other=Sharing.LoadAt(cfg).Single();other.Secret=ShareProtection.Generate();
                var rejected=ReadProjection(other,out errors);
                Check(errors>0 && rejected.Alert && rejected.Cells.Count==0,"wrong key shows no old data");
                saved.Enabled=false;
                Sharing.SaveAt(cfg,new List<Peer>{saved});
                var off=ReadProjection(Sharing.LoadAt(cfg).Single(),out errors);
                Check(errors==0 && off.Cells.Count==0 && off.Status=="受け取り停止","recipient stopped");
                saved.Enabled=true;Sharing.SaveAt(cfg,new List<Peer>{saved});
                clock=clock.AddMinutes(6);
                snap.Quotas[0].Remaining=62;
                store.Tick(snap);
                var again=ReadProjection(Sharing.LoadAt(cfg).Single(),out errors);
                Check(errors==0 && again.Cells.Single().Quotas.Single().Remaining==62,"follow replacement snapshot");
                Check(store.Stop(link.Id),"sender revoked");
                var after=ReadProjection(Sharing.LoadAt(cfg).Single(),out errors);
                Check(errors==0 && after.Status=="記録待ち" && after.Cells.Count==0 && after.Updated==DateTime.MinValue,
                    "cleared metrics and no prompt-only row");
            }
            finally
            {
                foreach(string folder in new[]{dest,cfg})
                    if(Directory.Exists(folder) && (File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0)
                    {
                        foreach(var file in Directory.GetFiles(folder))File.Delete(file);
                        Directory.Delete(folder);
                    }
                Directory.Delete(root);
            }
        }
        static void Main()
        {
            Check(Window.HomeMetrics.Select(m=>m.Value).SequenceEqual(new[]{"残量","使用率","今月の会話","プラン"}),
                "home excludes payments but retains plans");
            Check(Window.HomeMetrics.Select(m=>m.Key).SequenceEqual(new[]{0,1,2,4}),
                "fourth home button selects plans, not the payment metric");
            foreach(var label in new[]{"7日","週間","7日間","週","制限 7日","グループ 週間 (2)"}){
                var codex=new Quota{Provider="Codex",Label=label,Remaining=29,Utc=now,ResetUtc=now.AddDays(4)};
                var display=TeamGrid.ReportScope(codex);
                Check(display.Contains("週間枠") && !display.Contains("7日") && codex.Info.Contains("リセット予定"),"weekly label and separate reset");
                Check(TeamGrid.Fits(display,2) && !TeamGrid.Fits(display,1) && !TeamGrid.Fits(display,3),"weekly comparison");
                Check(codex.Label==label && Desk.Name(codex)=="Codex\n"+label && display.EndsWith("(2)")==label.EndsWith("(2)"),"keep forecast identity and duplicate suffix");
            }
            var shortWindow=new Quota{Provider="Codex",Label="5時間",Utc=now};
            Check(shortWindow.DisplayLabel=="5時間枠" && TeamGrid.Fits(TeamGrid.Scope(shortWindow),1) && !shortWindow.Info.Contains("リセット"),"short allowance without reset time");
            Check(new Quota{Provider="Codex",Label="17日"}.DisplayLabel=="17日" &&
                new Quota{Provider="Kimi",Label="7日"}.DisplayLabel=="7日","do not rename unrelated periods");
            var fresh=Q("5時間   残り 7.5%",1,true);
            var old=Q("5時間   残り 98%",39);
            var manual=Q("週間   残り 21%（private note）",2);
            var peers=Build(old,fresh,manual,fresh);
            var c=peers.Cells.Single();
            Check(peers.Name=="Example" && peers.Encrypted && peers.Status=="自動＋単発" && !peers.Alert,"mixed");
            Check(c.Quotas.Count==2 && c.Quotas[0].Remaining==7.5 && c.Quotas[0].Utc==fresh.Utc,"latest per window");
            Check(c.Updated==now && peers.Updated==now && c.Quotas[0].Detail=="自動共有","shared vs observed");
            Check(c.Quotas[1].Detail=="単発共有" && !c.Info.Contains("private"),"note redaction");
            Check(!c.RunningKnown && c.Paid=="—" && c.Plan=="—" && c.Conversations==null,"unknown");
            Check(Build(old).Status=="更新待ち" && Build(old).Alert,"past one-off");
            Check(Build(fresh).Status=="自動共有" && Build(manual).Status=="単発共有","modes");
            var stale=Build(fresh,Q("週間   残り 1%",45,true)).Cells.Single();
            Check(stale.Alert && stale.Quotas.Single(q=>q.Label=="週間").Utc==now.AddMinutes(-45),"old observation retained");
            Check(!Build(Q("枠 2   残り 0%",30,true)).Alert,"boundary time");
            Check(Build(Q("Gemini 週間   残り 100%",0,true)).Cells.Single().Quotas.Single().Remaining==100,"full");
            Check(Build(Q("Claude/GPT 5時間   残り 8,7%")).Cells.Single().Quotas.Single().Remaining==8.7,"decimal comma");
            Check(Build(Q("Sensitive   残り 0%（Private）")).Cells.Single().Quotas.Single().Label=="個別枠 1","custom label redaction");
            var conflict=Build(fresh,Q("5時間   残り 15%",1),old,manual);
            Check(conflict.Alert && conflict.Cells.Single().Quotas.Single().Label=="週間","no fallback on tie");
            Check(!Build(fresh,Q("5時間   残り 15%",39),old).Alert,"ignore older conflict");
            foreach(string s in new[]{"", "5時間   残り NaN%","週間   残り 100.1%","月間   残り -1%","5時間   残り 120%",
                "5時間   残り 7.99%","5時間   残り 33% text","5時間   残り 0%（note）","A   残り 75%","5時間   残り 75%\n"})
                Check(Build(Q(s,0,true)).Cells.Count==0,"reject malformed");
            var future=Q("週間   残り 2%",0,true);
            future.SharedUtc=now.AddSeconds(1);
            var unknown=Q("週間   残り 2%");unknown.Utc=DateTime.MinValue;
            Check(Build(future,unknown,Q("週間   残り 2%",-1)).Cells.Count==0,"future and missing");
            var expired=Q("週間   残り 2%",1800,true);expired.SharedUtc=now.AddHours(-25);
            Check(Build(expired).Cells.Count==0,"expired live snapshot");
            Check(Build(new PromptItem{Kind="prompt",Text="private",Provider="Kimi",Utc=now},
                new PromptItem{Kind="template",Text="private",Provider="共通",Utc=now},
                new PromptItem{Kind="manual",Text="private",Provider="Other",Utc=now},null).Status=="記録待ち","other content ignored");
            var task=new PromptItem{Kind="task",Provider="Kimi",Text="作業中   private",SharedUtc=now,Utc=now.AddDays(-3)};
            var month=Activity.Period(now.ToLocalTime());
            var record=new Activity{Provider="Kimi",Month=month,Count=9,Days=2,Utc=now};
            var account=new AccountData{Provider="Kimi",Month=month,Stamp=now,Plan="Sample",Jpy=1234,Usd=5,PaidDay=month+"-01"};
            var a=account.Item();
            var recordItem=record.Item();
            var shown=new List<MemberUsage>{Build(recordItem,a)};
            var changed=new Activity{Provider="Kimi",Month=month,Count=12,Days=2,Utc=now}.Item();
            var allowed=new List<MemberUsage>{Build(changed,a)};
            Check(Window.StillShared(shown,allowed).Single().Cells.Single().Conversations==9,"audit retains displayed count");
            Check(Window.StillShared(shown,new List<MemberUsage>{Build(changed)}).Count==0,"narrow grant removes account");
            Check(Window.StillShared(shown,new List<MemberUsage>()).Count==0,"revocation removes member");
            Func<PromptItem,string,HashSet<string>> scopes=(item,name)=>UsageReport.Scope(
                new[]{new KeyValuePair<string,PromptItem>(name,item)},now.ToLocalTime());
            var original=scopes(recordItem,"A");
            Check(original.Count==1 && original.SetEquals(scopes(changed,"A")),"count change preserves grant");
            Check(!original.IsSubsetOf(scopes(changed,"B")) && !original.IsSubsetOf(scopes(a,"A")),"other peer or kind cannot renew grant");
            c=Build(task,a,recordItem).Cells.Single();
            Check(c.RunningKnown && c.Running==1 && !c.Info.Contains("private"),"task count without label");
            Check(c.Plan=="Sample" && c.Paid=="¥1,234 / $5" && c.Conversations==9,"monthly account");
            account.Plan="Other";record.Count++;
            c=Build(a,account.Item(),recordItem,record.Item()).Cells.Single();
            Check(c.Alert && c.Plan=="競合" && c.Paid=="競合" && c.Conversations==null,"conflicting monthly data");
            task.SharedUtc=now.AddMinutes(-31);
            Check(!Build(task).Cells.Single().RunningKnown,"stale task");
            task.SharedUtc=DateTime.MinValue;
            Check(!Build(task).Cells.Single().RunningKnown,"one-off task");
            var bill=new Bill{Provider="Grok",Month=month,Utc=now,Fee=27,Plan="Pro",Currency="USD"};
            c=Build(bill.Item()).Cells.Single();
            Check(c.Plan=="Pro" && c.Paid=="—","manual fee isn't a receipt");
            bill.Month=Activity.Period(now.ToLocalTime().AddMonths(-1));
            Check(Build(bill.Item()).Cells.Count==0,"old month");
            var bad=MemberUsage.Build(peer,new List<PromptItem>{fresh},1,now);
            Check(bad.Status=="要確認" && bad.Alert && bad.Cells.Count==1,"partial read");
            peer.Enabled=false;
            Check(Build(fresh).Status=="受け取り停止" && Build(fresh).Cells.Count==0,"disabled");
            peer.Enabled=true;peer.Folder="";
            Check(Build(fresh).Status=="受取先未設定" && Build(fresh).Cells.Count==0,"unconfigured");
            Check(MemberUsage.Build(null,null,0,now).Cells.Count==0,"missing");
            CheckGroupedWindows();
            CheckEncryptedRoundTrip();
            Console.WriteLine("Team usage: "+count+" checks passed.");
        }
    }
}
