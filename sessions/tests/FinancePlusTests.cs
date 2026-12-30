using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Packaging;
using System.Text;
using Pair=System.Collections.Generic.KeyValuePair<string,UsageSessions.PromptItem>;

namespace UsageSessions
{
    internal static class FinancePlusTests
    {
        static int checks;
        static void Test(bool pass){checks++;if(!pass)throw new Exception("FinancePlus check "+checks);}
        static void MailMembers()
        {
            var now=new DateTime(2025,2,12,9,0,0,DateTimeKind.Utc);
            var account=new AccountData{Provider="Codex",Month="2025-02",Plan="Plus",Usd=8,PaidDay="2025-02-10",Stamp=now}.Item();
            var counts=new Activity{Provider="Codex",Month="2025-02",Count=6,Days=2,Utc=now}.Item();
            account.SharedUtc=counts.SharedUtc=now;
            var view=new MailView{Peer=new Peer{Name="招待 / Guest",Secret="encrypted",Enabled=true},Status="受信中"};
            view.Items.AddRange(new[]{account,counts});
            foreach(var kind in new[]{"billing","prompt","quota","task"})
                view.Items.Add(new PromptItem{Provider="Codex",Kind=kind,Utc=now,SharedUtc=now,Text="private"});
            var mail=new List<MailView>{view};
            var files=new[]{new Pair("招待 / Guest",account)};
            Func<List<Pair>> refresh=()=>FinanceDashboard.FinancePeers(files,mail,now);
            var rows=refresh();
            Test(rows.Count==3 && rows.Select(p=>p.Key).Distinct().Count()==2);
            Test(rows.Count(p=>p.Value.Kind=="activity")==1 && rows.Count(p=>p.Value.Kind=="account")==2);
            var report=MonthlyRow.Build("2025-02",new List<Activity>(),new List<Bill>(),rows);
            Test(report.Count==2 && report.Single(r=>r.Person==view.Peer.Name).Activity.Count==6);
            Test(report.Single(r=>r.Person==view.Peer.Name).Account.Usd==8);
            var lines=SpendReport.Build(new Snapshot(),now,now,new List<Bill>(),rows,new ReceiptCache(),new FinanceSettings());
            var invited=lines.Single(x=>x.Entry.Person==view.Peer.Name);
            Test(invited.Plan=="Plus" && invited.Dollar==8 && invited.Entry.Activity.Count==6);
            Test(FinanceExport.Comparison(now,lines).Count==1+lines.Count(x=>x.Entry.Mine));
            var changed=new Activity{Provider="Codex",Month="2025-02",Count=7,Days=3,Utc=now}.Item();
            changed.SharedUtc=now;view.Items[1]=changed;
            Test(Activity.Parse(refresh().Single(p=>p.Value.Kind=="activity").Value).Count==7);
            Test(FinanceDashboard.FinancePeers(files,mail,now.AddHours(25)).Count==1);
            Test(FinanceDashboard.FinancePeers(files,mail,now.AddMinutes(-2)).Count==3);
            Test(FinanceDashboard.FinancePeers(files,mail,now.AddMinutes(-2).AddTicks(-1)).Count==1);
            view.Status="共有終了";Test(refresh().Count==1);
            view.Status="受信中";view.Errors=1;Test(refresh().Count==1);
            view.Errors=0;view.Peer.Enabled=false;Test(refresh().Count==1);
            view.Peer.Enabled=true;mail.Clear();Test(refresh().Count==1);
        }
        static DollarRate Quote(string xml)
        {
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(xml)))return DollarRate.Read(stream,new DateTime(2025,2,28));
        }
        static bool Rejected(string xml){try{Quote(xml);return false;}catch(FormatException){return true;}catch(System.Xml.XmlException){return true;}}
        static void Main()
        {
            string xml="<Cube xmlns='http://www.ecb.int/vocabulary/2002-08-01/eurofxref'><Cube time='2025-02-28'><Cube currency='USD' rate='1.2'/><Cube currency='JPY' rate='180'/></Cube></Cube>";
            var rate=Quote(xml);
            Test(rate.Value==150 && rate.ECB);
            Test(Rejected(xml.Replace("2025-02-28","2025-02-12")));
            Test(Rejected(xml.Replace("1.2","0")));
            Test(Rejected(xml.Replace("JPY","USD")));
            Test(Rejected("<!DOCTYPE a>"+xml));
            Test(Rejected(xml.Replace("eurofxref","other")));
            Test(Rejected(xml.Replace("180","-10")));
            var monthly=new Renewal{AI="Codex",Day="2025-01-31",Every=1};
            var feb=new DateTime(2025,2,1);
            Test(monthly.Next(feb)==new DateTime(2025,2,28));
            Test(monthly.Next(feb.AddMonths(1))==new DateTime(2025,3,31));
            Test(new Renewal{AI="Codex",Day="2025-01-15"}.Next(feb)==null);
            Test(new Renewal{AI="Codex",Day="2024-02-29",Every=12}.Next(feb)==new DateTime(2025,2,28));
            var sample=new Snapshot();
            var stamp=new DateTime(2025,2,12,9,0,0,DateTimeKind.Utc);
            foreach(var i in new[]{0,0,1,2})sample.Rows.Add(new Row{Provider="Codex",Id="T"+i,Utc=stamp,State="完了",Detail=i==2?"中止":""});
            sample.Children.Add(sample.Rows[2].Key);
            var receipts=new ReceiptCache{Updated=stamp.AddDays(17)};
            receipts.Items.Add(new Receipt{Provider="Codex",Currency="USD",Day=feb.AddDays(-1),Plan="Plan",Amount=20});
            receipts.Items.Add(new Receipt{Provider="Codex",Currency="USD",Day=feb.AddDays(27),Plan="Plan",Amount=20});
            var data=new FinanceSettings();
            var bills=new List<Bill>();
            var peers=new List<Pair>();
            Func<List<SpendLine>> report=()=>SpendReport.Build(sample,feb,feb.AddDays(27),bills,peers,receipts,data);
            Func<SpendLine> line=()=>report().Single(x=>x.Entry.Mine && x.Entry.Provider=="Codex");
            var item=line();
            Test(item.Done==1 && item.Entry.Activity.Count==2 && item.Low && !item.Duplicate);
            var history=new Snapshot();
            // First item wins ties. A later update moves a record to a new month.
            history.Rows.Add(new Row{Provider="Codex",Id="one",Utc=stamp,State="完了"});
            history.Rows.Add(new Row{Provider="Codex",Id="one",Utc=stamp,State="待機"});
            history.Rows.Add(new Row{Provider="Codex",Id="two",Utc=stamp,State="完了"});
            history.Rows.Add(new Row{Provider="Codex",Id="two",Utc=stamp.AddMonths(1),State="待機"});
            history.Rows.Add(new Row{Provider="Codex",Id="three",Utc=stamp.AddDays(-1),State="完了",Detail="本人指定で中止"});
            var totals=Activity.Local(history);
            Test(totals.Count==2 && totals[0].Month=="2025-03" && totals[0].Completed==0 && totals[0].Count==1);
            Test(totals[1].Count==2 && totals[1].Completed==1 && totals[1].Days==2);
            Test(Activity.Parse(totals[1].Item()).Completed==0);
            var march=SpendReport.Build(history,feb.AddMonths(1),feb.AddMonths(1),bills,peers,receipts,data);
            Test(march.Single(x=>x.Entry.Provider=="Codex").Done==0 && march.Single(x=>x.Entry.Provider=="Kimi").Done==null);
            Test(item.NextDollar==20 && item.PreviousDollar==20 && item.RenewalDay==new DateTime(2025,3,31));
            Test(item.Equivalent(rate)=="約 ¥3,000");
            Test(SpendLine.SumYen(new List<SpendLine>{item,new SpendLine{Yen=200}},false,rate)=="約 ¥3,200");
            Test(SpendLine.SumYen(new List<SpendLine>(),true,rate)=="—");
            Test(report().First(x=>x.Entry.Provider=="Kimi").Paid=="—");
            Test(!SpendReport.Build(sample,feb,feb.AddDays(18),bills,peers,receipts,data).Any(x=>x.Low));
            receipts.Items.Add(receipts.Items.Last());
            Test(line().Duplicate && line().Dollar==40 && line().NextDollar==null);
            bills.Add(new Bill{Provider="Codex",Currency="JPY",Fee=100,Usage=3.25m,Estimate=true,Month="2025-02",Plan=" =1+2"});
            Test(line().NextYen==103.25m && line().NextDollar==null && line().Yen==null);
            monthly.Ignore=true;data.Dates.Add(monthly);
            Test(line().Forecast=="—" && line().RenewalDay==new DateTime(2025,3,31));
            monthly.Ignore=false;monthly.Every=12;
            Test(line().Forecast=="—" && line().RenewalDay==new DateTime(2026,1,31));
            var a=new AccountData{Provider="Codex",Month="2025-02",Plan="Test",Usd=8,PaidDay="2025-02-10",Stamp=stamp};
            peers.Add(new Pair("自分",a.Item()));
            var other=report().Single(x=>!x.Entry.Mine);
            Test(other.Dollar==8 && other.Done==null && other.Unknown && !other.Low && !other.RenewalDay.HasValue);
            a.Usd=12;peers.Add(new Pair("自分",a.Item()));other=report().Single(x=>!x.Entry.Mine);
            Test(other.Issue && other.Dollar==null && other.NextDollar==null);
            var export=FinanceExport.Records("2025-02",bills,receipts,rate);
            Test(export.Count==4 && export[1][7]==null && export[3][6]==null);
            string csv=Encoding.UTF8.GetString(FinanceExport.Csv(export));
            Test(csv.StartsWith("\uFEFF") && csv.Contains("\"' =1+2\"") && !csv.Contains("Test"));
            using(var file=new MemoryStream(FinanceExport.Excel(export)))
            using(var package=Package.Open(file,FileMode.Open,FileAccess.Read)){
                var part=package.GetPart(new Uri("/xl/worksheets/sheet1.xml",UriKind.Relative));
                using(var reader=new StreamReader(part.GetStream())){
                    var sheet=reader.ReadToEnd();
                    Test(sheet.Contains("=1+2") && !sheet.Contains("<f>") && sheet.Contains("<v>3000</v>") && sheet.Contains("A1:O4"));
                }
            }
            var comparison=FinanceExport.Comparison(feb,report());
            Test(comparison.Count==report().Count(x=>x.Entry.Mine)+1 && comparison.All(row=>row.Length==21));
            var local=comparison.Skip(1).Single(row=>(string)row[1]=="Codex");
            Test((decimal)local[5]==40m && (decimal)local[9]==1m && (decimal)local[12]==40m && (string)local[13]=="2025-03");
            Test(!Encoding.UTF8.GetString(FinanceExport.Csv(comparison)).Contains("Test"));
            using(var file=new MemoryStream(FinanceExport.Excel(comparison,true)))
            using(var package=Package.Open(file,FileMode.Open,FileAccess.Read)){
                var part=package.GetPart(new Uri("/xl/worksheets/sheet1.xml",UriKind.Relative));
                using(var reader=new StreamReader(part.GetStream())){
                    string sheet=reader.ReadToEnd();
                    Test(sheet.Contains("A1:U"+comparison.Count) && sheet.Contains("更新日単価") && !sheet.Contains("<f>"));
                }
            }
            monthly.Every=1;monthly.Average=true;
            bills.Clear();receipts.Items.RemoveAt(2);
            receipts.Items.Add(new Receipt{Provider="Codex",Currency="USD",Day=new DateTime(2024,12,31),Amount=15,Plan="Plan"});
            Test(line().NextDollar==17.5m && line().Reason.Contains("2024-12 ～ 2025-01") && line().Dollar==20);
            var later=SpendReport.Build(sample,feb,feb.AddMonths(1),bills,peers,receipts,data).First(x=>x.Entry.Mine && x.Entry.Provider=="Codex");
            Test(later.NextDollar==18.33m && later.Reason.Contains("2025-02"));
            receipts.Items[2].Plan="Old";
            Test(line().NextDollar==20 && line().Reason.Contains("通常予測"));
            receipts.Items[2].Plan="Plan";receipts.Items[2].Currency="JPY";
            Test(line().NextDollar==20 && line().NextYen==null);
            receipts.Items[2].Currency="USD";receipts.Items[2].Day=new DateTime(2024,12,15);
            Test(line().NextDollar==20 && line().Reason.Contains("通常予測"));
            receipts.Items.Add(new Receipt{Provider="Codex",Currency="JPY",Day=feb.AddDays(24),Amount=500,Plan="Other"});
            Test(line().MultiplePlans && !line().Duplicate && line().Forecast=="—");
            receipts.Items.RemoveAt(3);
            foreach(var n in new[]{0,1,2})bills.Add(new Bill{Provider="Codex",Currency="USD",Fee=10,Usage=n==0?30:n==1?3:6,Month=Activity.Period(feb.AddMonths(-n)),Plan="Plan"});
            Test(line().NextDollar==14.5m && line().Reason.Contains("従量平均") && line().Dollar==20);
            bills[2].Estimate=true;
            Test(line().NextDollar==40 && line().Reason.Contains("通常予測"));
            bills[2].Estimate=false;bills[2].Fee=11;
            Test(line().NextDollar==40);
            bills[2].Fee=10;monthly.Ignore=true;
            Test(line().Forecast=="—");
            monthly.Ignore=false;monthly.Average=false;
            Test(line().NextDollar==40 && !line().Reason.Contains("従量平均"));
            MailMembers();
            Console.WriteLine("FinancePlus: "+checks+" checks passed.");
        }
    }
}
