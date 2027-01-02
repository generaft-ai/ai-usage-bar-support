using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace UsageSessions
{
    // Optional, display-only fallback. No browser navigation, cookies, requests or
    // account identifiers. Only the official page in one visible Chrome/Edge tab.
    internal sealed class ClaudeWeb
    {
        internal const string Page="https://claude.ai/settings/usage";
        const string Tag="Claude Web 表示値（CLI とのアカウント未照合・共有対象外・更新時刻不明）";
        static readonly string[] Session={"Current session","現在のセッション"};
        const string ThisWeek="今週";
        static readonly string[] Week={"All models","すべてのモデル","全モデル","すべてのモデル対象",ThisWeek};
        static readonly string[] Models=Allowance.ClaudeModels.Concat(Allowance.JointClaudeNames).ToArray();
        static readonly string[] All=Session.Concat(Week).Concat(Models.SelectMany(m=>
            new[]{m,m+" only",m+" のみ",m+"のみ"})).ToArray();

        // An allow-list of headings, never model names inferred from a conversation.
        internal static string LimitLabel(string name)
        {
            if(Session.Contains(name,StringComparer.OrdinalIgnoreCase))return "5時間";
            if(Week.Contains(name,StringComparer.OrdinalIgnoreCase))return "7日";
            if(!All.Contains(name,StringComparer.OrdinalIgnoreCase))return null;
            return Allowance.ClaudeModelName(Regex.Replace(name,@"(?: only| ?のみ)\z","",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));
        }
        internal static bool HasUsageSections(IEnumerable<string> labels)
        {
            var keys=new HashSet<string>(labels,StringComparer.Ordinal);
            return keys.Count>=2 && (keys.Contains("7日") || (keys.Contains("Opus") &&
                (keys.Contains(Allowance.JointClaudeScope) || keys.Contains("Fable") || keys.Contains("Mythos"))));
        }
        static readonly Regex Usage=new Regex(
            @"^(?:(?<p>100(?:\.0+)?|[0-9]{1,2}(?:\.[0-9]{1,3})?)\s*[%％]\s*(?:used|使用済み|使用済|使用中|使用|を使用中|を使用)|(?:使用済み|使用中|使用率|使用量)\s*[:：]?\s*(?<p>100(?:\.0+)?|[0-9]{1,2}(?:\.[0-9]{1,3})?)\s*[%％])$",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);

        internal static bool IsWeb(Quota q){return q!=null && q.Provider=="Claude Code" && q.Detail==Tag;}
        internal static bool IsPage(string value)
        {
            // Browser documents report a complete URL. Do not accept other sections,
            // subdomains, login redirects, query parameters, frames, or userinfo.
            return String.Equals(value,Page,StringComparison.Ordinal) ||
                String.Equals(value,Page+"/",StringComparison.Ordinal) ||
                String.Equals(value,"https://claude.ai/new#settings/usage",StringComparison.Ordinal);
        }
        internal static double? Remaining(string text)
        {
            if(String.IsNullOrEmpty(text) || text.Length>48)return null;
            var m=Usage.Match(text.Trim());
            return m.Success?(double?)(100-double.Parse(m.Groups["p"].Value,CultureInfo.InvariantCulture)):null;
        }

        // The Japanese weekly card has a bare percent. It is usage only in this
        // specific layout, paired with a separate, explicitly named Fable card.
        // The optional Claude Code breakdown and Fable's share ceiling are labels.
        const string Pct=@"(?:100(?:\.0+)?|[0-9]{1,2}(?:\.[0-9]{1,3})?)[%％]";
        const string Reset=@"(?:[01]?[0-9]|2[0-3])[:：][0-5][0-9][(（][月火水木金土日]曜日[)）]にリセット";
        const string Day=@"現在[:：]7日中[1-7]日目";
        // Some accessibility trees append an adjacent card to this group.
        // Only an explicit section boundary can follow a complete observation.
        const string EndCard=@"(?=\z|(?:Claude)?Duetクレジット|当社が負担する使用量)";
        static readonly Regex WeekCard=new Regex(
            @"\A今週(?:[1-9][0-9]?(?:\.[0-9]+)?倍)?"+Reset+Day+@"(?<used>"+Pct+@")(?:ClaudeCode"+Pct+@")?"+EndCard);
        static readonly Regex FableCard=new Regex(
            @"\AFable週間の利用上限の最大"+Pct+"(?:"+Reset+")?(?:"+Day+@")?Fableの上限の(?<used>"+Pct+")"+EndCard);
        static double? CardRemaining(Regex format,IEnumerable<string[]> scopes)
        {
            foreach(var parts in scopes)
            {
                if(parts.Length>24 || parts.Any(t=>t==null || t.Length>96))return null;
                // Chrome may split light-weight labels and numbers across text nodes.
                var m=format.Match(Regex.Replace(String.Concat(parts),@"\s+",""));
                if(!m.Success)continue;
                string used=m.Groups["used"].Value.TrimEnd('%','％');
                return 100-double.Parse(used,CultureInfo.InvariantCulture);
            }
            return null;
        }
        internal static List<Quota> JapaneseWeekly(IEnumerable<string[]> week,IEnumerable<string[]> fable)
        {
            var total=CardRemaining(WeekCard,week);
            var model=CardRemaining(FableCard,fable);
            if(!total.HasValue || !model.HasValue)return new List<Quota>();
            return WeeklyQuotas(total.Value,model);
        }
        static List<Quota> WeeklyQuotas(double total,double? model)
        {
            var result=new List<Quota>();
            var now=DateTime.UtcNow;
            result.Add(new Quota{Provider="Claude Code",Label="7日",Remaining=total,Detail=Tag,Utc=now});
            if(model.HasValue)result.Add(new Quota{Provider="Claude Code",Label="Fable",Remaining=model.Value,Detail=Tag,Utc=now});
            return result;
        }
        static Condition Is(AutomationProperty key,object value){return new PropertyCondition(key,value);}
        static Condition Named(ControlType type,string name)
        {
            return new AndCondition(Is(AutomationElement.ControlTypeProperty,type),Is(AutomationElement.NameProperty,name));
        }
        static readonly Condition NowButton=Named(ControlType.Button,ThisWeek);
        static readonly Condition Labels=new OrCondition(NowButton,new AndCondition(
            Is(AutomationElement.ControlTypeProperty,ControlType.Text),
            new OrCondition(All.Select(n=>(Condition)new PropertyCondition(
                AutomationElement.NameProperty,n,PropertyConditionFlags.IgnoreCase)).ToArray())));
        internal static bool Visible(AutomationElement doc)
        {
            object pattern;
            return doc!=null && !doc.Current.IsOffscreen && doc.TryGetCurrentPattern(ValuePattern.Pattern,out pattern) &&
                IsPage(((ValuePattern)pattern).Current.Value);
        }
        internal static double? BarRemaining(string name,double low,double high,double used)
        {
            if((name!=ThisWeek && name!="Fable") || low!=0 || high!=100 ||
               Double.IsNaN(used) || used<0 || used>100)return null;
            return 100-used;
        }
        static double? ReadBar(AutomationElement doc,string name)
        {
            var bars=doc.FindAll(TreeScope.Descendants,Named(ControlType.ProgressBar,name));
            object pattern;
            if(bars.Count!=1 || !bars[0].TryGetCurrentPattern(RangeValuePattern.Pattern,out pattern))return null;
            var r=((RangeValuePattern)pattern).Current;
            return BarRemaining(name,r.Minimum,r.Maximum,r.Value);
        }
        // In the Japanese layout, the weekly bar is present even when collapsed.
        // Never expand a card, or use the Claude Code breakdown as the weekly total.
        static List<Quota> ReadBars(AutomationElement doc)
        {
            if(doc.FindAll(TreeScope.Descendants,Named(ControlType.Text,"ご利用状況")).Count!=1 ||
               doc.FindAll(TreeScope.Descendants,NowButton).Count!=1)return null;
            var total=ReadBar(doc,ThisWeek);
            if(!total.HasValue)return null;
            var fable=doc.FindAll(TreeScope.Descendants,Named(ControlType.Text,"Fable"));
            var model=fable.Count==1?ReadBar(doc,"Fable"):null;
            return WeeklyQuotas(total.Value,model);
        }
        static IEnumerable<string[]> Scopes(AutomationElement label,AutomationElement doc,int max)
        {
            var scope=label;
            for(int i=0;i<6;i++)
            {
                scope=TreeWalker.ControlViewWalker.GetParent(scope);
                if(scope==null || scope.Current.ControlType==ControlType.Document || !Visible(doc))yield break;
                var anchors=scope.FindAll(TreeScope.Descendants,Labels);
                if(anchors.Count!=1 || !Automation.Compare(anchors[0],label))yield break;
                // Restrict percentages to a small group around exactly one known heading.
                var parts=scope.FindAll(TreeScope.Descendants,new OrCondition(NowButton,
                    Is(AutomationElement.ControlTypeProperty,ControlType.Text)));
                if(parts.Count>max)yield break;
                yield return parts.Cast<AutomationElement>().Select(p=>p.Current.Name).ToArray();
            }
        }
        static double? Nearby(AutomationElement label,AutomationElement doc)
        {
            foreach(var parts in Scopes(label,doc,12))
            {
                double? found=null;
                foreach(string text in parts)
                {
                    double? value=Remaining(text);
                    if(!value.HasValue)continue;
                    if(found.HasValue)return null;
                    found=value;
                }
                if(found.HasValue)return found;
            }
            return null;
        }
        internal static List<Quota> Read(AutomationElement doc)
        {
            var result=new List<Quota>();
            if(!Visible(doc))return result;
            var bars=ReadBars(doc);
            if(bars!=null)return Visible(doc)?bars:result;
            var known=doc.FindAll(TreeScope.Descendants,Labels);
            if(known.Count<2 || known.Count>2+Allowance.ClaudeModels.Length+1 || !Visible(doc))return result;
            var weekly=known.Cast<AutomationElement>().FirstOrDefault(e=>e.Current.Name==ThisWeek);
            if(weekly!=null)
            {
                var fable=known.Cast<AutomationElement>().FirstOrDefault(e=>e.Current.Name=="Fable");
                if(known.Count!=2 || fable==null)return result;
                var pair=JapaneseWeekly(Scopes(weekly,doc,24),Scopes(fable,doc,24));
                return Visible(doc)?pair:result;
            }
            foreach(AutomationElement elem in known)
            {
                string label=LimitLabel(elem.Current.Name);
                var pct=Nearby(elem,doc);
                if(label==null || !pct.HasValue || result.Any(x=>x.Label==label))return new List<Quota>();
                result.Add(new Quota{Provider="Claude Code",Label=label,Remaining=pct.Value,
                    Detail=Tag,Utc=DateTime.UtcNow});
            }
            return Visible(doc) && HasUsageSections(result.Select(q=>q.Label)) ?
                result.OrderBy(q=>q.Label=="5時間"?0:q.Label=="7日"?1:2).ToList():new List<Quota>();
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        internal static AutomationElement UsageDocument()
        {
            AutomationElement page=null;
            var windows=AutomationElement.RootElement.FindAll(TreeScope.Children,
                Is(AutomationElement.ClassNameProperty,"Chrome_WidgetWin_1"));
            foreach(AutomationElement w in windows)
            {
                if(w.Current.IsOffscreen || IsIconic(new IntPtr(w.Current.NativeWindowHandle)) ||
                    w.Current.Name.IndexOf("Claude",StringComparison.OrdinalIgnoreCase)<0)continue;
                using(var proc=Process.GetProcessById(w.Current.ProcessId))
                {
                    if(!String.Equals(proc.ProcessName,"chrome",StringComparison.OrdinalIgnoreCase) &&
                       !String.Equals(proc.ProcessName,"msedge",StringComparison.OrdinalIgnoreCase))continue;
                }
                var doc=w.FindFirst(TreeScope.Descendants,Is(AutomationElement.ControlTypeProperty,ControlType.Document));
                if(doc==null || !Visible(doc))continue;
                if(page!=null)return null;
                page=doc;
            }
            return page;
        }
        static List<Quota> Probe()
        {
            var page=UsageDocument();
            return page==null?new List<Quota>():Read(page);
        }

        readonly object gate=new object();
        bool active,busy;
        int generation;
        DateTime due;
        List<Quota> current=new List<Quota>();
        internal void Set(bool enable)
        {
            lock(gate)
            {
                if(active==enable)return;
                generation++;
                active=enable;
                current.Clear();
                due=DateTime.MinValue;
            }
        }
        internal List<Quota> Fallback(bool probe=true,Action changed=null)
        {
            lock(gate)
            {
                var now=DateTime.UtcNow;
                if(!active)return new List<Quota>();
                if(probe && !busy && (now>=due || due>now.AddSeconds(30)))
                {
                    busy=true;
                    int id=generation;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        var result=new List<Quota>();
                        try{result=Probe();}catch(Exception){}
                        lock(gate)
                        {
                            busy=false;
                            if(generation!=id || !active)return;
                            current=result;due=DateTime.UtcNow.AddSeconds(23);
                        }
                        if(changed!=null)changed();
                    });
                }
                return current.Where(q=>q.Utc<=now && q.Utc>now.AddSeconds(-55)).ToList();
            }
        }
    }
}
