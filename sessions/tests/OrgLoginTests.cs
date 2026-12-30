using System;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions
{
    internal static class OrgLoginTests
    {
        static int n;
        static void Check(bool ok,string why){n++;if(!ok)throw new Exception(why);}
        static Button Btn(Form f,string label){return f.Controls.OfType<Button>().Single(b=>b.Text==label);}
        static string Labels(Form f){return String.Join(" ",f.Controls.OfType<Label>().Select(a=>a.Text));}
        static void Wait(Form f){
            var t=System.Diagnostics.Stopwatch.StartNew();
            while(!Btn(f,"接続状況を更新").Enabled && t.ElapsedMilliseconds<5000){Application.DoEvents();Thread.Sleep(5);}
            Check(Btn(f,"接続状況を更新").Enabled,"lookup timed out");
        }
        static void Show(Form f){
            f.Opacity=0;f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;
            f.Location=new Point(-10000,-10000);f.Show();
        }
        static OrgCredential Good(bool ms){
            return new OrgCredential{Microsoft=ms,Client=ms?"12345678-1234-49ab-9abc-123456789abc":"123-test.apps.googleusercontent.com"};
        }
        [STAThread] static int Main(){
            try{return Run();}catch(Exception ex){
                Console.Error.WriteLine("OrgLoginTests after "+n+" checks: "+ex.GetType().Name+" "+ex.Message);
                return 1;
            }
        }
        static int Run(){
            Application.EnableVisualStyles();
            foreach(bool ms in new[]{false,true}){
                int count=0;
                using(var f=new OrgLogin(ms,()=>null,(x,c)=>++count==1?null:Good(x))){
                    Show(f);Wait(f);
                    Check(f.Credential==null && !Btn(f,"同意してログイン").Enabled && Labels(f).Contains("準備中"),"not ready");
                    Check(Btn(f,"自社の設定を使う").Enabled,"optional manual");
                    Btn(f,"接続状況を更新").PerformClick();Wait(f);
                    Check(count==2 && f.Credential.Client==Good(ms).Client && Labels(f).Contains(f.Credential.Client),"catalog");
                    Check(f.DialogResult==DialogResult.None && Btn(f,"同意してログイン").Enabled,"explicit");
                    Btn(f,"同意してログイン").PerformClick();Check(f.DialogResult==DialogResult.OK,"accept");
                }
                var test=Good(ms);test.Pilot=true;
                using(var f=new OrgLogin(ms,()=>null,(x,c)=>test)){
                    Show(f);Wait(f);
                    var box=f.Controls.OfType<CheckBox>().Single();
                    Check(box.Visible && !box.Checked && !Btn(f,"同意してログイン").Enabled && Labels(f).Contains("検証用"),"pilot");
                    box.Checked=true;Check(Btn(f,"同意してログイン").Enabled,"pilot confirmed");
                    Btn(f,"接続状況を更新").PerformClick();Wait(f);
                    Check(!box.Checked && !Btn(f,"同意してログイン").Enabled,"reset");
                }
                using(var f=new OrgLogin(ms,()=>Good(ms),(x,c)=>{count++;return null;})){
                    Show(f);Wait(f);
                    Check(count==2 && !Btn(f,"自社の設定を使う").Enabled && Btn(f,"同意してログイン").Enabled,"configured first");
                    Btn(f,"キャンセル").PerformClick();Check(f.DialogResult!=DialogResult.OK,"cancel");
                }
                using(var f=new OrgLogin(ms,()=>{throw new Exception("private");},(x,c)=>{count++;return Good(x);})){
                    Show(f);Wait(f);
                    Check(count==2 && !Btn(f,"自社の設定を使う").Enabled && !Btn(f,"同意してログイン").Enabled && !Labels(f).Contains("private"),"broken policy");
                }
                foreach(var bad in new[]{Good(!ms),Good(ms).WithToken("private"),new OrgCredential{Microsoft=ms,Client=Good(ms).Client,Secret="private"},new OrgCredential{Microsoft=ms,Client="bad"}}){
                    using(var f=new OrgLogin(ms,()=>null,(x,c)=>bad)){
                        Show(f);Wait(f);Check(f.Credential==null && !Btn(f,"同意してログイン").Enabled && !Labels(f).Contains("private"),"bad client");
                    }
                }
                using(var f=new OrgLogin(ms,()=>null,(x,c)=>{throw new Exception("private");})){
                    Show(f);Wait(f);
                    Check(f.Credential==null && !Btn(f,"同意してログイン").Enabled && Btn(f,"自社の設定を使う").Enabled && !Labels(f).Contains("private"),"offline");
                }
                using(var done=new ManualResetEventSlim())
                using(var begin=new ManualResetEventSlim())
                using(var f=new OrgLogin(ms,()=>null,(x,c)=>{begin.Set();if(c.WaitHandle.WaitOne(3000))done.Set();return null;})){
                    Show(f);Application.DoEvents();Check(begin.Wait(2500),"started");Check(!Btn(f,"同意してログイン").Enabled,"wait");
                    f.Close();Check(done.Wait(2500),"canceled");Application.DoEvents();
                }
                var sample=OrgDashboard.Example(ms);
                Check(OrgDashboard.Consultation(ms,true,sample).Contains("架空データ"),"demo");
                string text=OrgDashboard.Consultation(ms,false,sample);
                if(!ms)Check(text==OrgDashboard.Consultation(false,false,null) && !text.Contains("CSV") && text.Contains("組織のデータを使わず"),"no google data");
                else Check(text.Contains("Microsoft Graph"),"aggregate");
            }
            Console.WriteLine("OrgLoginTests OK "+n);return 0;
        }
    }
}
