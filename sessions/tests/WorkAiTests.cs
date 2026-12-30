using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace UsageSessions
{
    internal static class WorkAiTests
    {
        static int n;
        static void Test(bool ok,string label){if(!ok)throw new Exception(label);n++;}
        static void Invalid(Action f){try{f();}catch(FormatException){n++;return;}throw new Exception("invalid record accepted");}
        static void Pressless(Form f,params string[] labels){
            using(f){
                var buttons=f.Controls.OfType<Button>().Select(b=>b.Text).ToArray();
                foreach(var text in labels)Test(buttons.Contains(text),text);
            }
        }
        [STAThread] static void Main(){
            string temp=Path.Combine(Path.GetTempPath(),"sessions-work-tests-"+Guid.NewGuid().ToString("N"));
            var root=typeof(Feeds).GetField("Root",BindingFlags.Static|BindingFlags.NonPublic);
            root.SetValue(null,temp);
            Test(!Directory.Exists(temp) && Feeds.Root==temp,"isolated");
            string path=Path.Combine(temp,"work-ai-v1.bin");
            try{
                Test(WorkAi.Current.Default=="" && WorkAi.Current.Entries.Count==0,"opt-in");
                Test(WorkAi.Site(true)=="https://m365.cloud.microsoft/chat","M365");
                Test(WorkAi.Site(false)=="https://gemini.google.com/app","Gemini");
                Test(new Uri(WorkAi.Admin(false)).Host=="admin.google.com" && new Uri(WorkAi.Admin(true)).Host=="admin.microsoft.com","official admin sites");
                Test(WorkAi.Guard("文章をわかりやすく書き直してください。")=="","normal draft");
                foreach(string bad in new[]{"","\t",new string('a',8001),"顧客番号： 123456","AIza"+new string('x',35),"ya29."+new string('z',30)})Test(WorkAi.Guard(bad)!="","guard");
                var orig=WorkAi.Current;
                Invalid(()=>WorkAi.Update(d=>d.Default="other"));
                WorkAi.Update(d=>d.Default=WorkAi.Copilot);
                Test(orig.Default=="" && WorkAi.Read(path).Default==WorkAi.Copilot,"saved selection");
                var now=DateTime.Now;
                WorkAi.Record(true,false,null);WorkAi.Record(false,false,null);WorkAi.Record(false,true,317);
                var saved=WorkAi.Read(path);
                Test(saved.Entries.Count==3 && saved.Entries[2].Tokens==317,"roundtrip");
                Invalid(()=>WorkAi.Next(saved,d=>d.Entries.Add(d.Entries[0])));
                Invalid(()=>WorkAi.Record(true,true,100));
                Invalid(()=>WorkAi.Record(false,false,100));
                Test(WorkAi.Read(path).Entries.Count==3,"transaction");
                var snap=new Snapshot{Loaded=now};
                saved.Merge(snap);snap.PrepareList();
                Test(snap.Rows.Count==3 && snap.Rows.Count(x=>x.State=="完了")==1,"work rows");
                Test(snap.MonthCount(WorkAi.Copilot,now)==1 && snap.MonthCount(WorkAi.Gemini,now)==2,"home counts");
                var r=UsageReport.Load(snap,now,false);
                Test(r.Current.Count==3 && r.Current.Tools==2 && r.Current.People==1,"usage counts");
                foreach(string ai in new[]{WorkAi.Gemini,WorkAi.Copilot})
                    Test(r.Csv().Contains(ai) && UsageHtml.Render(r).Contains(ai),"allowed service");
                var admin=new WorkImport{ReadUtc=DateTime.UtcNow.Ticks,File=Path.Combine(temp,"private.csv"),
                    Summary=WorkUsageCsv.Parse("User name,Prompts submitted (any app),Active Days,Last activity date (UTC)\r\nsecret1,14,2,2026-02-13\r\nsecret2,0,0,\r\n",true)};
                WorkAi.Update(d=>d.Set(true,admin));
                var read=WorkAi.Read(path);
                Test(read.Google==null && read.Microsoft.Summary.Rows==2 && read.Microsoft.Summary.Active==1 && read.Microsoft.Summary.Interactions==14,"aggregate only");
                string export=WorkAi.AdminCsv(true,read.Microsoft);
                Test(WorkAi.Guard(export)=="","administrative consultation text");
                Test(WorkAi.Guard(WorkConsult.Summary(UsageReport.Demo()))=="","individual consultation text");
                Test(WorkConsult.Summary(r).Contains("Gemini") && !WorkConsult.Summary(r).Contains(saved.Entries[0].Id),"prompt is aggregate only");
                Test(export.Contains("2026-02-13") && !export.Contains("secret") && !export.Contains("private.csv"),"export metadata");
                Test(!new JavaScriptSerializer().Serialize(read).Contains("secret"),"no raw records");
                Test(!File.ReadAllText(path).Contains("private.csv"),"encrypted path");
                Test(UsageReport.Load(snap,now,false).Current.Count==3,"separate personal and admin");
                WorkAi.Update(d=>{d.Set(true,null);d.Default="";d.Entries.Clear();});
                Test(WorkAi.Read(path).Microsoft==null && WorkAi.Read(path).Entries.Count==0,"remove");
                Pressless(new WorkChat(false,"",null),"公式サイトを開く","質問をコピーして公式サイトを開く","Gemini API で直接頼む","組織の使用量を見る");
                Pressless(new WorkChat(true,"",null),"送信したので記録する","ほかの AI を選ぶ");
                foreach(bool ms in new[]{true,false})using(var form=new WorkAdmin(ms,true)){
                    var ex=(WorkImport)typeof(WorkAdmin).GetMethod("Example",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,null);
                    Test(ex.Summary.Rows==(ms?4:3) && ex.Summary.Active==(ms?3:2),"example rows");
                    Test(WorkAi.Guard(WorkAi.AdminCsv(ms,ex))=="","valid consultation");
                }
                Pressless(new WorkAdmin(false),"CSV を選んで集計","集計 CSV を保存","管理画面を開く");
                Pressless(new WorkGeminiForm("",null),"モデル一覧を取得","送信内容を確認");
                Test(WorkAi.Current.Entries.Count==0,"opening is not a request");
                Console.WriteLine("Work AI: "+n+" checks passed. No sign-in, browser, or API request.");
            }
            finally{
                if(File.Exists(path))File.Delete(path);
                if(Directory.Exists(temp))Directory.Delete(temp,false);
            }
        }
    }
}
