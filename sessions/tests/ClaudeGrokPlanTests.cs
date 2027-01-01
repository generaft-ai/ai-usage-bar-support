using System;

namespace UsageSessions
{
    internal static class ClaudeGrokPlanTests
    {
        static void Check(bool ok,string label)
        {
            if (!ok) throw new Exception("Plan detection: "+label);
        }
        public static void Main()
        {
            const string json="{\"loggedIn\":true,\"authMethod\":\"claude.ai\",\"subscriptionType\":\"max\",\"other\":\"ignored\"}";
            Check(ClaudeGrokPlans.Claude(json)=="Max","signed-in subscription");
            Check(ClaudeGrokPlans.Badge("\"Ultra\"")=="Ultra" && ClaudeGrokPlans.Badge("\"Max\"")=="Max","usage heading badge");
            foreach(var v in new[]{null,"","null","Ultra","\"Upgrade to Ultra\"","\"Max Ultra\"","{\"plan\":\"Ultra\"}","\"Free \":1"})
                Check(ClaudeGrokPlans.Badge(v)=="","reject unrelated text");
            Check(ClaudeGrokPlans.Claude(json.Replace("true","false"))=="","signed out");
            Check(ClaudeGrokPlans.SignedOut("{\"loggedIn\":false,\"authMethod\":\"none\"}"),"exit 1 signed out");
            Check(!ClaudeGrokPlans.SignedOut(json) && !ClaudeGrokPlans.SignedOut("{\"loggedIn\":\"false\"}") &&
                !ClaudeGrokPlans.SignedOut("{") && !ClaudeGrokPlans.SignedOut("{}"),"auth failure is not sign-out");
            Check(ClaudeGrokPlans.Claude(json.Replace("claude.ai","api_key"))=="","API account");
            Check(ClaudeGrokPlans.Claude(json.Replace("max","other"))=="","unrecognized plan");
            Check(ClaudeGrokPlans.Claude(json.Replace("max","max 20x"))=="","do not infer a multiplier");
            Check(ClaudeGrokPlans.Claude(json.Substring(0,json.Length-1))=="","partial response");
            Check(ClaudeGrokPlans.Claude(json+new string(' ',32768))=="","bounded status");
            string bar=new string('█',18)+new string('░',12)+"  60%";
            string panel="Usage limit\n│ Weekly limit (SuperGrok Plus)   │\n│ "+bar+" │\n";
            Check(ClaudeGrokPlans.Grok(panel)=="SuperGrok Plus","labeled weekly limit");
            Check(ClaudeGrokPlans.Grok(panel.Replace("SuperGrok Plus","Pro+"))=="Pro+","legacy allowance");
            Check(ClaudeGrokPlans.Grok(panel.Replace("Weekly limit","Account"))=="","unrelated label");
            Check(ClaudeGrokPlans.Grok(panel.Replace("Usage limit","Session"))=="","no usage screen");
            Check(ClaudeGrokPlans.Grok(panel.Replace("60%","104%"))=="","invalid bar");
            Check(ClaudeGrokPlans.Grok(panel.Replace("SuperGrok Plus","CUSTOM ACCOUNT NAME"))=="","untrusted label");
            Check(ClaudeGrokPlans.Grok(panel+"Daily limit (Ultra)\n"+bar)=="","conflicting labels");
            Check(ClaudeGrokPlans.Grok(panel+"Usage limits are managed by your team")=="","team denial");
            Check(ClaudeGrokPlans.Grok("Usage limit\nUsage: $50 / $60 per month")=="","not a bill");
            Console.WriteLine("Claude and Grok plan fixtures passed");
        }
    }
}
