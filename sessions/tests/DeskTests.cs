using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using System.Collections.Generic;
namespace UsageSessions {
 internal static class DeskTests {
    static int n;
    static void Check(bool ok){n++;if(!ok)throw new Exception("Desk test "+n);}
    static int Main(string[] args){
        // Only the test exe acts as an offline fake child. No provider is invoked.
        if(args.Length>0){
            Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
            var question=args.Contains("--prompt-file")?File.ReadAllText("request.txt"):Console.In.ReadToEnd();
            if(question=="wait"){Thread.Sleep(20000);return 2;}
            if(question=="fail")return 4;
            if(question=="limited"){Console.Error.WriteLine("API Error: 429 quota");return 6;}
            if(args.Contains("--input-format")){
                if(!question.Contains("\"event\":\"user\""))return 5;
                Console.WriteLine("{\"event\":\"result\",\"result\":{\"status\":\"SUCCESS\",\"response\":\"応答\"}}");
            }else Console.Write(question);
            return 0;
        }
        var published=new DeskConfig();
        published.History["test"]=new List<MeterPoint>{new MeterPoint{Left=37}};
        var sampled=published.ForSampling();
        sampled.History["test"].Clear();
        sampled.History.Remove("test");
        Check(published.History["test"].Single().Left==37);
        DateTime now=DateTime.UtcNow;
        var d=new DeskConfig{Quiet=false};var s=new Snapshot();
        var r=new Row{Provider="Kimi",Id="desktop:test1",State="要確認",Title="sample",Utc=now};
        var other=new Row{Provider="Kimi",Id="desktop:test2",State="要確認",Title="sample",Utc=now};
        s.Rows.AddRange(new[]{r,other});
        Desk.MarkRows(d,new[]{r},"完了","検証","終了（中止）");Desk.Apply(d,s);
        Check(r.State=="完了"&&r.Detail.Contains("中止"));Check(other.State=="要確認");
        r.State="要確認";r.Utc=now.AddSeconds(1);Desk.Apply(d,s);Check(r.State=="要確認");
        r.Utc=now;r.State="作業中";Desk.Apply(d,s);Check(r.State=="作業中");
        Desk.MarkRows(d,new[]{r},"",null,"");Check(d.Marks[r.Key].Project=="検証"&&d.Marks[r.Key].Status=="");
        var q=new Quota{Provider="Kimi",Label="週間",Remaining=80,Detail="Kimi /usage",Utc=now.AddMinutes(-20)};
        Check(Desk.Sample(d,new[]{q},now));Check(!Desk.Sample(d,new[]{q},now));
        q.Utc=now.AddMinutes(-10);q.Remaining=70;Desk.Sample(d,new[]{q},now);
        Check(Desk.Estimate(d,q,now)=="観測中");
        q.Utc=now;q.Remaining=60;Desk.Sample(d,new[]{q},now);Check(Desk.Estimate(d,q,now).Contains("1.0"));
        q.Utc=now.AddMinutes(1);q.Remaining=95;Desk.Sample(d,new[]{q},now);Check(Desk.Estimate(d,q,now)=="観測中");
        q.Detail="手動入力";Check(!Desk.Usable(q,now));q.Detail="JSON";Check(!Desk.Usable(q,now));
        d.Quiet=true;Check(Desk.Silent(d,22));Check(Desk.Silent(d,7));Check(!Desk.Silent(d,8));d.Quiet=false;
        var w=new Watch();s.Rows.Remove(other);
        Check(w.Step(s,d,now)=="");Check(w.Step(s,d,now.AddMinutes(16)).Contains("更新停止"));
        Check(w.Step(s,d,now.AddMinutes(17))=="");r.State="完了";Check(w.Step(s,d,now.AddMinutes(18)).Contains("応答"));
        Check(w.Step(s,d,now.AddMinutes(19))=="");
        r.State="要確認";for(int i=0;i<3;i++){r.Utc=now.AddMinutes(i+20);w.Step(s,d,r.Utc);}
        Check(w.Problems[r.Key].Contains("3回"));w.Step(s,d,now.AddHours(2));Check(!w.Problems[r.Key].Contains("3回"));
        Check(Route.Guard("hello world")=="");Check(Route.Guard("foo@example.invalid")!="");Check(Route.Guard("090-0000-0000")!="");
        Check(Route.Guard("api_key=example")!="");Check(Route.Guard("/login")!="");Check(Route.Guard("AUBK1."+new string('X',50))!="");
        Check(Route.Score(0,"実装",0,true,0)<0);Check(Route.Score(0,"実装",82,true,0)>Route.Score(1,"実装",82,true,0));
        Check(SakanaDispatch.Parse("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"answer\"}}]}")=="answer");
        Check(SakanaDispatch.Parse("{\"choices\":[]}")=="");
        string dir=Path.Combine(Path.GetTempPath(),"desk-"+Guid.NewGuid().ToString("N"));
        string f=Path.Combine(dir,"tmp.bin");
        try{
            string plain=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(d);
            Desk.Write(f,Desk.Seal(plain));Check(Desk.Load(f).Marks[r.Key].Project=="検証");
            var v=File.ReadAllBytes(f);Check(!Encoding.UTF8.GetString(v).Contains("検証"));v[v.Length/2]^=1;
            bool bad=false;try{Desk.Unseal(v);}catch{bad=true;}Check(bad);
        }finally{if(File.Exists(f))File.Delete(f);if(Directory.Exists(dir))Directory.Delete(dir);}
        string fake=System.Reflection.Assembly.GetExecutingAssembly().Location;
        foreach(string ai in Feeds.Sources.Where(x=>x!="Sakana")){
            var a=Dispatch.Prepare(ai,"試験","テスト","応答","batch");
            string note;
            Check(!Dispatch.Args(ai).Contains("応答"));Check(Dispatch.Run(fake,a,()=>false,out note)=="応答");
            Check(Dispatch.Run(fake,a,()=>true,out note)=="");
        }
        string msg;
        Check(Dispatch.Run(fake,Dispatch.Prepare("Codex","r","","fail","g"),()=>false,out msg)==""&&msg.Contains("4"));
        Check(Dispatch.Run(fake,Dispatch.Prepare("Codex","r","","limited","g"),()=>false,out msg)=="" && msg==Dispatch.Limit);
        Check(!Dispatch.LimitError("the answer was 429 pages"));Check(!Dispatch.LimitError("HTTP 403"));Check(Dispatch.LimitError("usage_limit_reached"));
        var after=DateTime.UtcNow.AddMilliseconds(500);
        Check(Dispatch.Run(fake,Dispatch.Prepare("Codex","r","","wait","g"),()=>DateTime.UtcNow>after,out msg)=="");
        Check(DateTime.UtcNow<after.AddSeconds(4));
        TestKimiCountdown(now);
        TestContinuity(now);
        Console.WriteLine("DeskTests passed "+n);return 0;
    }
    static void TestKimiCountdown(DateTime now){
        var d=new DeskConfig{Quiet=false};
        var watch=new Watch();
        var windows=new Kimi.MainWindows();
        Func<int,int,int,string,List<Quota>> read=(seconds,used,minutes,stamp)=>{
            var list=Kimi.Parse("Plan usage\n5h limit ██ "+used+"% used (resets in "+minutes+"m)",now.AddSeconds(seconds));
            windows.Observe(list,stamp);
            return list;
        };
        var first=read(0,75,125,"profileA");
        var second=read(619,88,115,"profileA");
        var third=read(1222,95,104,"profileA");
        var ids=new[]{first,second,third}.Select(list=>Kimi.Period(list.Single())).ToList();
        Check(ids[0]!=null && ids.Distinct().Count()==1);
        foreach(var list in new[]{first,second,third}){
            var s=new Snapshot();
            s.Quotas.AddRange(list);
            var item=list.Single();
            Check(Desk.Sample(d,list,item.Utc));
            Check(watch.Step(s,d,item.Utc).Contains("残量")== (list==second));
        }
        var latest=third.Single();
        var history=d.History[Desk.Name(latest)];
        Check(history.Count==3 && history.Last().Reset==latest.ResetUtc.Ticks && history.First().Reset!=history.Last().Reset);
        Check(Desk.Hours(d,latest,latest.Utc).HasValue);
        var recent=read(1253,95,104,"profileA").Single();
        Check(!Desk.Sample(d,new[]{recent},recent.Utc) && Desk.Hours(d,recent,recent.Utc).HasValue);
        var switched=read(1254,95,104,"profileB").Single();
        Check(Kimi.Period(switched)!=ids[0] && Desk.Sample(d,new[]{switched},switched.Utc) && history.Count==1);
        var recovered=read(1255,10,104,"profileB").Single();
        Check(Kimi.Period(switched)!=Kimi.Period(recovered));
        var moved=read(1315,12,104,"profileB").Single();
        Check(Kimi.Period(moved)!=Kimi.Period(recovered));
        windows.Observe(new List<Quota>(),"profileB");
        Check(Kimi.Period(read(1316,12,104,"profileB").Single())!=Kimi.Period(moved));
        Check(Kimi.Period(read(1317,12,104,null).Single())!=Kimi.Period(read(1318,12,104,null).Single()));
        var separate=Kimi.Parse("Plan usage\n5h limit ██ 12% used (resets in 104m)",now);
        Check(Kimi.Period(separate.Single())==null);
        foreach(var suffix in new[]{"resets in 7m 20s","resets at 2027-01-01T02:00:00Z",""}){
            var exact=Kimi.Parse("Plan usage\n5h limit ██ 12% used "+suffix,new DateTime(2027,1,1,0,0,0,DateTimeKind.Utc));
            windows.Observe(exact,"profileA");
            Check(Kimi.Period(exact.Single())==null);
        }
        var chinese=Kimi.Parse("套餐用量\n每周限额 ██ 已用 54% 1天2小时4分钟后重置",now);
        windows.Observe(chinese,"profileA");
        Check(Kimi.Period(chinese.Single())!=null);
    }
    static void TestContinuity(DateTime now){
        var d=new DeskConfig{Quiet=false};
        var s=new Snapshot();
        var a=new Quota{Provider="Claude Code",Label="週間",Detail="Claude Code /usage",Utc=now,Remaining=5};
        var b=new Quota{Provider="Codex",Label="5時間",Detail="Codex",Utc=now,Remaining=78};
        s.Quotas.AddRange(new[]{a,b});
        var job=Dispatch.Prepare(a.Provider,"テスト","例","本文","group");
        Check(Continuity.Choose(job,b.Provider,s,d,now) && job.Provider==b.Provider && job.Input=="本文");
        Check(job.Backup==null && job.Decision.Contains("だけに送信"));
        var j=Dispatch.Prepare(a.Provider,"テスト","例","元の本文","group");
        a.Utc=now.AddMinutes(-21);Check(!Continuity.Choose(j,b.Provider,s,d,now));
        a.Utc=now;a.Detail="JSON";Check(!Continuity.Choose(j,b.Provider,s,d,now));
        a.Detail="手動入力";Check(!Continuity.Choose(j,b.Provider,s,d,now));
        a.Detail="Claude Desktop の利用履歴";Check(!Continuity.Choose(j,b.Provider,s,d,now));
        a.Detail="Claude Code /usage";b.Utc=now.AddMinutes(-21);bool rejected=false;
        try{Continuity.Choose(j,b.Provider,s,d,now);}catch(InvalidOperationException){rejected=true;}
        Check(rejected && j.Provider==a.Provider);
        b.Utc=now;b.Remaining=9;rejected=false;
        try{Continuity.Choose(j,b.Provider,s,d,now);}catch(InvalidOperationException){rejected=true;}
        Check(rejected && j.Provider==a.Provider);
        b.Remaining=94;a.Remaining=80;
        var watch=new Watch();watch.Step(s,d,now.AddMinutes(-21));
        for(int i=2;i>=0;i--){a.Utc=now.AddMinutes(-10*i);a.Remaining=30+20*i;Desk.Sample(d,s.Quotas,now);}
        Check(Desk.Hours(d,a,now)==.25);
        Check(watch.Step(s,d,now).Contains("1時間以内"));
        Check(watch.Step(s,d,now.AddSeconds(2))=="" && watch.Risks.Contains(a.Provider));
        Check(Continuity.Choose(j,b.Provider,s,d,now));
        a.ResetUtc=now.AddMinutes(10);Check(!Continuity.AtRisk(a,d,now));
        var row=new Row{Id="stub",Title="題名",State="作業中",Utc=now,Provider=a.Provider};
        s.Rows.Add(row);watch.Step(s,d,now);
        row.State="要確認";row.Detail="履歴に許可の要求";
        Check(watch.Step(s,d,now).Contains("承認"));
        for(int k=1;k<=4;k++){row.Utc=now.AddMinutes(k);Check(watch.Step(s,d,row.Utc)=="");}
        Check(watch.Anomalies.Count==0);
        row.Detail="エラー";Check(watch.Step(s,d,row.Utc).Contains("要確認"));
        d.NotifyApproval=false;row.Detail="承認待ち";Check(watch.Step(s,d,row.Utc)=="");
        Continuity.SetMemo(d,row,"見積もり完了");Check(Continuity.Memo(d,row)=="見積もり完了");
        var prior=new Assignment{Input=new string('依',8000),Output="応答"+new string('答',23998)};
        var seed=Continuity.Seed(row,prior,Continuity.Memo(d,row));
        Check(seed.Contains("見積もり完了") && seed.Contains("応答答") && Route.Guard(Route.Compose("テスト",seed))=="");
        rejected=false;try{Continuity.SetMemo(d,row,"password=test");}catch(ArgumentException){rejected=true;}
        Check(rejected && d.Notes.Count==1);
        Continuity.SetMemo(d,row,"");Check(d.Notes.Count==0);
        var report=Continuity.Report(new[]{job,j,prior});
        Check(!report.Contains("元の本文") && report.Contains("応答") && report.Contains("だけに送信"));
        var restored=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<DeskConfig>("{\"Alerts\":false}");
        Check(!restored.Alerts && restored.NotifyApproval && restored.Notes.Count==0);
        foreach(var provider in Feeds.Sources)Check(new Uri(ReviewForm.Pricing(provider)).Scheme=="https");
    }
 }
}
