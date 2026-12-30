using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace UsageSessions
{
    // Read only the usage dialog in the official packaged Windows application.
    // Never activate a window, enumerate conversation content or drive a control.
    internal static class DuetDesktop
    {
        const string Family="Claude_pzs8sxrjxfjjc";
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackageFamilyName(IntPtr process,ref uint length,StringBuilder name);
        static bool Official(int pid){
            using(var p=Process.GetProcessById(pid)){
                if(!String.Equals(p.ProcessName,"claude",StringComparison.OrdinalIgnoreCase))return false;
                uint length=128;var name=new StringBuilder((int)length);
                return GetPackageFamilyName(p.Handle,ref length,name)==0 && name.ToString()==Family;
            }
        }
        internal static bool IsUsage(string value){
            if(ClaudeWeb.IsPage(value))return true;
            Uri u;
            return value!=null && value.Length<2048 && value.StartsWith("https://claude.ai/",StringComparison.Ordinal)
                && Uri.TryCreate(value,UriKind.Absolute,out u) && u.Host=="claude.ai" && u.IsDefaultPort
                && u.UserInfo=="" && u.Query=="" && u.Fragment=="#settings/usage";
        }
        static bool Usage(AutomationElement doc){
            object value;
            return doc.TryGetCurrentPattern(ValuePattern.Pattern,out value) && IsUsage(((ValuePattern)value).Current.Value);
        }
        static Condition Is(AutomationProperty p,object v){return new PropertyCondition(p,v);}
        static readonly Condition Settings=new AndCondition(Is(AutomationElement.ControlTypeProperty,ControlType.Window),
            Is(AutomationElement.NameProperty,"設定"));
        // Only traverse native window chrome. Stop at every document root, never
        // descend into another page even when a session is in the foreground.
        static IEnumerable<AutomationElement> Roots(AutomationElement window){
            var queue=new Queue<AutomationElement>();queue.Enqueue(window);
            for(int n=0;n<48 && queue.Count>0;n++){
                var node=queue.Dequeue();
                foreach(AutomationElement item in node.FindAll(TreeScope.Children,Condition.TrueCondition)){
                    var type=item.Current.ControlType;
                    if(type==ControlType.Document){if(Usage(item))yield return item;}
                    else if(type==ControlType.Pane && queue.Count<48)queue.Enqueue(item);
                }
            }
        }
        internal static DuetCredits Read(){
            DuetCredits result=null;
            foreach(AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children,
                Is(AutomationElement.ClassNameProperty,"Chrome_WidgetWin_1"))){
                try{
                    if(!window.Current.Name.EndsWith(" — Claude",StringComparison.Ordinal) && window.Current.Name!="Claude")continue;
                    if(!Official(window.Current.ProcessId))continue;
                    foreach(var doc in Roots(window)){
                        var dialogs=doc.FindAll(TreeScope.Descendants,Settings);
                        if(dialogs.Count!=1 || !Usage(doc))continue;
                        var sample=DuetMonitor.ReadGroup(dialogs[0]);
                        if(sample==null || !Usage(doc))continue;
                        if(result!=null)return null;
                        sample.Desktop=true;
                        result=sample;
                    }
                }catch(ElementNotAvailableException){}catch(InvalidOperationException){}
                catch(COMException){}catch(System.ComponentModel.Win32Exception){}catch(ArgumentException){}
            }
            return result;
        }
    }
}
