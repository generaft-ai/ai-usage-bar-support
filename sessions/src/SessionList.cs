using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    internal partial class Snapshot
    {
        // Desktop signals have no shareable transcript. Keep them outside Rows
        // so exports, automatic sharing and monthly conversation totals cannot
        // mistake a PC activity indicator for a new conversation.
        internal readonly List<Row> DesktopSignals=new List<Row>();
        internal IEnumerable<Row> WorkRows {get{return Rows.Concat(DesktopSignals);}}
        internal List<string> WorkProviders {get{return Feeds.QuotaSources.Concat(Providers).Distinct().ToList();}}
        // A snapshot is complete after the collectors, dispatch and local overrides.
        // Never reorder Rows: exports and the other views use the source order.
        List<Row> ordered;
        Dictionary<string,int> monthly;
        string month;
        int Rank(Row r){
            if(r.State=="作業中")return 0;
            if(r.State=="要確認")return 1;
            return Live.Contains(r.Key)?2:3;
        }
        internal List<Row> OrderedRows {
            get {return ordered??(ordered=WorkRows.OrderBy(Rank).ThenByDescending(r=>r.Utc).ToList());}
        }
        internal void PrepareList(){
            ordered=WorkRows.OrderBy(Rank).ThenByDescending(r=>r.Utc).ToList();
            PrepareMonth(DateTime.Now);
        }
        void PrepareMonth(DateTime local){
            // Use the same inclusion rules as the activity and expense reports.
            month=Activity.Period(local);
            monthly=new Dictionary<string,int>();
            foreach(var r in Activity.Latest(this,DateTime.UtcNow)){
                var t=r.Utc.ToLocalTime();
                if(t.Month!=local.Month || t.Year!=local.Year)continue;
                int count;monthly.TryGetValue(r.Provider,out count);
                monthly[r.Provider]=count+1;
            }
        }
        internal int MonthCount(string provider,DateTime local){
            if(monthly==null || month!=Activity.Period(local))PrepareMonth(local);
            int count;monthly.TryGetValue(provider,out count);return count;
        }
    }

    internal sealed partial class Window
    {
        // Keep one representative per AI in reach even when another provider
        // owns thousands of newer rows. Explicit column sorts remain exact.
        internal static List<Row> ShowProvidersFirst(List<Row> rows,bool showModels=true){
            var seen=new HashSet<string>();
            var families=new HashSet<string>();
            var examples=new List<Row>();
            var first=new List<Row>();
            var rest=new List<Row>();
            foreach(var r in rows){
                string family=showModels?Antigravity.Family(r):"";
                bool newFamily=family!="" && families.Add(family);
                if(seen.Add(r.WorkProvider))first.Add(r);
                else if(newFamily)examples.Add(r);
                else rest.Add(r);
            }
            if(first.Count<2 && examples.Count==0)return rows;
            first.AddRange(examples);
            first.AddRange(rest);
            return first;
        }
        readonly Timer searchDelay=new Timer{Interval=150}, resumeList=new Timer{Interval=90};
        readonly Stopwatch scrollQuiet=new Stopwatch();
        Snapshot queued;
        bool pendingLayout,autoTeam;
        bool Scrolling {
            get {return grid.Tracking || (scrollQuiet.IsRunning && scrollQuiet.ElapsedMilliseconds<220);}
        }
        void AutomaticTeamUpdate(Action update){
            autoTeam=true;
            try{update();}finally{autoTeam=false;}
        }
        void TeamChanged(){
            // Member and account polls complete independently of the session scan.
            // Apply their data immediately, but don't move a scrollbar being dragged.
            if(autoTeam && Scrolling){
                pendingLayout=true;
                if(!resumeList.Enabled)resumeList.Start();
                return;
            }
            pendingLayout=false;
            LayoutUi();
        }
        void TryPresent(){
            if((queued!=null || pendingLayout || grid.PendingViewport) && !quit && Scrolling){
                // Keep only the newest completed scan until the user lets go.
                // Collection, sharing, and quota reads continue independently.
                if(!resumeList.Enabled)resumeList.Start();
                return;
            }

            var result=queued;queued=null;
            if(result!=null && !quit)Present(result);
            if(pendingLayout && !quit)TeamChanged();
            if(!quit)grid.AnnounceViewport();
            if(quit || (queued==null && !pendingLayout && !grid.PendingViewport))resumeList.Stop();
        }
        void BindView(List<Row> nextRows,bool refreshData){
            int top=refreshData?grid.FirstDisplayedScrollingRowIndex:0;
            int current=grid.CurrentCellAddress.Y;
            bool initial=view.Count==0;
            string active=current>=0 && current<view.Count?view[current].Key:null;
            string anchor=refreshData && top>0 && top<view.Count?view[top].Key:null;
            // Avoid selecting a far-off current cell on every scan. DataGridView
            // would scroll to it and then back even if nothing had changed.
            bool stable=nextRows.Count==view.Count;
            if(stable)for(int i=0;i<view.Count;i++){
                if(view[i].Key!=nextRows[i].Key){stable=false;break;}
            }
            if(stable){view=nextRows;return;}
            var selected=new HashSet<string>(SelectedTasks().Select(r=>r.Key));
            view=nextRows;
            if(grid.RowCount-view.Count>128)grid.Rows.Clear();
            if(grid.RowCount!=view.Count)grid.RowCount=view.Count;
            if(view.Count==0)return;
            int pos=active==null?0:view.FindIndex(r=>r.Key==active);
            if(pos<0){pos=0;top=0;}
            if(anchor!=null){
                int found=view.FindIndex(r=>r.Key==anchor);
                if(found>=0)top=found;
            }
            if(grid.CurrentCellAddress.Y!=pos)grid.CurrentCell=grid[0,pos];
            if(!initial || selected.Count!=0){
                grid.ClearSelection();
                if(selected.Count!=0){
                    for(int i=0;i<view.Count && selected.Count!=0;i++)
                        if(selected.Remove(view[i].Key))grid.Rows[i].Selected=true;
                }
            }
            top=Math.Min(top,view.Count-1);
            if(top>=0 && grid.FirstDisplayedScrollingRowIndex!=top)grid.FirstDisplayedScrollingRowIndex=top;
        }
    }
}
