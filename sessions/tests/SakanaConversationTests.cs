using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
namespace UsageSessions{
    internal static class SakanaConversationTests{
        static int count;
        static void Test(bool yes){if(!yes)throw new Exception("Sakana conversation check "+count);count++;}
        [STAThread] public static void Main(){
            var dir=Path.Combine(Path.GetTempPath(),"sakana-check-"+Guid.NewGuid().ToString("N"));
            typeof(Feeds).GetField("Root",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,dir);
            Test(Feeds.Root==dir && !Directory.Exists(dir));
            string path=Path.Combine(dir,"sakana-conversations-v1.bin");
            try{
                string a="fixture-owner-one",b="fixture-owner-two",selected=a;
                string owner=SakanaApiLog.Identity(a),other=SakanaApiLog.Identity(b);
                int sends=0;
                bool allowed=true;
                var chat=new SakanaConversation(()=>selected,key=>allowed,(key,bytes)=>{
                    sends++;return "example-answer";
                });
                Test(SakanaUsage.Subscription("{\"billing_mode\":\"subscription\",\"window_seconds\":18000}"));
                foreach(var value in new[]{"{}","{\"billing_mode\":\"payasyougo\",\"window_seconds\":18000}",
                    "{\"billing_mode\":\"subscription\",\"billing_mode\":\"subscription\",\"window_seconds\":18000}"})
                    Test(!SakanaUsage.Subscription(value));
                Test(chat.Send("hello",true)==null && sends==0);
                Test(chat.Ready());selected=b;
                Test(chat.Send("hello",true)==null && sends==0);
                selected=a;allowed=false;
                Test(chat.Ready() && chat.Send("hello",true)==null && sends==0);
                allowed=true;
                Test(chat.Ready() && chat.Send("",true)==null && sends==0);
                Test(chat.Ready() && chat.Send("private-question",true)=="example-answer" && sends==1);
                Test(chat.Send("private-question",true)==null && sends==1);
                Test(chat.Ready() && chat.Send("continue",false)==null && sends==1);
                Test(chat.Ready() && chat.Send("continue",true)=="example-answer" && sends==2);
                Test(chat.Turns==2 && chat.Error=="");
                selected=b;Test(!chat.Ready());
                Test(SakanaApiLog.ForOwner(other).Count==0 && SakanaApiLog.ForOwner(owner).Count==1);
                var stored=Desk.Unseal(File.ReadAllBytes(path));
                foreach(var value in new[]{a,"private-question","example-answer","continue"})Test(!stored.Contains(value));
                var one=new SakanaConversation(()=>b,key=>true,(key,bytes)=>null);
                Test(one.Ready() && one.Send("failed",false)==null && SakanaApiLog.ForOwner(other).Count==0);
                var id=Guid.NewGuid();
                SakanaApiLog.Save(owner,id,DateTime.UtcNow.AddMonths(-1),false);
                SakanaApiLog.Save(owner,id,DateTime.UtcNow,false);
                SakanaApiLog.Save(owner,id,DateTime.UtcNow.AddMonths(-2),false);
                var rows=SakanaApiLog.ForOwner(owner);
                Test(rows.Count==2);
                var data=new Snapshot();
                var report=UsageReport.Build(UsageReport.WithLocalHistory(data,rows),DateTime.Today,false,null,false);
                report.DescribeApi(rows);
                Test(data.Rows.Count==0 && report.Current.Count==2 && report.SakanaApiCount==2 && report.SakanaChecks==1);
                Test(report.Providers.Single().Name=="Sakana" && report.Csv().Contains("Sakana 01 の API 会話 2 件"));
                Test(UsageHtml.Render(report).Contains("うち動作確認 1 件"));
                Test(!report.Csv().Contains(owner) && !UsageHtml.Render(report).Contains(id.ToString("N")));
                using(var f=new SakanaConversationForm()){
                    Test(f.Controls.OfType<Button>().Single(x=>x.Text=="送信内容を確認").Enabled==false);
                }
                using(var f=new UsageReportForm(()=>data)){
                    Test(f.Controls.OfType<Button>().Count(x=>x.Text=="Sakana 01 で会話")==1);
                }
                File.WriteAllBytes(path,new byte[]{1,2,3});
                var corrupt=new SakanaConversation(()=>a,key=>true,(key,bytes)=>{sends++;return "bad";});
                Test(corrupt.Ready() && corrupt.Send("hello",false)==null && sends==2);
                Test(new FileInfo(path).Length==3);
                Console.WriteLine("Sakana 01 conversations: "+count+" offline checks. No requests.");
            }finally{
                if(File.Exists(path))File.Delete(path);
                if(Directory.Exists(dir))Directory.Delete(dir,false);
            }
        }
    }
}
