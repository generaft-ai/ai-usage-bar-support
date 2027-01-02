using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace UsageSessions
{
    // Exercise the embedded connection settings with a fake link manager.
    // Never create a browser, sign in or read the user's connection settings.
    internal static class MuseUiTests
    {
        static int checks;
        static void Check(bool ok,string why){
            if(!ok)throw new Exception(why);
            checks++;
        }
        static Connections Open(bool enabled,bool masked,bool linked,Func<Form,bool> manage){
            var page=new Connections(new[]{"Claude Code","Grok","Kimi","Antigravity","Sakana"},
                new[]{false,false,true,false,false},new[]{"","","","",""},null,masked,
                new AutoQuota.Source("Muse",enabled),linked,manage);
            page.ShowInTaskbar=false;
            page.Opacity=0;
            page.StartPosition=FormStartPosition.Manual;
            page.Location=new Point(-20000,-20000);
            page.Show();
            return page;
        }
        static Panel Section(Connections page){
            return page.Controls.OfType<Panel>().Single(p=>p.Controls.OfType<CheckBox>().Any(c=>c.Text.StartsWith("Muse ")));
        }
        static string Labels(Panel panel){
            return String.Join(" ",panel.Controls.OfType<Label>().Select(l=>l.Text));
        }
        [STAThread] static int Main(){
            try{
                Application.EnableVisualStyles();
                string isolated=Path.Combine(Path.GetTempPath(),"sessions-muse-ui-"+Guid.NewGuid().ToString("N"));
                const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Static;
                typeof(Feeds).GetField("Root",flags).SetValue(null,isolated);
                typeof(Feeds).GetField("Folder",flags).SetValue(null,Path.Combine(isolated,"feeds"));
                Check(AutoQuota.Options.FileName==Path.Combine(isolated,"connections.json"),"isolated settings");
                bool linked=false,fail=false;
                int calls=0;
                Func<Form,bool> manage=owner=>{
                    calls++;
                    if(fail)throw new InvalidOperationException("not for display");
                    return linked;
                };
                using(var page=Open(false,false,false,manage)){
                    var panel=Section(page);
                    var button=panel.Controls.OfType<Button>().Single();
                    var box=panel.Controls.OfType<CheckBox>().Single();
                    Check(button.Enabled && button.Text=="Muse 公式ログイン" && !page.MuseEnabled,"initial state");
                    Check(Labels(panel).Contains(UsageSchedule.Continuous?"4 分":"9 時と 18 時") && Labels(panel).Contains("文字認識"),"explain both modes");
                    Check(box.Text.Contains("01") && Labels(panel).Contains("02〜10") && Labels(panel).Contains("＋ ログイン"),"main switch and additional rows");
                    Check(box.AccessibleDescription.Contains("01 をオフにしても") && button.AccessibleDescription.Contains("共有されません"),"separate updates and privacy");
                    Check(button.TabIndex>box.TabIndex && button.DialogResult==DialogResult.None,"embedded navigation");
                    Check(panel.Controls.Cast<Control>().All(c=>panel.ClientRectangle.Contains(c.Bounds)),"meter fits");
                    Check(!box.Bounds.IntersectsWith(button.Bounds) && panel.Bottom<=((Button)page.AcceptButton).Top,"no overlap");
                    button.PerformClick();
                    Check(calls==1 && !page.MuseEnabled && page.DialogResult==DialogResult.None,"cancel login");
                    linked=true;
                    button.PerformClick();
                    Check(page.MuseEnabled && button.Text=="Muse 連携・解除" && Labels(panel).Contains("保存して再確認"),"stage polling");
                    Check(page.Selected.SequenceEqual(new[]{false,false,true,false,false,false,false}) && !page.CodexLive,"other switches preserved");
                    box.Checked=false;
                    button.PerformClick();
                    Check(!page.MuseEnabled && button.Enabled,"return without changing link");
                    box.Checked=true;
                    linked=false;
                    button.PerformClick();
                    Check(!page.MuseEnabled && button.Text=="Muse 公式ログイン" && Labels(panel).Contains("解除しました"),"disconnect");
                    fail=true;
                    button.PerformClick();
                    Check(button.Enabled && !page.MuseEnabled && Labels(panel).Contains("もう一度") &&
                        !Labels(panel).Contains("not for display"),"safe retry");
                }
                using(var page=Open(true,false,true,manage)){
                    var panel=Section(page);
                    Check(page.MuseEnabled && Labels(panel).Contains("公式連携済み"),"restore linked status");
                }
                using(var page=Open(true,true,true,manage)){
                    var panel=Section(page);
                    var button=panel.Controls.OfType<Button>().Single();
                    int before=calls;
                    button.PerformClick();
                    Check(!button.Enabled && before==calls && Labels(panel).Contains("内容を隠す"),"mask blocks login");
                }
                Check(!File.Exists(AutoQuota.Options.FileName),"no persistent changes before save");
                Console.WriteLine("Muse settings UI: "+checks+" offline checks passed.");
                return 0;
            }catch(Exception e){
                Console.Error.WriteLine("Muse settings UI after "+checks+" checks: "+e.Message);
                return 1;
            }
        }
    }
}
