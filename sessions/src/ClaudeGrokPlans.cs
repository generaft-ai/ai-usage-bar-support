using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // The CLI may report an entitlement associated with another subscription.
    // No price, multiplier, invoice amount or API fee is inferred from these names.
    internal static class ClaudeGrokPlans
    {
        static readonly string[] ClaudeLabels={"Free","Pro","Max","Ultra","Team","Enterprise"};
        // Only the subscription badge next to the usage heading. Do not search
        // upgrade buttons, the sidebar, user content or the credit amounts.
        internal const string UsageBadge=@"(()=>{
  'use strict';
  try {
    if (window.top!==window || !['https://claude.ai/settings/usage','https://claude.ai/settings/usage?',
      'https://claude.ai/settings/usage/','https://claude.ai/new#settings/usage'].includes(location.href) ||
      document.querySelector('input[type=password],form[action*=login i],[data-testid=login-form]')) return null;
    const visible=e=>e && !e.closest('nav,aside,form,button,a,[hidden],[inert],[aria-hidden=true],[aria-busy=true],[contenteditable=true]') &&
      e.getClientRects().length && (!e.checkVisibility || e.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}));
    const text=e=>(e.innerText||'').trim().replace(/\s+/g,' ');
    const titles=[...document.querySelectorAll('h1,h2,h3,[role=heading]')].filter(e=>visible(e) &&
      /^(?:ご利用状況|利用状況|使用状況|Usage|Plan usage|Your usage|Usage limits)$/i.test(text(e)));
    if (titles.length!==1) return null;
    const h=titles[0], box=h.parentElement, tag=h.nextElementSibling;
    if (!visible(box) || !visible(tag) || !tag.matches('span,div,strong') || box.children.length!==2 ||
        box.firstElementChild!==h || box.querySelector('button,a,input,select,textarea,[role=button],[contenteditable=true]') ||
        [...box.childNodes].some(n=>n.nodeType===3 && n.nodeValue.trim())) return null;
    const value=text(tag);
    return /^(?:Free|Pro|Max|Ultra|Team|Enterprise)$/i.test(value)?value:null;
  } catch (_) { return null; }
})()";
        internal static string Badge(string json)
        {
            if(String.IsNullOrEmpty(json) || json.Length>16 || json.Length<3 ||
                json[0]!='"' || json[json.Length-1]!='"')return "";
            return ClaudeTier(json.Substring(1,json.Length-2));
        }
        internal static string ClaudeTier(string name){return Known(ClaudeLabels,name);}
        static readonly string[] GrokLabels={
            "Free","Plus","Premium","Super","Ultra","Pro","Pro+","Teams","Enterprise",
            "SuperGrok","SuperGrok Plus","SuperGrok Heavy","SuperGrok Lite","X Premium+",
            "Grok Business","Grok Enterprise","Grok Build Pro","Grok Build Pro+","Grok Build Ultra",
            "Grok Build Teams","Grok Build Enterprise"
        };
        const int MaxChars=32768;
        static string Known(string[] labels,string candidate)
        {
            return labels.FirstOrDefault(x=>string.Equals(x,candidate,StringComparison.OrdinalIgnoreCase))??"";
        }
        internal static string Claude(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length>MaxChars) return "";
            try
            {
                var d=new JavaScriptSerializer {MaxJsonLength=MaxChars,RecursionLimit=8}.DeserializeObject(json) as Map;
                object loggedIn,method,subscription;
                if (d==null || !d.TryGetValue("loggedIn",out loggedIn) || !Object.Equals(loggedIn,true) ||
                    !d.TryGetValue("authMethod",out method) || (method as string)!="claude.ai" ||
                    !d.TryGetValue("subscriptionType",out subscription)) return "";
                return Known(ClaudeLabels,subscription as string);
            }
            catch (Exception) { return ""; }
        }
        internal static string Grok(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length>MaxChars ||
                !text.Contains("Usage limit") || text.Contains("Couldn't load usage") ||
                text.Contains("Failed to load usage") || text.Contains("Usage limits are managed by your team")) return "";
            var lines=text.Replace('\u00a0',' ').Split('\n').Select(l=>l.Trim(' ','\t','\r','│','┃','|','║'))
                .Where(l=>l.Length!=0).ToArray();
            string result="";
            for (int i=0;i+1<lines.Length;i++)
            {
                var m=Regex.Match(lines[i],@"^(?:Weekly limit|Monthly limit|Daily limit|Usage) \(([^()\r\n]{1,60})\)$");
                if (!m.Success || !Regex.IsMatch(lines[i+1],@"^[\u2580-\u259F]{20,40}\s+(?:100(?:\.0+)?|[0-9]{1,2}(?:\.\d+)?)%$"))
                    continue;
                string label=Known(GrokLabels,m.Groups[1].Value);
                if (label=="" || (result!="" && result!=label)) return "";
                result=label;
            }
            return result;
        }

        // Stdout from auth status may include personal fields. Keep it only in memory for
        // this invocation and return a closed-list label. Do not copy diagnostics to logs.
        static string Drain(StreamReader reader,bool capture)
        {
            var text=new StringBuilder();
            char[] chunk=new char[2048];
            int count;
            while ((count=reader.Read(chunk,0,chunk.Length))>0)
            {
                if (text.Length+count>MaxChars) capture=false;
                if (capture) text.Append(chunk,0,count);
            }
            return capture?text.ToString():"";
        }
        internal static bool SignedOut(string json)
        {
            if(String.IsNullOrWhiteSpace(json) || json.Length>MaxChars) return false;
            try
            {
                var d=new JavaScriptSerializer {MaxJsonLength=MaxChars,RecursionLimit=8}.DeserializeObject(json) as Map;
                object loggedIn;
                return d!=null && d.TryGetValue("loggedIn",out loggedIn) && Object.Equals(loggedIn,false);
            }
            catch(Exception){return false;}
        }
        // Claude auth status --json exits with status 1 on sign-out. Only an explicit
        // negative Boolean is evidence of that state. Timeouts/other failures still
        // permit checking the private terminal for a matching built-in /usage menu.
        internal static bool ObserveClaude(string exe,string folder)
        {
            try
            {
                using (var proc=new Process())
                {
                    proc.StartInfo=new ProcessStartInfo(exe,Allowance.ClaudeArgs+" auth status --json") {
                        UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,RedirectStandardInput=true,
                        RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
                    };
                    if (!proc.Start()) return false;
                    proc.StandardInput.Close();
                    var output=Task.Run(()=>Drain(proc.StandardOutput,true));
                    var discard=Task.Run(()=>Drain(proc.StandardError,false));
                    if (!proc.WaitForExit(8000))
                    {
                        try { proc.Kill(); } catch (Exception) { }
                        return false;
                    }
                    if (!Task.WaitAll(new Task[]{output,discard},1000)) return false;
                    if (SignedOut(output.Result))
                    {
                        PlanCache.Clear("Claude Code");
                        return true;
                    }
                    if (proc.ExitCode!=0) return false;
                    string label=Claude(output.Result);
                    string owner;
                    bool identified=ClaudeProfile.Status(output.Result,Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude"),true,out owner);
                    PlanCache.ClaudeCli(label,identified?DuetStore.Hash(owner):"");
                }
            }
            catch (Exception) { } // An optional plan observation must never block the quota reader.
            return false;
        }
        internal static void ObserveGrok(string screen)
        {
            try
            {
                string label=Grok(screen);
                if (label!="") PlanCache.Observe("Grok",label);
            }
            catch (Exception) { }
        }
    }
}
