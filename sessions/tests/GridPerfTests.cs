using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions {
    // A fresh test process only. No Show, Shown event, live polling, login or saved user data.
    internal static class GridPerfTests {
        [STAThread]
        static int Main(string[] args) {
            try {
                string path=Path.Combine(Path.GetTempPath(),"UsageSessions-grid-"+Guid.NewGuid().ToString("N"));
                const BindingFlags flags=BindingFlags.Static | BindingFlags.NonPublic;
                typeof(Feeds).GetField("Root",flags).SetValue(null,path);
                typeof(Feeds).GetField("Folder",flags).SetValue(null,Path.Combine(path,"feeds"));
                ProfileRun.Root=Path.Combine(path,"Profiles");
                if(Feeds.Root!=path || Prefs.PathName!=Path.Combine(path,"view.json") || Directory.Exists(path))
                    throw new InvalidOperationException("Grid state was not isolated");
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
                using(var w=new Window(signal,true)) w.ExerciseGrid(args.Length>0?int.Parse(args[0]):5200);
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
    internal sealed partial class PromptCenter {
        static void HistoryExpect(bool ok,string label){if(!ok)throw new InvalidOperationException("History: "+label);}
        internal void ExerciseHistory(int size,Action<string,int,Action<int>> measure){
            // Never show this page. Shown would read real sharing settings.
            var handles=new[]{Handle,table.Handle};
            var now=DateTime.UtcNow;
            for(int i=0;i<size;i++){
                var entry=new PromptItem{Provider=Feeds.Sources[i%6],Utc=now.AddMinutes(-i),Text="fixture "+i.ToString("D5")+" "+new string('x',120)};
                view.Entries.Add(new Item{Person="Person "+(i%64),Entry=entry});
            }
            measure("history-initial-"+size,1,i=>Filter());
            HistoryExpect(table.RowCount==size,"row count");
            table.CurrentCell=table[0,size-30];
            table.FirstDisplayedScrollingRowIndex=size-33;
            measure("history-refresh-"+size,5,i=>Filter());
            using(var image=new Bitmap(table.Width,table.Height)){
                table.DrawToBitmap(image,table.ClientRectangle);
                measure("history-refresh-paint-"+size,8,i=>{
                    Filter();
                    table.DrawToBitmap(image,table.ClientRectangle);
                });
            }
            HistoryExpect(table.CurrentCellAddress.Y==size-30 && (string)table[1,size-30].Value=="Person "+((size-30)%64),"selection");
            HistoryExpect(table.FirstDisplayedScrollingRowIndex==size-33,"scroll");
            var keep=Current;
            view.Entries.RemoveAt(0);
            Filter();
            HistoryExpect(Current==keep && table.CurrentCellAddress.Y==size-31 && preview.Text==keep.Entry.Text && saveTemplate.Enabled,"follow selected entry");
            mask.Checked=true;
            HistoryExpect((string)table[1,0].Value=="—" && (string)table[4,0].Value=="非表示" && preview.Text=="" && !saveTemplate.Enabled,"mask");
            mask.Checked=false;
            HistoryExpect(((string)table[4,0].Value).StartsWith("fixture 00001"),"unmask");
            search.Text="fixture 00042";
            HistoryExpect(table.RowCount==1 && ((string)table[4,0].Value).StartsWith("fixture 00042"),"search");
            search.Text="43 FIXTURE 00043";
            HistoryExpect(table.RowCount==1 && preview.Text.StartsWith("fixture 00043"),"same count with different content");
            search.Text="person";
            HistoryExpect(table.RowCount==size-1,"single word across member labels");
            search.Clear();
            view.Entries.Clear();Filter();
            HistoryExpect(table.RowCount==0 && !preview.Text.Contains("fixture") && !saveTemplate.Enabled,"clear after removal");
            HistoryExpect(!Visible && !timer.Enabled,"no live polling");
        }
    }
    internal sealed partial class Window {
        static Snapshot TestRows(int count) {
            var s=new Snapshot{Loaded=DateTime.Now};
            for(int i=0;i<count;i++){
                var row=new Row{Provider=i%10<7?"Codex":Feeds.Sources[i%6],Id="sample-"+i,
                    Title="テスト作業 "+i.ToString("D5"),Detail="架空データ",Model="demo",
                    State=i%997==0?"作業中":i%100==1?"待機":i%4==0?"完了":"不明",Utc=s.Loaded.ToUniversalTime().AddSeconds(-i)};
                s.Rows.Add(row);
                if(i%7==1)s.Children.Add(row.Key);
            }
#if !BASELINE
            s.PrepareList(); // Production does this on a worker, outside Present.
#endif
            return s;
        }
        static void GridExpect(bool ok,string label){if(!ok)throw new InvalidOperationException("Grid: "+label);}
#if !BASELINE
        static void CheckMonthAndOrder(){
            var day=new DateTime(2025,6,15,11,0,0,DateTimeKind.Local);
            var s=new Snapshot{Loaded=day};
            var child=new Row{Provider="Codex",Id="child",State="作業中",Utc=day.ToUniversalTime()};
            s.Rows.AddRange(new[]{
                new Row{Provider="Codex",Id="one",State="完了",Utc=day.AddMonths(-1).ToUniversalTime()},
                new Row{Provider="Codex",Id="one",State="完了",Utc=day.ToUniversalTime()},
                new Row{Provider="Codex",Id="two",State="要確認",Utc=day.AddMonths(-1).ToUniversalTime()},
                new Row{Provider="Kimi",Id="one",State="待機",Utc=day.ToUniversalTime()},
                new Row{Provider="Kimi",Id="local",State="完了",Utc=day},
                new Row{Provider="Kimi",Id="",State="完了",Utc=day.ToUniversalTime()},
                new Row{Provider="Kimi",Id="future",State="完了",Utc=DateTime.UtcNow.AddDays(4)},
                child
            });
            s.Children.Add(child.Key);
            s.Live.Add(s.Rows[4].Key); // A completed but live process must not outrank waiting.
            var input=s.Rows.ToArray();
            s.PrepareList();
            GridExpect(s.Rows.SequenceEqual(input),"source order untouched");
            GridExpect(s.OrderedRows.Take(3).SequenceEqual(new[]{child,input[2],input[3]}),"rank");
            var expected=Activity.Local(s);
            foreach(var m in new[]{day,day.AddMonths(-1),day.AddMonths(1),day,DateTime.Now.AddDays(4)})
                foreach(string ai in Feeds.Sources){
                    var total=expected.Where(x=>x.Month==Activity.Period(m) && x.Provider==ai).Sum(x=>x.Count);
                    GridExpect(s.MonthCount(ai,m)==total,"local month roll-over");
                }
        }
#endif
        static void TimeGrid(string label,int n,Action<int> test){
            var ms=new List<double>();
            var clock=new Stopwatch();
            for(int i=0;i<n;i++){
                clock.Restart();test(i);clock.Stop();
                ms.Add(clock.Elapsed.TotalMilliseconds);
            }
            ms.Sort();
            Console.WriteLine("{0}: n={1} median={2:F2}ms p95={3:F2}ms max={4:F2}ms",label,n,ms[n/2],ms[(int)Math.Ceiling(n*.95)-1],ms[n-1]);
        }
        // A deliberately stalled disk writer isolates paint/reader contention from machine speed.
        static void DuringSave(Action action){
            var field=typeof(Desk).GetField("Gate",BindingFlags.NonPublic | BindingFlags.Static);
            GridExpect(field!=null,"writer gate");
            object gate=field.GetValue(null);
            bool timedOut=false;
            using(var ready=new ManualResetEvent(false))
            using(var release=new ManualResetEvent(false)){
                var worker=new Thread(delegate(){
                    lock(gate){ready.Set();timedOut=!release.WaitOne(650);}
                });
                worker.IsBackground=true;
                worker.Start();
                try{
                    GridExpect(ready.WaitOne(3000),"writer ready");
                    TimeGrid("scroll-paint-with-650ms-writer",1,i=>action());
                }finally{release.Set();worker.Join();}
            }
#if !BASELINE
            GridExpect(!timedOut,"paint must finish while the writer still holds the gate");
#else
            Console.WriteLine("Baseline waiting for writer: "+timedOut);
#endif
        }
        internal void ExerciseGrid(int count){
            GridExpect(count>=1000,"at least 1000 rows");
#if !BASELINE
            CheckMonthAndOrder();
            using(var f=new PromptCenter(()=>new Snapshot()))f.ExerciseHistory(Math.Min(count,5000),TimeGrid);
#endif
            ClientSize=new Size(1250,1100);
            var handles=new[]{Handle,home.Handle,grid.Handle};
            GridExpect(!Visible && !tray.Visible && !periodic.Enabled,"hidden");
            var a=TestRows(count);
            var b=TestRows(count);
            TimeGrid("first",1,i=>Present(a));
            GridExpect(grid.RowCount==count && view.Count==count,"count");
            int late=count-100;
            grid.CurrentCell=grid[0,3];grid.Rows[4].Selected=true;
            grid.FirstDisplayedScrollingRowIndex=late;
            GridExpect(grid.FirstDisplayedScrollingRowIndex==late,"late offset");
#if !BASELINE
            bool originalMode=grid.FullRowTree;
            grid.UseFullTree(true);
            var accessible=grid.AccessibilityObject;
            int total=accessible.GetChildCount();
            GridExpect(total>=count+1 && accessible.GetChild(1)==grid.Rows[0].AccessibilityObject,"full tree for screen readers");
            grid.UseFullTree(false);
            int visible=grid.DisplayedRowCount(true);
            GridExpect(visible>0 && accessible.GetChildCount()==total-count+visible,"bounded visible tree");
            GridExpect(accessible.GetChild(0)!=null && accessible.GetChild(1)==grid.Rows[late].AccessibilityObject,"header and first visible row");
            GridExpect(accessible.GetChild(visible)==grid.Rows[late+visible-1].AccessibilityObject,"last visible row");
            GridExpect(accessible.GetChild(-1)==null && accessible.GetChild(accessible.GetChildCount())==null,"accessible bounds");
            grid.FirstDisplayedScrollingRowIndex=0;
            GridExpect(accessible.GetChild(1)==grid.Rows[0].AccessibilityObject,"viewport follows scroll");
            grid.FirstDisplayedScrollingRowIndex=late;
            GridExpect(grid.PendingViewport && resumeList.Enabled,"defer reorder event");
            scrollQuiet.Reset();TryPresent();
            GridExpect(!grid.PendingViewport && !resumeList.Enabled,"flush reorder event");
            grid.UseFullTree(originalMode);
#endif
            var picked=new HashSet<string>(SelectedTasks().Select(x=>x.Key));
            GridExpect(picked.Count==2,"selection");
            TimeGrid("refresh-late",8,i=>Present(i%2==0?b:a));
            GridExpect(grid.FirstDisplayedScrollingRowIndex==late,"restore late offset");
            GridExpect(picked.SetEquals(SelectedTasks().Select(x=>x.Key)),"restore selection");
            TimeGrid("filter",8,i=>Filter());
            using(var bitmap=new Bitmap(grid.Width,grid.Height)){
                grid.DrawToBitmap(bitmap,grid.ClientRectangle);
                int range=count-150;
                TimeGrid("scroll-paint",32,i=>{
                    grid.FirstDisplayedScrollingRowIndex=range*(i+1)/32;
                    grid.DrawToBitmap(bitmap,grid.ClientRectangle);
                });
                TimeGrid("scroll-refresh-paint",8,i=>{
                    grid.FirstDisplayedScrollingRowIndex=range-100+i*9;
                    Present(i%2==0?b:a);
                    grid.DrawToBitmap(bitmap,grid.ClientRectangle);
                });
                DuringSave(()=>{
                    grid.FirstDisplayedScrollingRowIndex=late;
                    grid.DrawToBitmap(bitmap,grid.ClientRectangle);
                });
            }
            sort=3;descending=true;
            Filter();
            GridExpect(view[0].Title.EndsWith((count-1).ToString("D5")),"sort");
            grid.CurrentCell=grid[0,late+2];grid.Rows[late+3].Selected=true;
            grid.FirstDisplayedScrollingRowIndex=late;
            string current=view[grid.CurrentCell.RowIndex].Key;
            picked=new HashSet<string>(SelectedTasks().Select(x=>x.Key));
            var next=TestRows(count+1);
            Present(next);
            GridExpect(view[0].Title.EndsWith(count.ToString("D5")),"sorted refresh");
            GridExpect(view[grid.CurrentCell.RowIndex].Key==current,"current key");
            GridExpect(picked.SetEquals(SelectedTasks().Select(x=>x.Key)),"selected keys");
            GridExpect(Math.Abs(grid.FirstDisplayedScrollingRowIndex-late)<=1,"scrolled offset after insert");
#if !BASELINE
            var pending=TestRows(count+2);
            var newest=TestRows(count+3);
            var originalKeys=view.Select(x=>x.Key).ToArray();
            int top=grid.FirstDisplayedScrollingRowIndex;
            scrollQuiet.Restart();
            AutomaticTeamUpdate(()=>team.SetPeople(new List<MemberUsage>(),DateTime.UtcNow,false));
            TryPresent();
            GridExpect(pendingLayout && resumeList.Enabled,"member-only layout waits during scroll");
            scrollQuiet.Reset();
            TryPresent();
            GridExpect(!pendingLayout && !resumeList.Enabled,"member-only layout resumes");
            scrollQuiet.Restart();
            queued=pending;
            TryPresent();
            GridExpect(data==next && queued==pending && resumeList.Enabled,"defer refresh during scroll");
            scrollQuiet.Restart();
            queued=newest;
            TryPresent();
            GridExpect(data==next && queued==newest && view.Select(x=>x.Key).SequenceEqual(originalKeys),"coalesce without reordering");
            GridExpect(grid.FirstDisplayedScrollingRowIndex==top,"do not move thumb during refresh");
            scrollQuiet.Reset();
            TryPresent();
            GridExpect(data==newest && queued==null && !resumeList.Enabled && view.Count==count+3,"use latest on release");
            GridExpect(view[0].Title.EndsWith((count+2).ToString("D5")),"queued sort");
            GridExpect(view[grid.CurrentCell.RowIndex].Key==current && picked.SetEquals(SelectedTasks().Select(x=>x.Key)),"queued selection");
            GridExpect(view[grid.FirstDisplayedScrollingRowIndex].Key==originalKeys[top],"queued viewport anchor");
            Present(next);
#endif
            query.Text="テスト作業 00042";
            Filter();
            GridExpect(view.Count==1 && view[0].Id=="sample-42" && grid.RowCount==1,"filtered by title");
#if !BASELINE
            grid.UseFullTree(false);
            GridExpect(accessible.GetChild(1)==grid.Rows[0].AccessibilityObject,"small filtered results");
            grid.UseFullTree(originalMode);
#endif
            query.Text="no-match-for-this-key";
            Filter();
            GridExpect(view.Count==0 && grid.RowCount==0 && SelectedTasks().Count==0,"empty results");
            query.Clear();
            Filter();
            GridExpect(view.Count==count+1 && grid.RowCount==view.Count,"clear search");
            children.Checked=false;
            GridExpect(view.Count==next.Rows.Count-next.Children.Count && !view.Any(x=>next.Children.Contains(x.Key)),"exclude children");
            children.Checked=true;
            provider.SelectedIndex=provider.Items.IndexOf("Codex");
            GridExpect(view.Count>0 && view.All(x=>x.Provider=="Codex"),"provider");
            mask.Checked=true;
            GridExpect((string)grid[3,0].Value=="非表示" && (string)grid[1,0].Value=="—" && (string)grid[7,0].Value=="—","masked cells");
            mask.Checked=false;
            GridExpect((string)grid[3,0].Value==view[0].Title,"unmask");
            GridExpect(!Visible && !tray.Visible && !periodic.Enabled,"no background work");
            Console.WriteLine("Grid checks passed ({0} rows).",count);
        }
    }
}
