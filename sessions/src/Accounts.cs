using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;

namespace UsageSessions
{
    // Current observations and payment facts are separate from editable monthly budgets.
    internal static class PlanCache
    {
        static readonly object Gate=new object();
        static readonly Dictionary<string,AccountData> Values=new Dictionary<string,AccountData>();
        static DateTime next;
        static bool codexLive;
        static string claudeLink="",claudeOwner="",claudeBadge="";
        static DateTime claudeSeen;
        static AccountData Get(string provider)
        {
            AccountData x;
            if(!Values.TryGetValue(provider,out x))Values.Add(provider,x=new AccountData{Provider=provider});
            return x;
        }
        internal static void Clear(string provider){
            lock(Gate){
                Values.Remove(provider);
                if(provider=="Claude Code")claudeBadge="";
            }
        }
        // The CLI reports the Code entitlement. A linked primary account uses
        // its verified usage-page subscription even if auth status finishes later.
        internal static void BindClaude(string link,string owner){
            lock(Gate){
                if(claudeLink==link && claudeOwner==owner)return;
                claudeLink=link;claudeOwner=owner;claudeBadge="";
            }
        }
        internal static void ClaudeCli(string label,string owner){
            lock(Gate){
                if(owner!=claudeOwner)claudeBadge="";
                Values.Remove("Claude Code");
                if(label!="")Observe("Claude Code",label);
            }
        }
        internal static void ClaudePage(string link,string owner,string label,DateTime seen){
            lock(Gate){
                if(link=="" || link!=claudeLink || owner=="" || owner!=claudeOwner)return;
                claudeBadge=ClaudeGrokPlans.ClaudeTier(label);claudeSeen=seen;
            }
        }
        internal static void Observe(string provider,string plan,bool fromApi=false)
        {
            if(!Feeds.Sources.Contains(provider) || !AccountData.ValidPlan(plan))return;
            lock(Gate){var x=Get(provider);x.Plan=plan;x.PlanAt=DateTime.UtcNow;x.FromApi=fromApi;}
        }
        internal static void ObserveUsage(string provider,string currency,decimal monthToDate)
        {
            if(!Feeds.Sources.Contains(provider) || currency!="USD" || monthToDate<0 || monthToDate>9999999999m)return;
            lock(Gate){var x=Get(provider);x.Meter=monthToDate;x.MeterAt=DateTime.UtcNow;}
        }
        internal static void ReplaceKimi(string plan,decimal? usd)
        {
            lock(Gate){
                Clear("Kimi");
                if(plan!="")Observe("Kimi",plan);
                if(usd.HasValue)ObserveUsage("Kimi","USD",usd.Value);
            }
        }
        // An authenticated main account supersedes cached local logs, including
        // when the CLI reports a sign-out or omits an unrecognised plan.
        internal static void SetCodex(List<Quota> live,bool changed)
        {
            lock(Gate){
                bool active=changed || live.Count>0;
                if(!active && !codexLive)return;
                codexLive=active;
                Values.Remove("Codex");
                next=DateTime.MinValue;
                if(changed || live.Count==0)return;
                string tier=live[0].LocalPlan;
                if(!AccountData.ValidPlan(tier) || live.Any(q=>q.Provider!="Codex" || q.LocalPlan!=tier))return;
                var x=Get("Codex");x.Plan=tier;x.PlanAt=live.Min(q=>q.Utc);x.FromCli=true;
            }
        }
        internal static void RefreshCodex()
        {
            lock(Gate)if(codexLive)return;
            if(next>DateTime.UtcNow && next<DateTime.UtcNow.AddMinutes(6))return;
            next=DateTime.UtcNow.AddMinutes(5);
            DateTime stamp;string plan=CodexPlan.Recent(out stamp);
            lock(Gate){
                if(codexLive)return;
                if(!AccountData.ValidPlan(plan)){Values.Remove("Codex");return;}
                var x=Get("Codex");x.Plan=plan;x.PlanAt=stamp;
            }
        }
        internal static void Fill(AccountData to)
        {
            lock(Gate){
                var now=DateTime.UtcNow;
                if(to.Provider=="Claude Code" && claudeLink!="" && to.Month==Activity.Period(now.ToLocalTime())){
                    to.AwaitWeb=true;
                    if(claudeBadge!="" && claudeSeen<=now && claudeSeen>now.AddMinutes(-10)){
                        to.Plan=claudeBadge;to.PlanAt=claudeSeen;to.FromWeb=true;to.AwaitWeb=false;
                    }
                    return;
                }
                AccountData x;if(!Values.TryGetValue(to.Provider,out x))return;
                if(x.Plan!="" && x.PlanAt>now.AddMinutes(x.FromCli?-3:x.Provider=="Codex"?-10080:x.Provider=="Sakana"?-2:-18) &&
                    x.PlanAt<=now.AddMinutes(2) && Activity.Period(x.PlanAt.ToLocalTime())==to.Month)
                {to.Plan=x.Plan;to.PlanAt=x.PlanAt;to.FromApi=x.FromApi;to.FromCli=x.FromCli;}
                if(x.Meter!=null && x.MeterAt>now.AddMinutes(-18) && Activity.Period(x.MeterAt.ToLocalTime())==to.Month)
                {to.Meter=x.Meter;to.MeterAt=x.MeterAt;}
            }
        }
    }
    internal sealed class Receipt
    {
        internal string Provider,Currency,Plan;
        internal DateTime Day;
        internal decimal Amount;
    }
    internal sealed class ReceiptCache
    {
        internal List<Receipt> Items=new List<Receipt>();
        internal DateTime Updated;
        internal bool Failed;
        internal static ReceiptCache Load()
        {
            try{
                var bin=Sharing.ReadBytes(Path.Combine(Feeds.Root,"receipt-cache.bin"));
                if(bin.Length>32768)throw new FormatException();
                var plain=ProtectedData.Unprotect(bin,null,DataProtectionScope.CurrentUser);
                return Parse(new UTF8Encoding(false,true).GetString(plain));
            }
            catch(FileNotFoundException){return new ReceiptCache();}
            catch(DirectoryNotFoundException){return new ReceiptCache();}
            catch{return new ReceiptCache{Failed=true};}
        }
        internal static ReceiptCache Parse(string data)
        {
            var lines=data.Split('\n');
            var cache=new ReceiptCache();
            if(lines.Length>241 || !DateTime.TryParseExact(lines[0],"yyyy-MM-dd'T'HH:mm:ss.fff'Z'",Activity.Iso,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out cache.Updated) || cache.Updated>DateTime.UtcNow.AddMinutes(2))
                throw new FormatException();
            foreach(var s in lines.Skip(1)){
                var v=s.Split('|');decimal paid;DateTime date;
                if(v.Length!=5 || !DateTime.TryParseExact(v[0],"yyyy-MM-dd",Activity.Iso,DateTimeStyles.None,out date) ||
                    date>cache.Updated.Date.AddDays(1) || date<cache.Updated.Date.AddDays(-117) || !Feeds.Sources.Contains(v[1]) ||
                    (v[2]!="USD" && v[2]!="JPY") || !Regex.IsMatch(v[3],v[2]=="USD"?@"\A[0-9]{1,9}(?:\.[0-9]{1,2})?\z":@"\A[0-9]{1,9}\z") ||
                    !decimal.TryParse(v[3],NumberStyles.AllowDecimalPoint,Activity.Iso,out paid) || (v[4]!="-" && !AccountData.ValidPlan(v[4])))throw new FormatException();
                cache.Items.Add(new Receipt{Provider=v[1],Day=date,Amount=paid,Currency=v[2],Plan=v[4]=="-"?"":v[4]});
            }
            return cache;
        }
        internal string Status
        {
            get{return Failed?"領収書を読み取れません":Updated==DateTime.MinValue?"領収書は未連携":
                "Gmail  "+Updated.ToLocalTime().ToString("M/d HH:mm")+"   "+Items.Count+" 件"+(DateTime.UtcNow-Updated>TimeSpan.FromHours(48)?" ・ 更新を確認":"");}
        }
    }
    // Only canonical /usage headings can cross the named-window boundary.
    // An unqualified individual model was already part of the v1 wire format.
    internal static class ClaudeQuotaLabel
    {
        internal const string Legacy=@"(?:Opus|Fable|Sonnet|Haiku|Focus|Mythos)(?: [0-9]+(?:\.[0-9]+)?)?";
        internal const string Extended=@"(?:Fable/Mythos(?: (?:5時間|日間|月間))?|"+Legacy+@" (?:5時間|日間|月間))";
        internal static bool Extra(string name){
            return name!=null && name.Length<=48 && Regex.IsMatch(name,@"\A"+Extended+@"\z");
        }
        internal static bool Allowed(string name){
            return Extra(name) || Regex.IsMatch(name??"",@"\A"+Legacy+@"\z");
        }
    }
    internal sealed class AccountData
    {
        internal string Provider="",Month="",Plan="",PaidDay="";
        internal bool FromReceipt,FromApi,FromCli,FromWeb,AwaitWeb;
        internal DateTime PlanAt,MeterAt,Stamp;
        internal decimal? Jpy,Usd,Meter;
        internal bool Empty{get{return Plan=="" && !Jpy.HasValue && !Usd.HasValue && !Meter.HasValue;}}
        internal static bool ValidPlan(string plan)
        {
            return !String.IsNullOrEmpty(plan) && plan==plan.Trim() &&
                Regex.IsMatch(plan,@"\A[A-Za-z0-9][A-Za-z0-9 +()_./-]{0,47}\z");
        }
        internal string Origin{get{return Plan==""?"":FromReceipt?"領収書":FromWeb?"公式 Web":FromApi?"公式 API":FromCli?"公式 CLI":Provider=="Codex"?"端末記録":Provider=="Sakana"?"請求画面":"公式 CLI";}}
        internal static AccountData Local(string provider,string month,ReceiptCache cache)
        {
            var a=new AccountData{Provider=provider,Month=month,Stamp=DateTime.UtcNow};
            PlanCache.Fill(a);
            var paid=cache.Items.Where(x=>x.Provider==provider && Activity.Period(x.Day)==month).OrderByDescending(x=>x.Day).ToList();
            if(paid.Count>0){
                a.PaidDay=paid.First().Day.ToString("yyyy-MM-dd",Activity.Iso);
                if(paid.Any(p=>p.Currency=="USD"))a.Usd=paid.Where(p=>p.Currency=="USD").Sum(p=>p.Amount);
                if(paid.Any(p=>p.Currency=="JPY"))a.Jpy=paid.Where(p=>p.Currency=="JPY").Sum(p=>p.Amount);
                if(a.Plan=="" && !a.AwaitWeb && paid.Select(p=>p.Plan).Distinct().Count()==1 && paid[0].Plan!=""){
                    a.Plan=paid[0].Plan;a.FromReceipt=true;
                }
            }
            return a;
        }
        internal string Paid
        {
            get{
                string s=(Jpy.HasValue?"¥"+MonthlyRow.Number(Jpy):"")+(Jpy.HasValue && Usd.HasValue?" / ":"")+
                    (Usd.HasValue?"$"+MonthlyRow.Number(Usd):"");
                return s==""?"—":s;
            }
        }
        static string Amount(decimal? d){return d==null?"—":d.Value.ToString("0.######",Activity.Iso);}
        static decimal? Value(string s)
        {
            if(s=="—")return null;
            if(!Regex.IsMatch(s,@"\A[0-9]{1,12}(?:\.[0-9]{1,6})?\z"))throw new FormatException();
            return Decimal.Parse(s,NumberStyles.AllowDecimalPoint,Activity.Iso);
        }
        internal PromptItem Item()
        {
            string body="対象月 "+Month+"\nプラン "+(Plan==""?"—":Plan)+"\n取得元 "+(Origin==""?"—":Origin)+
                "\n領収書 JPY "+Amount(Jpy)+"\n領収書 USD "+Amount(Usd)+"\n最終支払日 "+(PaidDay==""?"—":PaidDay)+
                "\n当月の追加利用 USD "+Amount(Meter);
            return new PromptItem{Provider=Provider,Kind="account",Utc=Stamp,Text=body};
        }
        internal static AccountData Parse(PromptItem item)
        {
            if(item.Kind!="account" || !Feeds.Sources.Contains(item.Provider) || item.Text==null || item.Text.Length>320)throw new FormatException();
            var v=item.Text.Split('\n');if(v.Length!=7)throw new FormatException();
            Func<int,string,string> part=(i,prefix)=>{
                if(!v[i].StartsWith(prefix,StringComparison.Ordinal))throw new FormatException();
                return v[i].Substring(prefix.Length);
            };
            var a=new AccountData{Provider=item.Provider,Stamp=item.Utc,Month=part(0,"対象月 "),Plan=part(1,"プラン "),
                FromReceipt=part(2,"取得元 ")=="領収書",Jpy=Value(part(3,"領収書 JPY ")),Usd=Value(part(4,"領収書 USD ")),
                PaidDay=part(5,"最終支払日 "),Meter=Value(part(6,"当月の追加利用 USD "))};
            a.FromApi=a.Provider=="Sakana" && part(2,"取得元 ")=="公式 API";
            a.FromCli=a.Provider=="Codex" && part(2,"取得元 ")=="公式 CLI";
            a.FromWeb=a.Provider=="Claude Code" && part(2,"取得元 ")=="公式 Web";
            if(a.FromWeb && ClaudeGrokPlans.ClaudeTier(a.Plan)!=a.Plan)throw new FormatException();
            if(a.Plan=="—")a.Plan="";
            if(a.PaidDay=="—")a.PaidDay="";
            DateTime month,day;
            if(!DateTime.TryParseExact(a.Month,"yyyy-MM",Activity.Iso,DateTimeStyles.None,out month) || month.Year<1970 ||
                (a.Plan!="" && !ValidPlan(a.Plan)) || a.Empty || a.Item().Text!=item.Text ||
                (a.PaidDay!="")!=(a.Jpy.HasValue || a.Usd.HasValue) ||
                (a.PaidDay!="" && (!DateTime.TryParseExact(a.PaidDay,"yyyy-MM-dd",Activity.Iso,DateTimeStyles.None,out day) ||
                    Activity.Period(day)!=a.Month || day>item.Utc.Date.AddDays(1))) ||
                (a.Jpy.HasValue && decimal.Truncate(a.Jpy.Value)!=a.Jpy.Value) ||
                (a.Usd.HasValue && decimal.Round(a.Usd.Value,2)!=a.Usd.Value))throw new FormatException();
            return a;
        }
        internal static List<PromptItem> ForShare(Snapshot snap,AutoLink link)
        {
            return Select(snap,link,(link.Payments || link.Plans) && link.Providers.Any(p=>Feeds.Sources.Contains(p))
                ?ReceiptCache.Load():new ReceiptCache());
        }
        internal static List<PromptItem> Select(Snapshot snap,AutoLink link,ReceiptCache cache)
        {
            var result=new List<PromptItem>();
            string month=Activity.Period(DateTime.Now);
            var counts=link.Counts?Activity.Local(snap,forSharing:true):new List<Activity>();
            if(cache.Updated<DateTime.UtcNow.AddHours(-48))cache=new ReceiptCache();
            foreach(var p in link.Providers.Distinct().Where(s=>WorkAi.ShareSources.Contains(s))){
                bool workplace=WorkAi.Known(p);
                if(!workplace && (link.Plans || link.Payments)){
                    var x=Local(p,month,cache);
                    if(!link.Plans)x.Plan="";
                    if(!link.Payments){x.Jpy=x.Usd=x.Meter=null;x.PaidDay="";}
                    if(!x.Empty)result.Add(x.Item());
                }
                if(link.Counts)result.AddRange(counts.Where(v=>v.Month==month && v.Provider==p).Select(v=>v.Item()));
                if(link.Quotas){
                    int i=0;
                    foreach(var q in snap.Quotas.Where(x=>x.Provider==p && (!workplace || WorkMeters.Shareable(x)) &&
                        !ClaudeWeb.IsWeb(x) && !(x.Detail??"").StartsWith("Claude Desktop") && x.Fresh(DateTime.UtcNow)).Take(8)){
                        if(Double.IsInfinity(q.Remaining) || Double.IsNaN(q.Remaining) || q.Remaining<0 || q.Remaining>100)continue;
                        string label=workplace || Regex.IsMatch(q.Label??"",@"\A(?:[0-9]{1,3}(?:時間|日)|週間|月間|(?:Claude/GPT|Gemini) (?:5時間|週間))\z")?q.Label:"枠 "+(++i);
                        if(link.NamedWindows && p=="Claude Code" && (q.Detail??"").StartsWith("Claude Code /usage",StringComparison.Ordinal) &&
                           ClaudeQuotaLabel.Allowed(q.Label))label=q.Label;
                        // Keep the shared record readable even if Windows uses a non-ASCII decimal separator.
                        result.Add(new PromptItem{Provider=p,Kind="quota",Utc=q.Utc,
                            Text=label+"   残り "+q.Remaining.ToString("0.#",CultureInfo.InvariantCulture)+"%"});
                    }
                }
            }
            return result;
        }
    }
}
