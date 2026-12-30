using System;

namespace UsageSessions
{
    internal static class AgSakanaPlanTests
    {
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception("Plan detection: "+label);
        }
        static string Ag(string fields,bool valid=true)
        {
            var json=("{'status':'success','num_turns':0,'command':{'name':'usage','data':{"+
                fields+",'groups':[{'name':'Gemini','buckets':[{'window':'weekly','remaining_fraction':0.5}]}]}}}").Replace('\'','"');
            if(!valid)json=json.Replace("success","error");
            string plan;
            var quotas=Antigravity.Parse(json,DateTime.UtcNow,out plan);
            Check(quotas.Count==(valid?1:0),"quota parsing independent of plan");
            return plan;
        }
        public static void Main()
        {
            Check(Ag("'current_plan':'Google AI Plus'")=="Google AI Plus","named plan");
            Check(Ag("'description':'Current plan: Google AI Pro'")=="Google AI Pro","current label");
            Check(Ag("'description':'現在のプラン：Google AI Ultra'")=="Google AI Ultra","Japanese label");
            Check(Ag("'description':'Your current plan is Google AI Pro trial.'")=="Google AI Pro Trial","trial distinct");
            Check(Ag("'description':'Upgrade to Google AI Pro'")=="","offer excluded");
            Check(Ag("'description':'Your plan includes weekly credits'")=="","no quota inference");
            Check(Ag("'plan':'Free','description':'Plan: Google AI Pro'")=="","conflicting tiers");
            Check(Ag("'plan_name':'Other','description':'Plan: Google AI Plus'")=="","unknown field");
            Check(Ag("'plan':'Google AI Ultra'",false)=="","failed status");
            const string ready="Antigravity CLI v1.0\nAntigravityMonitor\n> Test mode / commands shift+tab\n? for shortcuts";
            Check(AgInteractive.Ready(ready),"interactive prompt");
            Check(!AgInteractive.Ready(ready+"\nDo you trust this folder?") &&
                  !AgInteractive.Ready(ready.Replace("AntigravityMonitor","Other")) &&
                  !AgInteractive.Ready(ready.Replace("shift+tab","continue")),"workspace and onboarding gate");
            const string menu="> /usage\n> /usage    View model quota usage\nEnter select";
            Check(AgInteractive.Menu(menu),"selected status command");
            Check(!AgInteractive.Menu(menu.Replace("View model quota usage","Send prompt")) &&
                  !AgInteractive.Menu(menu.Replace("Enter select","Enter confirm")) &&
                  !AgInteractive.Menu(menu.Replace("> /usage\n","> /usage now\n")) &&
                  !AgInteractive.Menu(menu+"\n> /other") && !AgInteractive.Menu(menu+"\nPermission required"),
                  "no submission outside the exact native menu");
            const string popup="Quota\n│ Plan     Google AI Pro │\nWeekly 35% remaining\nEsc close";
            Check(AgInteractive.Parse(popup)=="Google AI Pro","interactive usage window");
            Check(AgInteractive.Parse(popup.Replace("Plan","Offer"))=="" &&
                  AgInteractive.Parse(popup.Replace("Esc close",""))=="" &&
                  AgInteractive.Parse(popup.Replace("35%",""))=="" &&
                  AgInteractive.Parse(popup.Replace("Google AI Pro","Unknown"))=="" &&
                  AgInteractive.Parse(popup+"\nPlan   Google AI Plus")=="" &&
                  AgInteractive.Parse(popup+"\nUpgrade to Google AI Ultra")=="","ambiguous popup rejected");
            Check(Sakana.ParsePlan(new[]{"現在のプラン","スタンダード","Standard"})=="Standard","normalized duplicate");
            Check(Sakana.ParsePlan(new[]{"Your plan","PRO"})=="Pro","English heading");
            Check(Sakana.ParsePlan(new[]{"プラン","Max"})=="Max","Japanese heading");
            Check(Sakana.ParsePlan(new[]{"Pro","Max","Plan"})=="","multiple tiers");
            Check(Sakana.ParsePlan(new[]{"Upgrade","Pro"})=="","not a plan panel");
            Check(Sakana.ParsePlan(new[]{"Plan","Upgrade to Pro","Unknown"})=="","non-exact label");
            Console.WriteLine("PASS Antigravity and Sakana plan detection");
        }
    }
}
