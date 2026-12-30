using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace UsageSessions
{
    // Read-only probe. Never navigates a browser. The setup button opens the official page.
    internal static class Sakana
    {
        internal const string Page="https://console.sakana.ai/billing";
        const string OpenHint="Sakana Console の「請求」概要を開いてください";
        internal static bool Billing(string value)
        {
            Uri u;
            return Uri.TryCreate(value,UriKind.Absolute,out u) && u.Scheme=="https" &&
                u.IsDefaultPort && u.IdnHost=="console.sakana.ai" && u.UserInfo=="" &&
                (u.AbsolutePath=="/billing" || u.AbsolutePath=="/billing/") &&
                (u.Query=="" || u.Query=="?tab=overview");
        }
        static readonly Regex Bar=new Regex(
            @"^(5\s*時間|週間|5[ -]?(?:hours?|h)|weekly|week)\s*[:：]\s*(100(?:\.0+)?|[0-9]{1,2}(?:\.[0-9]{1,3})?)\s*%\s*(使用中|使用済み|used)$",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        internal static List<Quota> Parse(IEnumerable<string> labels, DateTime now)
        {
            var results=new List<Quota>();
            foreach(var value in labels)
            {
                if(String.IsNullOrEmpty(value)||value.Length>90)continue;
                var match=Bar.Match(value.Trim());
                if(!match.Success)continue;
                string label=match.Groups[1].Value.StartsWith("5")?"5時間":"週間";
                if(results.Any(q=>q.Label==label))return new List<Quota>();
                double used=Double.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture);
                results.Add(new Quota{Provider="Sakana",Label=label,Remaining=100-used,Utc=now,
                    Detail="Sakana AI Console「請求」の画面表示 ・ サーバー更新時刻不明"});
            }
            // A complete pair distinguishes the plan panel from unrelated progress indicators.
            return results.Count==2?results.OrderBy(q=>q.Label=="5時間"?0:1).ToList():new List<Quota>();
        }
        static Condition Is(AutomationProperty prop,object val){return new PropertyCondition(prop,val);}
        static bool OnBilling(AutomationElement document)
        {
            object pattern;
            return document.TryGetCurrentPattern(ValuePattern.Pattern,out pattern) &&
                Billing(((ValuePattern)pattern).Current.Value);
        }
        static readonly string[] PlanHeadings={"Current plan","Your plan","Subscription","Plan",
            "現在のプラン","ご契約プラン","プラン","サブスクリプション"};
        static readonly Dictionary<string,string> Tiers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
            {"Standard","Standard"},{"Pro","Pro"},{"Max","Max"},
            {"スタンダード","Standard"},{"プロ","Pro"},{"マックス","Max"}};
        internal static string ParsePlan(IEnumerable<string> labels)
        {
            bool heading=false;
            string found="";
            foreach(var text in labels)
            {
                if(String.IsNullOrEmpty(text))continue;
                if(PlanHeadings.Contains(text,StringComparer.OrdinalIgnoreCase))heading=true;
                string tier;
                if(!Tiers.TryGetValue(text,out tier))continue;
                if(found!="" && found!=tier)return "";
                found=tier;
            }
            return heading?found:"";
        }
        static string CurrentPlan(AutomationElement doc,AutomationElementCollection bars)
        {
            if(bars.Count!=2 || doc.Current.IsOffscreen)return "";
            // Only inspect known static labels around the two quota bars. Do not collect
            // account details, amounts, or text from the rest of the billing page.
            var filter=new AndCondition(Is(AutomationElement.ControlTypeProperty,ControlType.Text),
                new OrCondition(PlanHeadings.Concat(Tiers.Keys).Select(n=>(Condition)new PropertyCondition(
                    AutomationElement.NameProperty,n,PropertyConditionFlags.IgnoreCase)).ToArray()));
            var scope=bars[0];
            for(int depth=0;depth<4;depth++)
            {
                scope=TreeWalker.ControlViewWalker.GetParent(scope);
                if(scope==null || scope.Current.ControlType==ControlType.Document || !OnBilling(doc))break;
                var controls=scope.FindAll(TreeScope.Descendants,Is(AutomationElement.ControlTypeProperty,ControlType.ProgressBar));
                if(controls.Count!=2 || !Automation.Compare(controls[0],bars[0]) || !Automation.Compare(controls[1],bars[1]))continue;
                var matches=scope.FindAll(TreeScope.Descendants,filter);
                if(matches.Count>12)return "";
                return ParsePlan(matches.Cast<AutomationElement>().Select(t=>t.Current.Name));
            }
            return "";
        }
        static List<Quota> Read(AutomationElement window,out string plan)
        {
            plan="";
            var result=new List<Quota>();
            using(var p=Process.GetProcessById(window.Current.ProcessId))
                if(!p.ProcessName.Equals("chrome",StringComparison.OrdinalIgnoreCase) &&
                   !p.ProcessName.Equals("msedge",StringComparison.OrdinalIgnoreCase))return result;
            var doc=window.FindFirst(TreeScope.Descendants,new AndCondition(
                Is(AutomationElement.ControlTypeProperty,ControlType.Document),
                Is(AutomationElement.NameProperty,"Sakana AI Console")));
            if(doc==null || !OnBilling(doc))return result;
            var bars=doc.FindAll(TreeScope.Descendants,Is(AutomationElement.ControlTypeProperty,ControlType.ProgressBar));
            if(bars.Count>8 || !OnBilling(doc))return result;
            var labels=bars.Cast<AutomationElement>().Select(b=>b.Current.Name).ToArray();
            if(!OnBilling(doc))return result;
            result=Parse(labels,DateTime.UtcNow);
            if(result.Count==2)
            {
                try { plan=CurrentPlan(doc,bars); }
                catch(ElementNotAvailableException){}
                catch(InvalidOperationException){}
                catch(System.Runtime.InteropServices.COMException){}
                catch(UnauthorizedAccessException){}
            }
            return OnBilling(doc)?result:new List<Quota>();
        }
        static AutomationElementCollection Windows()
        {
            var names=new[]{"Sakana AI Console","Sakana AI Console - Google Chrome",
                "Sakana AI Console - Microsoft Edge"};
            var filter=new AndCondition(Is(AutomationElement.ClassNameProperty,"Chrome_WidgetWin_1"),
                new OrCondition(names.Select(n=>Is(AutomationElement.NameProperty,n)).ToArray()));
            return AutomationElement.RootElement.FindAll(TreeScope.Children,filter);
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int action);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        internal static void Open()
        {
            foreach(AutomationElement window in Windows())
            {
                using(var p=Process.GetProcessById(window.Current.ProcessId))
                    if(p.ProcessName!="chrome" && p.ProcessName!="msedge")continue;
                var handle=new IntPtr(window.Current.NativeWindowHandle);
                if(IsIconic(handle))ShowWindowAsync(handle,9);
                SetForegroundWindow(handle);
                return;
            }
            using(Process.Start(new ProcessStartInfo(Page){UseShellExecute=true})){}
        }
        internal static List<Quota> Probe(out string status)
        {
            status=OpenHint;
            var result=new List<Quota>();
            string plan="";
            foreach(AutomationElement window in Windows())
            {
                try
                {
                    string candidate;
                    var values=Read(window,out candidate);
                    if(values.Count==0)
                    {
                        if(IsIconic(new IntPtr(window.Current.NativeWindowHandle)))
                            status="Sakana を最小化から戻し「請求」を表示";
                        continue;
                    }
                    if(result.Count>0)
                    {
                        status="複数の請求画面を検出 ・ 対象を1つにしてください";
                        return new List<Quota>();
                    }
                    result=values;
                    plan=candidate;
                    status="請求画面の表示値 ・ 更新時刻は画面に依存";
                }
                catch(ElementNotAvailableException){}
                catch(InvalidOperationException){}
                catch(System.Runtime.InteropServices.COMException){}
                catch(UnauthorizedAccessException){}
            }
            if(plan!="") PlanCache.Observe("Sakana",plan);
            return result;
        }
    }
}
