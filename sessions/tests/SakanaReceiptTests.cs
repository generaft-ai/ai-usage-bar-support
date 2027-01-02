using System;
using System.IO;
using System.Linq;
using System.Reflection;
namespace UsageSessions{
    internal static class SakanaReceiptTests
    {
        static int n;
        static void Check(bool ok){if(!ok)throw new Exception("Sakana receipt check "+n);n++;}
        public static void Main(){
            var dir=Path.Combine(Path.GetTempPath(),"sakana-receipt-"+Guid.NewGuid().ToString("N"));
            typeof(Feeds).GetField("Root",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,dir);
            Check(Feeds.Root==dir && !Directory.Exists(dir));
            string key="local-fake-key-01",other="local-fake-key-02";
            string owner=SakanaApiLog.Identity(key);
            var now=DateTime.UtcNow;
            var unix=(long)(now-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
            var id=Guid.NewGuid();
            var token="AUB1 "+owner+" "+id.ToString("N")+" ";
            var line=token+unix.ToString(Activity.Iso)+" 1\n";
            try{
                string msg="{\"role\":\"user\",\"content\":\"hello\"}";
                string body="{\"model\":\"fugu\",\"messages\":["+msg+"],\"stream\":false}";
                Check(SakanaPair.Question(body)=="hello");
                foreach(string wrong in new[]{body.Replace("user","system"),body.Replace("false","true"),
                  body.Replace(msg,msg+","+msg),body.Replace("fugu","other"),body.Replace("stream","temperature"),
                  body.Replace("hello",""),body.Replace("hello","a\\u202eb"),body.Replace("hello",new String('q',2001))})
                    Check(SakanaPair.Question(wrong)==null);
                Check(!SakanaReceipt.Accept(line,null,now));
                Check(!SakanaReceipt.Accept(line,other,now));
                Check(!SakanaReceipt.Accept(line,key,now.AddMinutes(16)));
                Check(!SakanaReceipt.Accept(line,key,now.AddMinutes(-4)));
                Check(!SakanaReceipt.Accept(line+"extra",key,now));
                Check(!SakanaReceipt.Accept(line.Replace(id.ToString("N"),Guid.Empty.ToString("N")),key,now));
                Check(!Directory.Exists(dir));
                Check(SakanaReceipt.Accept(line,key,now));
                Check(SakanaReceipt.Accept(line,key,now));
                Check(SakanaReceipt.Accept(token+(unix+1).ToString(Activity.Iso)+" 1\n",key,now.AddSeconds(1)));
                Check(SakanaApiLog.ForOwner(owner).Count==1);
                Check(SakanaApiLog.ForOwner(SakanaApiLog.Identity(other)).Count==0);
                SakanaApiLog.Save(owner,id,now,true);
                var direct=SakanaApiLog.ForOwner(owner);
                Check(direct.Count==2 && direct.Select(x=>x.Id).Distinct().Count()==2);
                var local=new Snapshot();
                var report=UsageReport.Build(UsageReport.WithLocalHistory(local,direct),now.ToLocalTime(),false,null,false);
                report.DescribeApi(direct);
                Check(report.SakanaApiCount==2 && report.SakanaExternalCount==1 && report.SakanaChecks==2);
                Check(report.Current.Count==2 && report.Providers.Single().Name=="Sakana" && local.Rows.Count==0);
                foreach(string text in new[]{report.Csv(),UsageHtml.Render(report)}){
                    Check(text.Contains("Sakana 01 の API 会話 2 件（アプリ内 1 件、外部連携 1 件、うち動作確認 2 件）。"));
                    Check(!text.Contains(key) && !text.Contains(owner) && !text.Contains(id.ToString("N")));
                }
                Check(Directory.GetFiles(dir).Length==2);
                Console.WriteLine("External Sakana receipts: "+n+" offline checks.");
            }finally{
                foreach(string f in new[]{"sakana-api-clients-v1.bin","sakana-conversations-v1.bin"}){
                    var target=Path.Combine(dir,f);if(File.Exists(target))File.Delete(target);
                }
                if(Directory.Exists(dir))Directory.Delete(dir,false);
            }
        }
    }
}
