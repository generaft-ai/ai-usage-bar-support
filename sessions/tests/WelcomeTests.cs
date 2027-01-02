using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
namespace UsageSessions
{
    internal static class WelcomeTests
    {
        static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
        static Button Btn(Form f,string text){return f.Controls.OfType<Button>().Single(b=>b.Text==text);}
        [STAThread]
        static void Main()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            var root=Path.Combine(Path.GetTempPath(),"UsageBar-first-"+Guid.NewGuid().ToString("N"));
            typeof(Feeds).GetField("Root",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,root);
            Check(Prefs.PathName==Path.Combine(root,"view.json") && Welcome.Required(),"new profile");
            foreach(bool accept in new[]{false,true}){
                using(var f=new Welcome()){
                    f.Opacity=0;f.StartPosition=FormStartPosition.Manual;
                    f.Location=new Point(-10000,-10000);f.ShowInTaskbar=false;
                    f.Shown+=delegate{
                        var chart=f.Controls.OfType<DeskPanel>().Single(p=>p.AccessibleRole==AccessibleRole.Chart);
                        Check(!chart.Visible && f.AcceptButton==null,"do not start by default");
                        var steps=String.Join(" ",f.Controls.OfType<DeskPanel>().Where(p=>p.Visible)
                            .SelectMany(p=>p.Controls.OfType<DeskPanel>()).SelectMany(p=>p.Controls.OfType<Label>()).Select(l=>l.Text));
                        foreach(var action in new[]{"見本を見る","この PC で始める","はじめてガイド","AI を選ぶ","活用レポートを見る","ホーム"})
                            Check(steps.Contains(action),"missing start instruction: "+action);
                        Btn(f,"見本を見る").PerformClick();
                        Check(chart.Visible && chart.AccessibleDescription.Contains("248") &&
                            f.Controls.OfType<Label>().Any(l=>l.Text.Contains("架空")),"sample");
                        using(var b=new Bitmap(chart.Width,chart.Height))chart.DrawToBitmap(b,chart.ClientRectangle);
                        Btn(f,"説明に戻る").PerformClick();
                        Check(!chart.Visible,"intro");
                        Btn(f,"見本を見る").PerformClick();
                        Check(!Directory.Exists(root),"preview wrote data");
                        Btn(f,accept?"この PC で始める":"閉じる").PerformClick();
                    };
                    int opened=0;
                    f.Run(delegate{
                        Check(!f.Visible,"preview should be closed");
                        opened++;
                        var home=new Form{Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-10000,-10000)};
                        home.Shown+=delegate{home.Close();};
                        return home;
                    });
                    Check(opened==(accept?1:0),"explicit choice");
                    Check(!Directory.Exists(root) && Welcome.Required(),"preview changed profile");
                }
            }
            // Exercise the real settings form and store without polling a provider.
            Check(AutoQuota.Options.FileName==Path.Combine(root,"connections.json"),"isolated settings");
            var sources=new AutoQuota();
            using(var form=new Connections(sources.All.Select(a=>a.Name).ToArray(),
                new bool[5],Enumerable.Repeat("自動取得はオフです",5).ToArray(),null,false,null,false,f=>false)){
                form.Opacity=0;form.StartPosition=FormStartPosition.Manual;
                form.Location=new Point(-10000,-10000);form.ShowInTaskbar=false;
                form.Shown+=delegate{
                    var choice=form.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<CheckBox>()).Single(b=>b.Text=="Kimi");
                    choice.Checked=true;
                    Btn(form,"保存して再確認").PerformClick();
                };
                Check(form.ShowDialog()==DialogResult.OK,"explicit save");
                sources.Set(form.Selected,form.CodexLive,form.MuseEnabled);
            }
            var saved=new AutoQuota();
            Check(saved.All.Where(a=>a.Enabled).Select(a=>a.Name).SequenceEqual(new[]{"Kimi"}),"one saved choice");
            File.Delete(AutoQuota.Options.FileName);
            new Prefs().Save();
            Check(!Welcome.Required(),"returning user");
            File.Delete(Prefs.PathName);Directory.Delete(root);
            Console.WriteLine("First run, offline sample, cancel, start and existing user OK.");
        }
    }
}
