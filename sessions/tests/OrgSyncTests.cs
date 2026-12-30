using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions
{
    internal static class OrgSyncTests
    {
        static int checks;
        static void Check(bool yes,string reason){checks++;if(!yes)throw new Exception(reason);}
        const string UPN="member@example.invalid";
        const string Id="87654321-1234-1234-1234-123456789abc";
        class Fake : OrgBackend
        {
            internal int Logins,Refreshes,Total=7;
            internal string Seen;
            internal Exception Fail;
            internal bool Stall;
            internal readonly ManualResetEvent Started=new ManualResetEvent(false);
            internal override OrgGrant Authorize(OrgCredential c,CancellationToken token){
                Seen=c.Refresh;
                if(Seen==null)Logins++;else Refreshes++;
                return new OrgGrant{AccessToken="example-access",RefreshToken="example-refresh-"+Refreshes};
            }
            internal override OrgReport Download(bool ms,string access,DateTime utc,CancellationToken cancel){
                if(Stall){Started.Set();cancel.WaitHandle.WaitOne(8000);cancel.ThrowIfCancellationRequested();}
                if(Fail!=null)throw Fail;
                if(ms)return OrgCopilot.Read(url=>{
                    Check(OrgBackend.Allowed(true,url),"copilot route");
                    return "Report Refresh Date,User Principal Name,Report Period,Prompts submitted for all apps\r\n"+
                        utc.ToString("yyyy-MM-dd")+","+UPN+",28,"+Total;
                },utc);
                return OrgWorkspace.Read(url=>{
                    Check(OrgBackend.Allowed(false,url),"google route");
                    if(url.Contains("directory/v1/"))return "{\"users\":[{\"id\":\"1\",\"primaryEmail\":\""+UPN+"\"},{\"id\":\"2\",\"primaryEmail\":\"other@example.invalid\"}]}";
                    return "{\"items\":[{\"id\":{\"time\":\""+utc.AddDays(-1).ToString("yyyy-MM-dd")+"T12:00:00Z\"},\"actor\":{\"profileId\":\"1\"},\"events\":["+
                        String.Join(",",Enumerable.Repeat("{\"name\":\"feature_utilization\"}",Total))+"]}]}";
                },utc);
            }
        }
        static void Cycle(string path,OrgCredential config){
            bool ms=config.Microsoft;
            var fake=new Fake();
            var sync=new OrgSync(ms,path,fake);
            Check(sync.Poll(DateTime.UtcNow)==null && sync.Start()==null,"no background logins");
            var first=sync.Start(config);
            Check(first.Wait(5000) && !sync.Current.Busy,"first fetch finished");
            var current=sync.Current;
            Check(current.Connected && current.Report!=null,"sign-in and fetch "+current.Message);
            Check(current.Report.Summary.Active==1 && current.Report.Summary.Interactions==7,"live sample");
            Check(current.Report.Summary.Rows==(ms?1:2),"roster");
            Check(current.DueUtc-current.ReadUtc==TimeSpan.FromHours(6),"six hours");
            var file=Directory.GetFiles(path,"*.bin").Single();
            var s=Encoding.UTF8.GetString(File.ReadAllBytes(file));
            Check(!s.Contains(UPN) && !s.Contains("example-") && !s.Contains(config.Client),"sealed");
            var saved=OrgCredential.Open(file,ms);
            Check(saved.Refresh=="example-refresh-0" && saved.Secret==config.Secret,"read back");
            bool rejected=false;
            try{OrgCredential.Open(file,!ms);}catch{rejected=true;}
            Check(rejected,"provider separation");
            string data=OrgDashboard.Aggregate(ms,current);
            Check(!data.Contains("@") && !data.Contains("example-") && !data.Contains("管理者CSV") && data.Contains(",7,"),"aggregate only");
            Check(sync.Poll(current.DueUtc.AddSeconds(-1))==null,"early");
            fake.Total=12;
            sync.Poll(current.DueUtc).Wait();
            Check(sync.Current.Report.Summary.Interactions==12 && fake.Refreshes==1 && fake.Seen==saved.Refresh,"scheduled refresh");
            Check(OrgCredential.Open(file,ms).Refresh=="example-refresh-1","rotation");
            sync=new OrgSync(ms,path,fake);
            Check(sync.Current.Report==null,"no cached personal data");
            sync.Poll(DateTime.UtcNow).Wait();
            Check(fake.Logins==1 && fake.Refreshes==2 && fake.Seen=="example-refresh-1","restart");
            current=sync.Current;
            fake.Fail=new OrgRetry(TimeSpan.FromHours(2));
            sync.Start().Wait();
            Check(sync.Current.Report==current.Report && sync.Current.Message!="" && sync.Current.DueUtc>DateTime.UtcNow.AddMinutes(110),"backoff");
            Check(OrgCredential.Open(file,ms).Refresh=="example-refresh-3","rotation before failed report");
            fake.Fail=new IOException(UPN);
            sync.Start().Wait();
            Check(!sync.Current.Message.Contains(UPN) && sync.Current.Report==current.Report,"offline");
            fake.Fail=null;fake.Stall=true;
            var blocked=sync.Start();
            Check(fake.Started.WaitOne(3000) && sync.Start()==null && !sync.Forget(),"busy gate");
            sync.Cancel();
            Check(blocked.Wait(2000) && !sync.Current.Busy,"cancel");
            fake.Stall=false;fake.Fail=new OrgDenied(ms);
            sync.Start().Wait();
            Check(sync.Current.Reauth && sync.Current.Report==null && sync.Poll(DateTime.MaxValue)==null,"denied clears previous rows");
            fake.Fail=null;
            OrgCredential savedClient=sync.Registered();
            Check(savedClient!=null && savedClient.Refresh==null && savedClient.Client==config.Client,"silent registration reuse");
            sync.Start(savedClient).Wait();
            Check(sync.Current.Connected && !sync.Current.Reauth && fake.Logins==2,"reauth");
            fake.Fail=new OrgSignInRequiredException();
            sync.Start().Wait();
            Check(sync.Current.Report==null && sync.Current.Reauth,"revoked");
            Check(sync.Forget() && !File.Exists(file) && !sync.Current.Connected && sync.Poll(DateTime.MaxValue)==null,"forget");
            sync.Start(config).Wait();
            Check(!sync.Current.Connected && !File.Exists(file),"failed login does not persist");
            fake.Started.Dispose();
        }
        static void Views(bool ms){
            var snapshot=OrgDashboard.Example(ms);
            using(var grid=new OrgMembers(ms,snapshot,true)){
                grid.Opacity=0;grid.ShowInTaskbar=false;grid.Show();Application.DoEvents();
                var table=grid.Controls.OfType<DataGridView>().Single();
                Check(table.VirtualMode && table.RowCount==snapshot.Report.Summary.Rows,"member list");
                grid.Controls.OfType<ComboBox>().Single().SelectedIndex=2;
                Check(table.RowCount==1,"inactive filter");
                Check(table[1,0].Value.ToString()=="記録なし","virtual data");
                grid.Close();
            }
            using(var dashboard=new OrgDashboard(ms,true)){
                dashboard.Opacity=0;dashboard.Show();Application.DoEvents();
                Check(dashboard.Controls.OfType<Button>().Any(b=>b.Text=="メンバーを見る" && b.Enabled),"inspect demo");
                Check(dashboard.Controls.OfType<Button>().All(b=>!b.Enabled || (b.Text!="管理者で接続" && b.Text!="集計 CSV を保存")),"demo isolation");
                dashboard.Close();
            }
            using(var setup=new OrgSetup(ms)){
                Check(setup.Controls.OfType<Button>().Any(b=>b.Text=="この設定を使う"),"private app configuration");
            }
        }
        [STAThread]
        static int Main(){
            string temp=Path.Combine(Path.GetTempPath(),"org-tests-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try{
                Check(!OrgBackend.Allowed(true,OrgCopilot.Endpoint+"/anything"),"fixed report");
                Check(!OrgBackend.Allowed(false,OrgCopilot.Endpoint),"wrong host");
                Check(!OrgBackend.Allowed(false,"https://admin.googleapis.com.example.invalid/admin/directory/v1/users?"),"lookalike host");
                Check(!OrgBackend.Allowed(false,"https://admin.googleapis.com/admin/directory/v1/users/delete?"),"fixed path");
                using(var s=new MemoryStream(Encoding.UTF8.GetBytes("\uFEFFhello")))Check(OrgBackend.Decode(s,CancellationToken.None)=="hello","bom");
                string file=Path.Combine(temp,"app.json");
                File.WriteAllText(file,"{\"installed\":{\"client_id\":\"example.apps.googleusercontent.com\",\"client_secret\":\"example-client\",\"auth_uri\":\"https://invalid.example\"}}");
                var google=OrgCredential.FromGoogle(file);
                Check(google.Secret=="example-client" && !google.Microsoft,"desktop OAuth config");
                File.WriteAllText(file,"{\"web\":{\"client_id\":\"example.apps.googleusercontent.com\"}}");
                try{OrgCredential.FromGoogle(file);throw new Exception("web client");}catch(FormatException){checks++;}
                Cycle(temp,new OrgCredential{Microsoft=true,Client=Id+"/"+Id});
                Cycle(temp,google);
                Application.EnableVisualStyles();
                Views(true);Views(false);
                Console.WriteLine("Organization sync: "+checks+" offline checks passed, no real admin credentials or API calls.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{foreach(var file in Directory.GetFiles(temp))File.Delete(file);Directory.Delete(temp);}
        }
    }
}
