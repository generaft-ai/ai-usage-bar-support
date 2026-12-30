using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;

namespace UsageSessions
{
    internal static class MonthlyTests
    {
        static int tests;
        static void Check(bool value){tests++;if(!value)throw new Exception("Monthly check "+tests);}
        static void Reject(Action action){bool caught=false;try{action();}catch(FormatException){caught=true;}Check(caught);}
        static KeyValuePair<string,PromptItem> Peer(PromptItem p){return new KeyValuePair<string,PromptItem>("自分",p);}
        static void Main()
        {
            var stamp=new DateTime(2025,2,10,9,0,0,DateTimeKind.Utc);
            var data=new Snapshot{Loaded=stamp.AddDays(10)};
            foreach(var i in new[]{0,1,1,2,3,4})data.Rows.Add(new Row{Provider="Codex",Id="private-id-"+i,
                Utc=i==4?stamp.AddMonths(-1):stamp.AddDays(i==0?0:1),Title="private-title"});
            data.Children.Add(data.Rows[4].Key);
            var local=Activity.Local(data);
            Check(local.Count==2 && local[0].Month=="2025-02" && local[0].Count==3 && local[0].Days==2);
            var act=local[0].Item();
            Check(!act.Text.Contains("private") && act.Session=="" && Sharing.Check(act)=="");
            Check(Activity.Parse(act).Count==3);
            foreach(var v in new[]{act.Text+"\n",act.Text.Replace("3 件","03 件"),act.Text.Replace("3 件","1 件"),
                act.Text.Replace("02","13"),act.Text.Replace("2025","2100"),act.Text.Replace("2025","0000"),
                act.Text.Replace("3 件","32 件").Replace("2 日","29 日")})
                Check(Sharing.Check(new PromptItem{Kind="activity",Provider=act.Provider,Utc=act.Utc,Text=v})!="");
            var bill=new Bill{Month="2025-02",Provider="Codex",Fee=20,Usage=null,Currency="USD",Budget=25,Utc=stamp.AddMonths(1)};
            var early=bill.Item();bill.Utc=bill.Utc.AddHours(1);bill.Usage=3;bill.Estimate=true;
            var latest=bill.Item();
            var p=new PromptItem{Provider="Codex",Kind="prompt",Text="hello",Utc=stamp};
            var q=new PromptItem{Provider="Codex",Kind="manual",Text="hello",Utc=stamp};
            var outside=new PromptItem{Provider="Codex",Kind="manual",Text="hello",Utc=stamp.AddMonths(1)};
            var shared=new[]{p,q,outside,early,latest,act,latest,p,act}.Select(Peer).ToList();
            var mine=new List<Bill>{new Bill{Provider="Codex",Month="2025-02",Currency="JPY",Fee=0}};
            var result=MonthlyRow.Build("2025-02",local,mine,shared);
            Check(result.Count==2 && result[0].Mine && result[0].Known==0 && result[0].Partial && result[0].Alert==-1);
            var row=result[1];
            Check(!row.Mine && row.Prompts==1 && row.Manual==1 && row.Activity.Count==3);
            Check(row.Bill.Currency=="USD" && row.Reported==20 && row.Estimate==3 && row.Known==23 && row.Alert==1);
            Check(row.BudgetText.Contains("残 2") && row.BudgetText.Contains("※"));
            Check(PromptCenter.TargetMonth(early)=="2025-02" && PromptCenter.TargetMonth(act)=="2025-02");
            row.Bill.Usage=0;Check(row.Alert==1);
            row.Bill.Usage=5;Check(row.Alert==2);
            row.Bill.Usage=5.000001m;Check(row.Alert==3 && row.BudgetText.Contains("超過"));
            row.Bill.Usage=0;row.Bill.Budget=0;Check(row.Alert==3);
            row.Bill.Fee=null;row.Bill.Usage=null;Check(row.Alert==-1 && !row.Known.HasValue);
            row.Bill.Usage=4;Check(row.Reported==null && row.Estimate==4);
            row.Bill.Estimate=false;Check(row.Reported==4 && row.Estimate==null);
            bill.Fee=1;shared.Add(Peer(bill.Item()));
            local[0].Count=4;shared.Add(Peer(local[0].Item()));
            row=MonthlyRow.Build("2025-02",local,mine,shared)[1];
            Check(row.Conflict && row.Bill==null && row.ActivityConflict && row.Activity==null && row.Known==null);
            shared.Clear();Check(MonthlyRow.Build("2025-02",local,mine,shared).Count==1);
            Check(BillEditor.Money("")==null && BillEditor.Money("0")==0 && BillEditor.Money("1.000001")==1.000001m);
            foreach(var s in new[]{"-1","1.0000001","5e-100","3,000","+3","12345678901"})Reject(()=>BillEditor.Money(s));
            string folder=Path.Combine(Path.GetTempPath(),"Sessions-Monthly-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,"sample.ai-share.json");
            try{
                Sharing.Export(file,new List<PromptItem>{act,latest});
                var text=File.ReadAllText(file);
                Check(!text.Contains("private") && !text.Contains("hello") && !text.Contains("sessionId"));
                var back=Sharing.Import(file);Check(back.Count==2 && back[0].Text==act.Text && Bill.Parse(back[1]).Fee==20);
            }finally{if(File.Exists(file))File.Delete(file);Directory.Delete(folder);}
            Console.WriteLine("Monthly reporting: "+tests+" checks passed.");
        }
    }
}
