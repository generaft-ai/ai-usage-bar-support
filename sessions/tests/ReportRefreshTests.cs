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
            Console.Error.WriteLine("Report refresh failed: "+step);
            throw new Exception("Report refresh failed: "+step);
        }
        static string Values(DataGridView grid){
            return String.Join("|",grid.Rows.Cast<DataGridViewRow>().SelectMany(r=>r.Cells.Cast<DataGridViewCell>()).Select(x=>x.Value));
        }
        static void GraphWalkthrough(){
            var data=new Snapshot{Loaded=DateTime.Now};
            var month=new DateTime(DateTime.Today.Year,DateTime.Today.Month,1);
            var target=month.AddMonths(-1);
            for(int i=0;i<4;i++)data.Rows.Add(new Row{
                Id="synthetic-"+i,Provider=i==1?"Kimi":"Codex",
                Utc=target.AddMonths(i==0?-1:0).AddDays(5).ToUniversalTime()});
            int reads=0;
            using(var f=new UsageReportForm(()=>{reads++;return data;},true)){
                f.ReadReport=(s,d,t)=>UsageReport.Build(s,d,t,null,false);
                f.Opacity=0;f.FormBorderStyle=FormBorderStyle.None;f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(-10000,-10000);f.Show();
                var picker=f.Controls.OfType<DateTimePicker>().Single();
                var demo=f.Controls.OfType<CheckBox>().Single();
                var grid=f.Controls.OfType<DataGridView>().Single();
                var labels=f.Controls.OfType<Label>();
                Func<string,bool> says=text=>labels.Any(l=>l.Visible && l.Text.Contains(text));
                Func<string,Button> button=text=>f.Controls.OfType<Button>().Single(b=>b.Text==text);
                var prev=button("前月");var next=button("翌月");var now=button("今月");
                Wait(()=>demo.Checked && says("43 件多い") && says("全体に占める割合") && says("チェックを外す"),"sample-first explanation");
                if(reads!=0 || prev.Visible || next.Visible || now.Visible || picker.Visible)throw new Exception("demo touched real data or filters");
                demo.Checked=false;
                Wait(()=>prev.Visible && prev.Enabled && says("使っていないとは限りません"),"initial empty month");
                if(now.Enabled || next.Enabled || !says("今月を表示中") || grid.Rows.Count!=0)throw new Exception("current month and sample isolation");
                prev.PerformClick();
                Wait(()=>picker.Value==target && next.Enabled && now.Enabled && !says("今月を表示中") &&
                    says("2 件多い") && grid.Rows.Count==2,"previous month: navigation and grouped 3 vs 1");
                if(!Values(grid).Contains("Kimi|1") || !Values(grid).Contains("Codex|2"))throw new Exception("wrong AI counts");
                prev.PerformClick();
                Wait(()=>picker.Value==target.AddMonths(-1) && next.Enabled && says("左は月ごとの件数") && !says("件多い"),"missing baseline");
                next.PerformClick();
                Wait(()=>picker.Value==target && next.Enabled && says("2 件多い"),"next month");
                demo.Checked=true;
                Wait(()=>demo.Enabled && !picker.Visible && says("架空"),"show sample before returning");
                demo.Checked=false;
                Wait(()=>picker.Value==target && next.Enabled && now.CanSelect && says("2 件多い"),"restore selected month");
                var trace=new System.Text.StringBuilder();
                now.Click+=delegate{trace.Append(" clicked "+picker.Value.ToString("yyyy-MM"));};
                picker.ValueChanged+=delegate{trace.Append(" value "+picker.Value.ToString("yyyy-MM"));};
                now.Focus();
                now.PerformClick();
                try{Wait(()=>picker.Value==month && prev.Enabled && !next.Enabled && !now.Enabled && says("今月を表示中"),"go to current month");}
                catch{Console.Error.WriteLine("Expected {0:o} got {1:o} previous:{2} next:{3} current:{4} label:{5} events:{6}",month,picker.Value,prev.Enabled,next.Enabled,now.Enabled,says("今月を表示中"),trace);throw;}
                picker.Value=picker.MinDate;
                Wait(()=>picker.Enabled && !prev.Enabled && next.Enabled,"oldest month");
                f.Close();
            }
            var r=UsageReport.Build(data,target,false,null,false);
            r.Partial=true;
            if(UsageReportForm.ReadChart(r).Contains("件多い"))throw new Exception("partial comparison");
            r.Partial=false;r.InProgress=true;
            if(UsageReportForm.ReadChart(r).Contains("件多い"))throw new Exception("unfinished comparison");
            r.InProgress=false;r.Team=true;
            if(UsageReportForm.ReadChart(r).Contains("件多い"))throw new Exception("shared comparison");
        }
        static void Scheduled(){
            var data=new Snapshot{Loaded=DateTime.Now};
            int reads=0,audits=0;
            stage=0;
            using(var f=new UsageReportForm(()=>data)){
                f.Continuous=false;
                f.ReadReport=(s,d,t)=>{Interlocked.Increment(ref reads);return Load(s,d,t);};
                f.CheckSharing=r=>{Interlocked.Increment(ref audits);return stage!=2;};
                var poll=(System.Windows.Forms.Timer)typeof(UsageReportForm).GetField("poll",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
                poll.Interval=80;
                f.Opacity=0;f.FormBorderStyle=FormBorderStyle.None;f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(-10000,-10000);f.Show();
                var grid=f.Controls.OfType<DataGridView>().Single();
                var scope=f.Controls.OfType<ComboBox>().Single();
                var refresh=f.Controls.OfType<Button>().Single(b=>b.Text=="再集計");
                Wait(()=>scope.Enabled && reads==1,"first scheduled-mode read");
                scope.SelectedIndex=1;
                Wait(()=>Values(grid).Contains("Plus") && refresh.Enabled,"open shared view");
                stage=1;data=new Snapshot{Loaded=DateTime.Now};
                Wait(()=>audits>=2,"scheduled consent checks");
                if(reads!=2 || !Values(grid).Contains("Plus"))throw new Exception("incidental scan updated usage");
                data=new Snapshot{Loaded=DateTime.Now,UsageRevision=1};
                Wait(()=>reads==3 && Values(grid).Contains("Pro"),"scheduled update");
                stage=0;refresh.PerformClick();
                Wait(()=>reads==4 && Values(grid).Contains("Plus") && refresh.Enabled,"manual update");
                stage=2;
                try{Wait(()=>grid.Rows.Count==0 && refresh.Enabled && f.Controls.OfType<Label>().Any(l=>l.Text.Contains("共有の許可")) &&
                    !f.Controls.OfType<Button>().Any(b=>b.Text.Contains("保存") && b.Enabled),"audit removes expired data and disables export");}
                catch{Console.Error.WriteLine("reads="+reads+" audits="+audits+" rows="+grid.Rows.Count+" refresh="+refresh.Enabled+
                    " save="+f.Controls.OfType<Button>().Any(b=>b.Text.Contains("保存") && b.Enabled));throw;}
                if(reads!=4)throw new Exception("withdrawal must not rescan");
                f.Close();
            }
            stage=0;
        }
        [STAThread] public static void Main(){
            typeof(Feeds).GetField("Root",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,
                System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N")));
            Application.EnableVisualStyles();
            // Use a normal UI message loop throughout the hidden forms' lifetime.
            using(var loop=new ApplicationContext())
            using(var start=new System.Windows.Forms.Timer{Interval=1}){
                start.Tick+=delegate{
                    start.Stop();
                    try{Run();}catch(Exception e){Console.Error.WriteLine(e.GetType().Name+" "+e.Message);Environment.ExitCode=1;}
                    finally{loop.ExitThread();}
                };
                start.Start();
                Application.Run(loop);
            }
        }
        static void Run(){
            GraphWalkthrough();
            Scheduled();
            var data=new Snapshot{Loaded=DateTime.Now};
            using(var f=new UsageReportForm(()=>data)){
                f.Continuous=true;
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
