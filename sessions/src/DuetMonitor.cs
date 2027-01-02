using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace UsageSessions
{
    // Display-only sponsor credits. They never enter the quota, expense or sharing streams.
    internal sealed class DuetCredits
    {
        internal decimal Used,Limit,DayUsed,DayLimit;
        internal string Reset,DayReset;
        internal DateTime Seen;
        internal bool Desktop,Previous,WebProfile;
        internal string Source {get{return Previous?"前回":Desktop?"アプリ":WebProfile?"専用接続":"Web";}}
        internal bool Visible(DateTime now){return Previous?DuetHistory.Available(this,now):Fresh(now);}
        internal DuetCredits LastSeen(){
            var copy=(DuetCredits)MemberwiseClone();copy.Previous=true;return copy;
        }
        internal bool Fresh(DateTime now){return WebProfile?Seen>now.AddMinutes(-10) && DuetHistory.Available(this,now):Seen<=now && Seen>now.AddSeconds(-65);}
        internal static string Amount(decimal value){return "$"+value.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);}
    }
    internal partial class Snapshot
    {
        internal DuetCredits Duet;
        internal bool ShowDuet;
    }

    // The two balances describe overlapping periods of the same credit.
    // Never activate a tab or query a service. The last pair stays local.
    internal sealed class DuetMonitor
    {
        const string Heading="Claude Duet クレジット", Day="24 時間の上限";
        const string Dollars=@"(?:0|[1-9][0-9]{0,6}|[1-9][0-9]{0,2}(?:,[0-9]{3}){1,2})(?:\.[0-9]{1,2})?";
        static readonly Regex Usage=new Regex(@"\A\$(?<used>"+Dollars+@")\s*/\s*\$(?<total>"+Dollars+@")\s*USD\s*使用済み\z");
        static readonly Regex Reset=new Regex(@"\A(?<time>[01]?[0-9]|2[0-3]):(?<min>[0-5][0-9])\s*[(（](?<dow>[月火水木金土日])(?:曜日)?[)）]\s*にリセット\z");
        static bool Pair(string text,string reset,double bar,out decimal used,out decimal limit,out string when){
            used=limit=0;when="";
            if(text==null || reset==null || text.Length>70 || reset.Length>36 || !(bar>=0 && bar<=100))return false;
            var m=Usage.Match(text.Trim());var r=Reset.Match(reset.Trim());
            if(!m.Success || !r.Success)return false;
            var culture=CultureInfo.InvariantCulture;
            used=decimal.Parse(m.Groups["used"].Value,culture);limit=decimal.Parse(m.Groups["total"].Value,culture);
            if(limit<=0 || used>limit || Math.Abs((double)(used*100/limit)-bar)>0.05)return false;
            when=r.Groups["dow"].Value+"曜 "+r.Groups["time"].Value+":"+r.Groups["min"].Value;
            return true;
        }
        internal static DuetCredits Parse(string[] lines,double weekPercent,double dayPercent,DateTime now){
            if(lines==null || lines.Length!=5 || lines[2]!=Day)return null;
            var d=new DuetCredits{Seen=now};
            return Pair(lines[1],lines[0],weekPercent,out d.Used,out d.Limit,out d.Reset) &&
                Pair(lines[4],lines[3],dayPercent,out d.DayUsed,out d.DayLimit,out d.DayReset)?d:null;
        }
        static PropertyCondition TypeIs(ControlType t){return new PropertyCondition(AutomationElement.ControlTypeProperty,t);}
        static double Percent(AutomationElement meter,string expected){
            object raw;
            if(meter.Current.Name!=expected || !meter.TryGetCurrentPattern(RangeValuePattern.Pattern,out raw))return -1;
            var info=((RangeValuePattern)raw).Current;
            return info.Minimum==0 && info.Maximum==100?info.Value:-1;
        }
        internal static DuetCredits Read(){
            DuetCredits desktop=null;
            try{desktop=DuetDesktop.Read();}catch{}
            if(desktop!=null)return desktop;
            var page=ClaudeWeb.UsageDocument();
            if(page==null || !ClaudeWeb.Visible(page))return null;
            var sample=ReadGroup(page);
            return ClaudeWeb.Visible(page)?sample:null;
        }
        internal static DuetCredits ReadGroup(AutomationElement page){
            var groups=page.FindAll(TreeScope.Descendants,new AndCondition(TypeIs(ControlType.Group),
                new PropertyCondition(AutomationElement.NameProperty,Heading)));
            if(groups.Count!=1)return null;
            var group=groups[0];
            var bars=group.FindAll(TreeScope.Descendants,TypeIs(ControlType.ProgressBar));
            if(bars.Count!=2)return null;
            var text=group.FindAll(TreeScope.Descendants,TypeIs(ControlType.Text));
            if(text.Count!=5)return null;
            var lines=text.Cast<AutomationElement>().Select(p=>p.Current.Name).ToArray();
            return Parse(lines,Percent(bars[0],Heading),Percent(bars[1],Day),DateTime.UtcNow);
        }
        readonly object gate=new object();
        DuetCredits current,saved;
        DateTime due;
        bool enabled,busy;
        int generation;
        internal void Set(bool active){
            lock(gate){
                generation++;enabled=active;due=DateTime.MinValue;
                if(!active){current=saved=null;DuetHistory.Forget();}
                else current=saved=DuetHistory.Load();
            }
        }
        internal DuetCredits Latest(out bool show,bool probe=true,Action changed=null){
            lock(gate){
                show=enabled;
                if(!enabled)return null;
                var now=DateTime.UtcNow;
                if(probe && !busy && (now>=due || due>now.AddSeconds(30))){
                    busy=true;
                    int id=generation;
                    ThreadPool.QueueUserWorkItem(delegate{
                        DuetCredits next=null;
                        try{next=Read();}catch{}
                        lock(gate){
                            busy=false;
                            if(id!=generation || !enabled)return;
                            var at=DateTime.UtcNow;
                            if(next!=null && DuetHistory.Available(next,at)){
                                current=next;
                                if(!DuetHistory.Same(saved,next) || next.Seen>=saved.Seen.AddMinutes(2)){
                                    DuetHistory.Save(next);
                                    saved=next;
                                }
                            }else if(DuetHistory.Available(current,at)){
                                if(!current.Previous){current=current.LastSeen();DuetHistory.Save(current);}
                            }else if(current!=null){
                                current=saved=null;DuetHistory.Forget();
                            }
                            due=at.AddSeconds(23);
                        }
                        if(changed!=null)changed();
                    });
                }
                return current!=null && current.Visible(now)?current:null;
            }
        }
    }
}
