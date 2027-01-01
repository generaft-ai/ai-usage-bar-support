using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace UsageSessions
{
    internal static class AccountTests
    {
        static int n;
        static void Check(bool ok){n++;if(!ok)throw new Exception("Account check "+n);}
        static void Reject(Action fn){bool bad=false;try{fn();}catch(FormatException){bad=true;}catch(IOException){bad=true;}Check(bad);}
        static void Main()
        {
            DateTime now=DateTime.UtcNow;
            string month=Activity.Period(DateTime.Now);
            Func<AccountData> claude=()=>AccountData.Local("Claude Code",month,new ReceiptCache());
            PlanCache.ClaudeCli("Max","first");
            Check(claude().Plan=="Max" && claude().Origin=="公式 CLI");
            PlanCache.BindClaude("main","first");
            Check(claude().Plan=="" && claude().AwaitWeb);
            PlanCache.ClaudePage("other","first","Ultra",now);
            PlanCache.ClaudePage("main","second","Ultra",now);
            Check(claude().Plan=="");
            PlanCache.ClaudePage("main","first","Ultra",now);
            PlanCache.ClaudeCli("Max","first");
            Check(claude().Plan=="Ultra" && claude().Origin=="公式 Web" && !claude().AwaitWeb);
            var planOnly=new AutoLink{Providers=new[]{"Claude Code"},Plans=true};
            var shared=AccountData.Select(new Snapshot(),planOnly,new ReceiptCache()).Single();
            Check(AccountData.Parse(shared).FromWeb && !shared.Text.Contains("first") && Sharing.Check(shared)=="");
            planOnly.Plans=false;planOnly.Payments=true;
            Check(!AccountData.Select(new Snapshot(),planOnly,new ReceiptCache()).Any());
            PlanCache.ClaudePage("main","first","Ultra",now.AddMinutes(-11));
            Check(claude().Plan=="" && claude().AwaitWeb);
            PlanCache.ClaudePage("main","first","Pro",now);
            Check(claude().Plan=="Pro");
            PlanCache.ClaudeCli("Free","second");
            Check(claude().Plan=="");
            PlanCache.BindClaude("","");
            Check(claude().Plan=="Free");
            PlanCache.Clear("Claude Code");
            PlanCache.Observe("Sakana","Max",true);
            var api=AccountData.Local("Sakana",month,new ReceiptCache());
            Check(api.Plan=="Max" && api.Origin=="公式 API" && AccountData.Parse(api.Item()).FromApi);
            PlanCache.Clear("Sakana");
            PlanCache.Observe("Codex","Free");
            var limits=new List<Quota>{new Quota{Provider="Codex",Utc=now,LocalPlan=CodexPlan.Label("promax")}};
            PlanCache.SetCodex(limits,false);
            var current=AccountData.Local("Codex",month,new ReceiptCache());
            Check(current.Plan=="ChatGPT Pro 500" && current.Origin=="公式 CLI" && AccountData.Parse(current.Item()).FromCli);
            Check(AccountData.Parse(current.Item()).Plan==current.Plan && UsageLine.SafePlans(current.Plan)==current.Plan);
            Check(UsageLine.SafePlans("Pro Max")=="Pro Max" && TeamGrid.PlanBreak(current.Plan)==7);
            PlanCache.SetCodex(limits,true);
            Check(AccountData.Local("Codex",month,new ReceiptCache()).Plan=="");
            PlanCache.SetCodex(new List<Quota>(),false);
            PlanCache.ReplaceKimi("Ultra",null);
            Check(AccountData.Local("Kimi",month,new ReceiptCache()).Plan=="Ultra");
            PlanCache.ReplaceKimi("",null);
            Check(AccountData.Local("Kimi",month,new ReceiptCache()).Plan=="");
            string day=DateTime.Now.ToString("yyyy-MM-dd",Activity.Iso);
            string raw=now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",Activity.Iso)+"\n"+day+"|Kimi|USD|20.55|Membership Plan\n"+
                day+"|Kimi|USD|1.45|Membership Plan\n"+day+"|Kimi|JPY|320|Membership Plan";
            var cache=ReceiptCache.Parse(raw);
            Check(cache.Items.Count==3);
            foreach(string s in new[]{"USD|-1","EUR|1","JPY|1.23","USD|NaN","USD|1,000","USD|100000000000.44","USD|5.009"})
                Reject(()=>ReceiptCache.Parse(raw.Replace("USD|20.55",s)));
            Reject(()=>ReceiptCache.Parse(raw.Replace("Kimi","Other")));
            Reject(()=>ReceiptCache.Parse(raw.Replace("Membership Plan","test@example.org")));
            var a=AccountData.Local("Kimi",month,cache);
            Check(a.Usd==22 && a.Jpy==320 && a.Plan=="Membership Plan" && a.FromReceipt);
            var data=new Snapshot{Loaded=DateTime.Now};
            data.Rows.Add(new Row{Id="hidden-id",Provider="Kimi",Title="private title",Utc=now});
            data.Quotas.Add(new Quota{Provider="Kimi",Label="internal data",Detail="private info",Remaining=42,Utc=now});
            data.Quotas.Add(new Quota{Provider="Grok",Label="other",Detail="other data",Remaining=15,Utc=now});
            data.Quotas.Add(new Quota{Provider="Muse",Label="週間枠",Detail="Muse",Remaining=65,Utc=now});
            Check(!AccountData.Select(data,new AutoLink{Providers=new[]{"Muse"},Quotas=true},cache).Any());
            var link=new AutoLink{Providers=new[]{"Kimi"},Plans=true};
            var plan=AccountData.Select(data,link,cache).Single();
            Check(plan.Text.Contains("Membership Plan") && !plan.Text.Contains("320") && AccountData.Parse(plan).PaidDay=="");
            link.Plans=false;link.Payments=true;
            var money=AccountData.Select(data,link,cache).Single();
            Check(!money.Text.Contains("Membership") && AccountData.Parse(money).Usd==22 && money.Text.Contains("320"));
            Check(Sharing.Check(money)=="" && PromptCenter.TargetMonth(money)==month);
            link.Payments=false;Check(AccountData.Select(data,link,cache).Count==0);
            link.Plans=link.Payments=link.Counts=link.Quotas=true;
            PlanCache.Observe("Kimi","Standard");
            PlanCache.ObserveUsage("Kimi","USD",1.75m);
            PlanCache.ObserveUsage("Kimi","CNY",20);
            var all=AccountData.Select(data,link,cache);
            Check(all.Count==3 && all.All(x=>x.Provider=="Kimi" && !x.Text.Contains("private") && !x.Text.Contains("internal") && x.Session==""));
            var active=AccountData.Parse(all.Single(x=>x.Kind=="account"));
            Check(active.Meter==1.75m && active.Plan=="Standard" && !active.FromReceipt && active.Usd==22);
            PlanCache.Clear("Kimi");
            cache.Updated=now.AddDays(-3);
            Check(!AccountData.Select(data,link,cache).Any(x=>x.Kind=="account"));
            foreach(string bad in new[]{money.Text+"\nExtra",money.Text.Replace("320","-1"),money.Text.Replace("320","1.23"),money.Text.Replace(month,"0000-00")})
                Check(Sharing.Check(new PromptItem{Provider="Kimi",Kind="account",Text=bad,Utc=now})!="");
            var rows=MonthlyRow.Build(month,new List<Activity>(),new List<Bill>(),all.Select(x=>new KeyValuePair<string,PromptItem>("A",x)));
            Check(rows.Count==1 && rows.Single().Account.Usd==22 && !rows.Single().Known.HasValue);
            string folder=Path.Combine(Path.GetTempPath(),"AB-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            var code=Guid.NewGuid().ToString("N");var id=Guid.NewGuid().ToString("N");
            var file=Path.Combine(folder,"usage-"+id+Sharing.Extension);
            var peer=new Peer{Folder=folder,Enabled=true,Name="A",Invite=code};
            int errors;
            try{
                Sharing.Publish(folder,id,code,all,true);
                Check(Sharing.ReadPeer(peer,out errors).Count==3 && errors==0);
                Check(Sharing.InviteOf(file)==code);
                Reject(()=>Sharing.Publish(folder,id,code,all,true));
                Reject(()=>Sharing.Publish(folder,id,Guid.NewGuid().ToString("N"),all,false));
                Reject(()=>Sharing.Publish(folder,id,code,new List<PromptItem>{new PromptItem{Provider="Kimi",Text="hidden",Utc=now}},false));
                Check(!File.ReadAllText(file).Contains("hidden"));
                Sharing.Publish(folder,id,code,new List<PromptItem>{money},false);
                Check(Sharing.ReadPeer(peer,out errors).Count==1 && errors==0);
                var text=File.ReadAllText(file);
                var t=text.IndexOf("\"synced\":\"")+10;
                File.WriteAllText(file,text.Substring(0,t)+now.AddDays(-2).ToString("o")+text.Substring(t+28));
                Check(Sharing.ReadPeer(peer,out errors).Count==0 && errors==0);
                Sharing.Publish(folder,id,code,new List<PromptItem>(),false);
                Check(Sharing.ReadPeer(peer,out errors).Count==0 && errors==0 && !File.ReadAllText(file).Contains("320"));
            }finally{if(File.Exists(file))File.Delete(file);Directory.Delete(folder);}
            Console.WriteLine("Accounts and consented live sharing: "+n+" checks passed.");
        }
    }
}
