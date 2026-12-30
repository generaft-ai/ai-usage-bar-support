using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace UsageSessions
{
    internal static class BillingTests
    {
        static int count;
        static void Check(bool condition,string name)
        {
            if (!condition) throw new Exception(name);
            count++;
        }
        static void Reject(Action action,string name)
        {
            try { action(); }
            catch (FormatException) { count++;return; }
            catch (IOException) { count++;return; }
            catch (ArgumentException) { count++;return; }
            throw new Exception("Accepted "+name);
        }
        static Bill Sample()
        {
            return new Bill {Provider="Sample AI",Plan="  テスト +  ",Month="2024-02",Currency="USD",Fee=0,
                Usage=23.004500m,Budget=9999999999.999999m,Estimate=true,
                Utc=new DateTime(2024,2,29,13,25,50,DateTimeKind.Utc).AddTicks(1)};
        }
        public static int Main()
        {
            var original=Thread.CurrentThread.CurrentCulture;
            string root=Path.Combine(Environment.CurrentDirectory,"billing-fixture-"+Guid.NewGuid().ToString("N"));
            try
            {
                Thread.CurrentThread.CurrentCulture=new CultureInfo("fr-FR");
                Run(root);
                Console.WriteLine("Billing: "+count+" checks passed");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine("Billing failed after "+count+" checks: "+e.Message);return 1; }
            finally
            {
                Thread.CurrentThread.CurrentCulture=original;
                if (Directory.Exists(root)) Directory.Delete(root,true);
            }
        }
        static void Run(string root)
        {
            var b=Sample();
            var item=b.Item();
            Check(item.Kind=="billing" && item.Session=="" && Sharing.Check(item)=="" && item.Text.Contains("23.0045") &&
                item.Text.Contains("（概算）"),"invariant canonical form");
            var x=Bill.Parse(item);
            Check(x.Plan=="テスト +" && x.Currency=="USD" && x.Provider==b.Provider && x.Month==b.Month &&
                x.Utc==b.Utc && x.Utc.Kind==DateTimeKind.Utc && x.Fee==0 && x.Usage==b.Usage && x.Budget==b.Budget &&
                x.Estimate && x.Item().Text==item.Text,"roundtrip");
            x.Usage=null;x.Budget=null;x.Plan=null;x.Currency="JPY";
            var free=Bill.Parse(x.Item());
            Check(free.Fee==0 && free.Usage==null && free.Budget==null && free.Plan=="" && !free.Estimate,"zero vs unknown");
            x.Fee=null;
            Reject(()=>x.Item(),"entirely empty record");
            x.Plan="未入力";
            Check(Bill.Parse(x.Item()).Plan==x.Plan,"literal placeholder as plan");
            x.Plan=new string('名',48);x.Usage=0.000001m;x.Estimate=false;
            Check(Bill.Parse(x.Item()).Usage==0.000001m && x.Item().Text.Contains("本人申告"),"small amount and plan limit");
            foreach (var bad in new[]{"",null,"202402","2024-2","2024-13","2024-00","0000-01"," 2024-02","2024-02\n"})
            {
                var v=Sample();v.Month=bad;Reject(()=>v.Item(),"invalid month");
            }
            foreach (var bad in new[]{-0.000001m,10000000000m,0.0000001m,Decimal.MaxValue})
            {
                var v=Sample();v.Fee=bad;Reject(()=>v.Item(),"invalid amount");
            }
            foreach (var bad in new[]{new string('a',49),"A\nB","A\tB","A\u2029B","A\u2066B","password=demo","abc@example.com"})
            {
                var v=Sample();v.Plan=bad;Reject(()=>v.Item(),"invalid plan");
            }
            foreach (var change in new Action<Bill>[] {v=>v.Currency="EUR",v=>v.Provider="bad/name",v=>v.Utc=DateTime.Now,
                v=>v.Utc=DateTime.UtcNow.AddDays(1),v=>v.Utc=DateTime.MinValue})
            {
                var v=Sample();change(v);Reject(()=>v.Item(),"invalid metadata");
            }
            foreach (var value in new[]{"00","01","1.00","1.","+1","-1","0.0000001","10000000000","1e2","１２","1,20"," 1",""})
            {
                var bad=b.Item();bad.Text=bad.Text.Replace("23.0045",value);
                Reject(()=>Bill.Parse(bad),"noncanonical decimal");
                Check(Sharing.Check(bad)!="","check noncanonical decimal");
            }
            foreach (string text in new[]{item.Text+"\n",item.Text.Replace("\n","\r\n"),item.Text.Replace("USD","usd"),
                item.Text.Replace("（概算）",""),item.Text.Replace("23.0045","未入力"),item.Text.Replace("月額料金","月間予算"),
                item.Text.Replace("テスト +"," テスト +"),item.Text.Replace("テスト +","secret=demo"),
                item.Text.Replace("通貨 USD","通貨 USD\n通貨 JPY"),item.Text.Replace("2024-02","2024-13")})
            {
                var bad=b.Item();bad.Text=text;
                Reject(()=>Bill.Parse(bad),"malformed payload");
                Check(Sharing.Check(bad)!="","check malformed payload");
            }
            var activity=new Activity {Provider=b.Provider,Utc=b.Utc,Month=b.Month,Count=8,Days=2}.Item();
            Check(Sharing.Check(activity)=="","valid activity");
            Reject(()=>Bill.Parse(activity),"wrong kind");
            var brokenActivity=new Activity {Provider=b.Provider,Utc=b.Utc,Month=b.Month,Count=1,Days=2}.Item();
            Check(Sharing.Check(brokenActivity)!="","invalid activity");
            Check(Bill.LoadAt(root).Count==0 && !Directory.Exists(root),"read has no side effects");
            Reject(()=>Bill.SaveAt("relative",b),"unsafe root");
            Bill.SaveAt(root,b);
            string path=Directory.GetFiles(root).Single(),json=File.ReadAllText(path);
            Check(Path.GetFileName(path)=="billing.json" && !json.Contains("session") && !json.Contains("invite") &&
                Bill.LoadAt(root).Single().Item().Text==item.Text,"local store");
            int errors;
            Check(Sharing.ReadPeer(new Peer{Name="test",Enabled=true,Folder=root},out errors).Count==0 && errors==0,
                "local store not shared");
            string target=Path.Combine(root,"snapshot"+Sharing.Extension);
            File.Copy(path,target);
            Reject(()=>Sharing.Import(target),"local store renamed as snapshot");
            File.Delete(target);
            var changed=Sample();changed.Provider="SAMPLE AI";changed.Fee=1;changed.Utc=b.Utc.AddSeconds(1);
            Reject(()=>Sharing.Export(target,new List<PromptItem>{item,changed.Item()}),"duplicate provider+month");
            Sharing.Export(target,new List<PromptItem>{item,activity});
            var shared=Sharing.Import(target);
            Check(shared.Count==2 && Bill.Parse(shared[0]).Utc==b.Utc && Activity.Parse(shared[1]).Count==8,
                "explicit selection roundtrip");
            string snapshot=File.ReadAllText(target);
            File.WriteAllText(target,snapshot.Replace("23.0045","23.004500"));
            Reject(()=>Sharing.Import(target),"tampered snapshot");
            Check(File.ReadAllText(path)==json,"imports never write the local billing store");
            Bill.SaveAt(root,changed);
            Check(Bill.LoadAt(root).Single().Fee==1,"upsert by provider+month");
            changed.Month="2024-01";Bill.SaveAt(root,changed);
            changed.Provider="Other";Bill.SaveAt(root,changed);
            Check(Bill.LoadAt(root).Count==3,"distinct keys");
            Bill.DeleteAt(root,"Other","2024-01");
            Bill.DeleteAt(root,b.Provider,"2024-01");
            Check(Bill.LoadAt(root).Single().Month==b.Month,"targeted delete");
            Bill.DeleteAt(root,b.Provider,b.Month);
            Check(Bill.LoadAt(root).Count==0 && Directory.GetFiles(root,"*.tmp").Length==0,"delete final item and atomic cleanup");
            int start=json.IndexOf('[',0)+1,end=json.LastIndexOf(']');
            string row=json.Substring(start,end-start);
            foreach (var bad in new[]{"","{}",json+"[]",json.Replace("\"version\":1","\"version\":2"),
                json.Replace("\"version\":1","\"version\":1,\"version\":1"),json.Replace("\"items\"","\"unknown\""),
                json.Replace("\"provider\"","\"provider\":\"extra\",\"prov\\u0069der\""),
                json.Replace("\"billing\"","\"manual\""),json.Replace(".0000001Z","Z"),json.Replace("23.0045","-1"),
                json.Insert(end,","+row.Replace("Sample AI","SAMPLE AI")),snapshot})
            {
                File.WriteAllText(path,bad);
                Reject(()=>Bill.LoadAt(root),"broken settings read");
                Reject(()=>Bill.SaveAt(root,b),"save over broken settings");
                Reject(()=>Bill.DeleteAt(root,b.Provider,b.Month),"delete from broken settings");
                Check(File.ReadAllText(path)==bad,"broken settings preserved");
            }
            File.WriteAllBytes(path,new byte[Sharing.MaxBytes+1]);
            Reject(()=>Bill.SaveAt(root,b),"oversized settings");
            Check(new FileInfo(path).Length==Sharing.MaxBytes+1,"oversized file preserved");
        }
    }
}
