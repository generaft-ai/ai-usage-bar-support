using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions {
    static class ReportRefreshTests {
        static volatile int stage;
        static UsageReport Load(Snapshot data, DateTime month, bool team){
            int state=stage;
            if(state==3)throw new InvalidOperationException();
            var r=UsageReport.Build(data,month,team,null,false);
            if(team && state<2)r.Lines.Add(new UsageLine{Shared=true,Name="Codex",Count=3+state,
                Plans=state==0?"Plus":"Pro",Jpy=state==0?3200:12800,Usd=0,Meter=0.12m});
            if(state==4){Thread.Sleep(280);r.Lines.Add(new UsageLine{Shared=true,Name="Kimi",Count=50});}
            return r;
        }
        static void Wait(Func<bool> ready,string step){
            var time=Stopwatch.StartNew();
            do{
                Application.DoEvents();
                if(ready())return;
                Thread.Sleep(8);
            }while(time.ElapsedMilliseconds<6000);
            throw new Exception("Report refresh failed: "+step);
        }
        static string Values(DataGridView grid){
            return String.Join("|",grid.Rows.Cast<DataGridViewRow>().SelectMany(r=>r.Cells.Cast<DataGridViewCell>()).Select(x=>x.Value));
        }
        [STAThread] public static void Main(){
            Application.EnableVisualStyles();
            var data=new Snapshot{Loaded=DateTime.Now};
            using(var f=new UsageReportForm(()=>data)){
                f.ReadReport=Load;
                var poll=(System.Windows.Forms.Timer)typeof(UsageReportForm).GetField("poll",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
                if(poll.Interval!=15000)throw new Exception("Unexpected interval");
                poll.Interval=100;
                f.Opacity=0;f.FormBorderStyle=FormBorderStyle.None;f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(-10000,-10000);f.Show();
                var grid=f.Controls.OfType<DataGridView>().Single();
                var scope=f.Controls.OfType<ComboBox>().Single();
                var demo=f.Controls.OfType<CheckBox>().Single();
                var labels=f.Controls.OfType<Label>();
                Wait(()=>scope.Enabled && scope.SelectedIndex==0 && grid.Rows.Count==0,"private initial view");
                scope.SelectedIndex=1;
                Wait(()=>Values(grid)=="共有分|Codex|3|Plus|3,200|0.00|0.12","first consent");
                stage=1;
                Wait(()=>Values(grid)=="共有分|Codex|4|Pro|12,800|0.00|0.12","automatic change");
                stage=2;
                Wait(()=>grid.Rows.Count==0 && labels.Any(l=>l.Text.Contains("共有記録はありません")),"automatic withdrawal");
                stage=0;Wait(()=>grid.Rows.Count==1,"new consent");
                stage=3;
                Wait(()=>grid.Rows.Count==0 && labels.Any(l=>l.Text.Contains("再試行")),"failure clears values");
                stage=1;Wait(()=>grid.Rows.Count==1,"retry");
                stage=4;
                var active=typeof(UsageReportForm).GetField("polling",BindingFlags.Instance|BindingFlags.NonPublic);
                Wait(()=>(bool)active.GetValue(f),"refresh in progress");
                stage=0;scope.SelectedIndex=0;
                Wait(()=>scope.Enabled && !(bool)active.GetValue(f),"privacy change while refreshing");
                if(grid.Rows.Count!=0)throw new Exception("Stale rows appeared after leaving shared view");
                demo.Checked=true;
                Wait(()=>Values(grid).Contains("共有分") && labels.Any(l=>l.Text.Contains("架空")),"demo");
                demo.Checked=false;
                Wait(()=>grid.Rows.Count==0 && scope.Enabled,"exit demo");
                f.Close();
            }
            Console.WriteLine("ReportRefreshTests passed: private, consent, update, withdrawal, retry, stale refresh, demo.");
        }
    }
}
