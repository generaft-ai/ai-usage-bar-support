using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using System.Collections.Generic;

namespace UsageSessions {
    internal static class WorkListTests {
        [STAThread] static int Main(){
            try{Run();return 0;}
            catch(Exception ex){Console.Error.WriteLine(ex.GetBaseException().Message);return 1;}
        }
        static void Run(){
            string folder=Path.Combine(Path.GetTempPath(),"Sessions-work-"+Guid.NewGuid().ToString("N"));
            const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
            typeof(Feeds).GetField("Root",flags).SetValue(null,folder);
            typeof(Feeds).GetField("Folder",flags).SetValue(null,Path.Combine(folder,"feeds"));
            ProfileRun.Root=Path.Combine(folder,"Profiles");
            if(Feeds.Root!=folder || Directory.Exists(folder))throw new Exception("test isolation");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var ev=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var w=new Window(ev,true))w.TestWorkList();
        }
    }
    internal sealed partial class Window {
        static void WorkCheck(bool pass,string message){
            if(!pass)throw new InvalidOperationException(message);
        }
        static void TestClick(Button b){
            typeof(Button).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,new object[]{EventArgs.Empty});
        }
        internal void TestWorkList(){
            var handles=new[]{Handle,home.Handle,grid.Handle};
            var dataSet=new Snapshot{Loaded=DateTime.Now};
            var now=DateTime.UtcNow;
            var order=new[]{"作業中","要確認","待機","完了"};
            foreach(string ai in Feeds.QuotaSources)foreach(string label in order){
                var r=new Row{Provider=ai,Id=label,State=label,Title=ai+" "+label,Detail="見本",Model="demo",Utc=now};
                if(ai=="Muse")dataSet.DesktopSignals.Add(r);
                else dataSet.Rows.Add(r);
            }
            for(int n=0;n<500;n++)dataSet.Rows.Add(new Row{Provider="Codex",Id="run-"+n,State="作業中",
                Title="見本",Detail="見本",Model="demo",Utc=now.AddSeconds(-n)});
            dataSet.PrepareList();
            ClientSize=new Size(1250,900);
            Present(dataSet);
            WorkCheck(view.Count==528 && view.Take(507).All(x=>x.State=="作業中") &&
                view.Select(x=>x.Provider).Distinct().Count()==7,"priority across all providers");
            WorkCheck(grid.Columns[UpdatedColumn].HeaderCell.SortGlyphDirection==SortOrder.Descending,"default update arrow");
            var sortSample=new Snapshot{Loaded=DateTime.Now};
            Func<string,string,int,Row> item=(id,status,minutes)=>new Row{Provider="Codex",Id=id,Title=id,Detail="",State=status,Utc=now.AddMinutes(minutes)};
            var oldDone=item("old","完了",-6000);
            sortSample.Live.Add(oldDone.Key);
            var oldWait=item("wait","待機",-2400);
            var unknown=item("no-time","完了",0);unknown.Utc=DateTime.MinValue;
            var otherAi=item("other","完了",-2345);otherAi.Provider="Antigravity";otherAi.Model="gemini-4-neon-high";
            sortSample.Rows.AddRange(new[]{unknown,oldDone,otherAi,item("run0","作業中",-30),oldWait,item("check","要確認",-100),
                item("new","完了",-1),item("recent-wait","待機",-60),item("run1","作業中",-5)});
            sortSample.DesktopSignals.Add(new Row{Provider="Muse",Id="latest",Utc=now,State="完了",Title="recent"});
            sortSample.PrepareList();Present(sortSample);
            Func<string> sequence=()=>String.Join(",",view.Select(r=>r.Id));
            const string expected="run1,run0,check,recent-wait,wait,latest,new,other,old,no-time";
            WorkCheck(sequence()==expected,"active, attention, waiting, then recency even across live and desktop rows");
            SortByColumn(UpdatedColumn);
            WorkCheck(sequence()=="run0,run1,check,wait,recent-wait,old,other,new,latest,no-time","reverse within groups, missing last");
            SortByColumn(UpdatedColumn);WorkCheck(sequence()==expected,"descending again");
            TestClick(tabs[4]);WorkCheck(sequence()=="latest,new,other,old,no-time","completed only by update");
            SortByColumn(3);SortByColumn(UpdatedColumn);WorkCheck(sequence()=="latest,new,other,old,no-time","return to recent first");
            ResetFilters();WorkCheck(sequence()==expected,"home restores default");
            oldDone.Utc=now.AddSeconds(1);
            sortSample.PrepareList();Present(sortSample);
            WorkCheck(sequence()=="run1,run0,check,recent-wait,wait,old,latest,new,other,no-time","refresh moves newly finished row");
            oldWait.State="作業中";oldWait.Utc=now.AddSeconds(2);
            sortSample.PrepareList();Present(sortSample);WorkCheck(view.First()==oldWait,"resumed session first");
            Present(dataSet);
            WorkCheck(!dataSet.Providers.Contains("Muse") && !Feeds.Sources.Contains("Muse") &&
                !Activity.Latest(dataSet,now).Any(x=>x.Provider=="Muse"),"local indicators do not add conversations");
            WorkCheck(!ShareTask.Eligible(dataSet,dataSet.DesktopSignals[0]),"no Muse task export");
            foreach(string ai in Feeds.QuotaSources.Skip(1)){
                TestClick(workFilters.Single(b=>(string)b.Tag==ai));
                WorkCheck(SelectedProvider==ai && view.Count==4 && view.All(x=>x.WorkProvider==ai),"provider "+ai);
                foreach(string label in order){
                    var b=tabs[Array.IndexOf(states,label)];
                    TestClick(b);
                    WorkCheck(b.Text==label+" 1" && view.Count==1 && view[0].State==label && view[0].Provider==ai,"tab "+ai+" "+label);
                }
                TestClick(tabs[0]);
                WorkCheck(view.Count==4 && SelectedProvider==ai,"all statuses for one AI");
                TestClick(workFilters[0]);
                WorkCheck(view.Count==528 && SelectedProvider=="","clear AI only");
            }
            TestClick(tabs[4]);TestClick(workFilters.Last());
            WorkCheck(view.Single().Provider=="Muse" && view.Single().State=="完了","status then AI");
            query.Text="not found";Filter();
            WorkCheck(view.Count==0 && stateCounts.Count==0 && aiCounts.Count==0,"counts follow search");
            ResetFilters();
            var realShape=new Snapshot{Loaded=DateTime.Now};
            var fugu=new Row{Provider="Claude Code",Id="sample",Model="fugu-max",Title="見本",State="作業中",Utc=now};
            var other=new Row{Provider="Codex",Id="manual:task",Model="fugu",Title="見本",State="完了",Utc=now};
            realShape.Rows.AddRange(new[]{fugu,other});
            realShape.DesktopSignals.Add(new Row{Provider="Grok",Id="grokbot:1",State="不明",Title="見本",Utc=now});
            realShape.PrepareList();Present(realShape);FilterWorkProvider("Sakana");
            WorkCheck(view.Count==1 && view[0]==fugu && Cell(fugu,0)=="Sakana" && fugu.Provider=="Claude Code" &&
                fugu.Key=="Claude Code\nsample" && other.WorkProvider=="Codex","Fugu display only");
            WorkCheck(!Activity.Latest(realShape,now).Any(x=>x.Provider=="Grok"),"Grok Bot excluded from exports");
            fugu.Effort="high";fugu.EffortSource="会話の設定";
            WorkCheck(Cell(fugu,8)=="High ※" && Details(fugu).Contains("思考力　High（会話の設定）") && Details(fugu).Contains("モデル　fugu-max"),"saved choice");
            fugu.EffortSource="応答記録";
            WorkCheck(Cell(fugu,8)=="High" && Cell(other,8)=="—","strength and absent record");
            query.Text="high";Filter();WorkCheck(view.Single()==fugu,"effort search");
            query.Text="";mask.Checked=true;
            WorkCheck(Cell(fugu,1)=="—" && Cell(fugu,8)=="—" && !Details(fugu).Contains("High") && !Details(fugu).Contains("fugu-max"),"hide both");
            mask.Checked=false;
            Present(new Snapshot{Loaded=DateTime.Now});
            WorkCheck(view.Count==0 && empty.Text.Contains("Sakana"),"empty state without a fake task");
            ResetFilters();
            var models=new Snapshot{Loaded=DateTime.Now};
            var ids=new[]{"gemini-4-hydrogen-tiered-high","gemini-4-hydrogen-tiered-high","gemini-4-neon-high",
                "gemini-4-carbon-medium","gemini-3.8-flash-high","gemini-4-neon-xhigh",""};
            for(int i=0;i<ids.Length;i++){
                var record=new Row{Provider="Antigravity",Id="ag"+i,Title="例",State=i==5?"完了":"待機",Utc=now.AddMinutes(-i)};
                Antigravity.SetModel(record,ids[i]);
                models.Rows.Add(record);
            }
            models.Rows.Add(new Row{Provider="Codex",Id="demo",Title="例",State="作業中",Model="other",Utc=now});
            models.PrepareList();Present(models);
            WorkCheck(view.Count==8 && view.Distinct().Count()==8 &&
                sequence()=="demo,ag0,ag1,ag2,ag3,ag4,ag6,ag5","Gemini families follow status and update order");
            var neon=models.Rows[2];
            WorkCheck(Cell(neon,1)=="Gemini Neon" && Cell(neon,8)=="High" && Details(neon).Contains("gemini-4-neon-high"),"Neon name and original ID");
            WorkCheck(Cell(models.Rows[0],1)=="Gemini Hydrogen" && Cell(models.Rows[3],1)=="Gemini Carbon","separate families");
            foreach(var q in new[]{"Gemini Neon","Neon","ジェミニネオン","ネオン","Gemini 4 Neon","gemini-4-neon"}){
                query.Text=q;Filter();
                WorkCheck(view.Count==2 && view.All(x=>Antigravity.Family(x)=="Gemini Neon"),"model search "+q);
            }
            query.Text="";Filter();
            TestClick(workFilters.Single(b=>(string)b.Tag=="Antigravity"));
            var selectNeon=agBar.Single(b=>(string)b.Tag=="Gemini Neon");
            WorkCheck(agCounts["Gemini Neon"]==2 && agCounts["その他"]==1 && agBar.Length==6,"counts");
            foreach(var size in new[]{new Size(930,620),new Size(1100,780),new Size(1250,1100)}){
                ClientSize=size;LayoutUi();
                WorkCheck(selectNeon.Height>0 && selectNeon.Top>=workFilters[0].Bottom && selectNeon.Bottom<grid.Top &&
                    grid.Height>grid.ColumnHeadersHeight && grid.Bottom<=detail.Top,"model bar layout "+size.Width);
            }
            TestClick(selectNeon);
            WorkCheck(view.Count==2 && stateCounts["待機"]==1 && stateCounts["完了"]==1,"Neon filter");
            TestClick(tabs[4]);WorkCheck(view.Single().Effort=="xhigh","model plus status");
            TestClick(tabs[1]);WorkCheck(view.Count==0 && agBar.Contains(selectNeon),"leave zero results");
            TestClick(tabs[0]);TestClick(selectNeon);WorkCheck(view.Count==7 && agFilter=="","release model");
            TestClick(selectNeon);TestClick(workFilters[0]);WorkCheck(view.Count==8 && agBar.Length==0 && agFilter=="","release by provider");
            TestClick(workFilters.Single(b=>(string)b.Tag=="Antigravity"));TestClick(selectNeon);
            mask.Checked=true;
            WorkCheck(view.Count==7 && agBar.Length==0 && Cell(neon,1)=="—" && !Details(neon).Contains("Neon"),"no family disclosure");
            mask.Checked=false;
            ResetFilters();Present(dataSet);
            foreach(var size in new[]{new Size(930,620),new Size(1100,780),new Size(1250,1100)}){
                ClientSize=size;LayoutUi();
                WorkCheck(grid.Bottom<=detail.Top && grid.Height>grid.ColumnHeadersHeight,"spacing");
                WorkCheck(workFilters.Last().Right<=grid.Right && workFilters.Last().Bottom<grid.Top,"filter layout");
                WorkCheck(grid.Columns[8].DisplayIndex==grid.Columns[1].DisplayIndex+1 &&
                    grid.GetColumnDisplayRectangle(8,false).Right<=grid.ClientSize.Width,"model and strength visible");
            }
            var workplace=new Snapshot{Loaded=DateTime.Now};
            var records=new WorkPrefs();
            foreach(var service in new[]{WorkAi.Copilot,WorkAi.Gemini})
                records.Entries.Add(new WorkEvent{Service=service,Id=Guid.NewGuid().ToString("N"),Utc=DateTime.UtcNow.Ticks});
            records.Merge(workplace);workplace.PrepareList();Present(workplace);
            foreach(var b in companyFilters){
                string ai=(string)b.Tag;
                TestClick(b);
                WorkCheck(view.Count==1 && view[0].Provider==ai && Cell(view[0],0)==TeamGrid.HomeName(ai),"company filter");
                foreach(int width in new[]{930,1250,1840}){
                    ClientSize=new Size(width,1020);LayoutUi();
                    WorkCheck(companyFilters.Last().Right<=grid.Right && b.Width>50 && b.Bottom<grid.Top,"company filter fit");
                }
                TestClick(workFilters[0]);
            }
            WorkCheck(!Visible && !tray.Visible && !periodic.Enabled,"no live polling");
            Console.WriteLine("Work list: all seven AIs, status filters, privacy, Fugu routing and layout passed.");
        }
    }
}
