using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // Counts of distinct top-level conversations by last update, not a token or message ledger.
    internal sealed class Activity
    {
        internal string Provider,Month;
        internal int Count,Days;
        // Local expense view only. The shared message below contains counts and days.
        internal int Completed;
        internal DateTime Utc;
        internal static readonly CultureInfo Iso=CultureInfo.InvariantCulture;
        internal static string Period(DateTime local){return local.ToString("yyyy-MM",Iso);}
        static string Text(string month,int count,int days)
        {
            return "対象月 "+month+"\n最終更新がこの月の会話 "+count.ToString(Iso)+" 件\n更新日数 "+days.ToString(Iso)+" 日";
        }
        internal PromptItem Item()
        {
            return new PromptItem{Provider=Provider,Kind="activity",Text=Text(Month,Count,Days),Utc=Utc};
        }
        internal static Activity Parse(PromptItem p)
        {
            if(p==null || p.Kind!="activity" || p.Text==null || p.Text.Length>96)throw new FormatException();
            var match=Regex.Match(p.Text,@"\A対象月 ([0-9]{4}-[0-9]{2})\n最終更新がこの月の会話 ([1-9][0-9]{0,6}) 件\n更新日数 ([1-9][0-9]?) 日\z");
            if(!match.Success)throw new FormatException();
            var month=DateTime.ParseExact(match.Groups[1].Value,"yyyy-MM",Iso);
            var x=new Activity{Provider=p.Provider,Utc=p.Utc,Month=match.Groups[1].Value,
                Count=int.Parse(match.Groups[2].Value,Iso),Days=int.Parse(match.Groups[3].Value,Iso)};
            if(month.Year<1970 || month>p.Utc.AddHours(14) || x.Days>x.Count || x.Days>DateTime.DaysInMonth(month.Year,month.Month))throw new FormatException();
            return x;
        }
        internal static IEnumerable<Row> Latest(Snapshot data,DateTime now)
        {
            var latest=new Dictionary<string,Row>(data.Rows.Count);
            var ceiling=now.AddMinutes(2);
            foreach(var row in data.Rows){
                if(String.IsNullOrEmpty(row.Provider) || String.IsNullOrEmpty(row.Id) ||
                   row.Utc.Kind!=DateTimeKind.Utc || row.Utc.Year<1970 || row.Utc>ceiling ||
                   data.Children.Contains(row.Key))continue;
                Row old;
                // Equal timestamps retain the first occurrence, like a stable descending sort.
                if(!latest.TryGetValue(row.Key,out old) || row.Utc>old.Utc)latest[row.Key]=row;
            }
            return latest.Values;
        }
        sealed class Bucket
        {
            internal Activity Result;
            internal readonly HashSet<int> Dates=new HashSet<int>();
        }
        internal static List<Activity> Local(Snapshot data,Func<string,string> label=null,bool forSharing=false,bool forReport=false)
        {
            var now=DateTime.UtcNow;
            var stamp=data.Loaded==DateTime.MinValue?now:data.Loaded.ToUniversalTime();
            var providers=new Dictionary<string,Dictionary<int,Bucket>>();
            var results=new List<Activity>();
            foreach(var row in Latest(data,now)){
                if(forSharing && WorkAi.Known(row.Provider) && !WorkAi.Recorded(row))continue;
                var name=forReport && !forSharing?row.WorkProvider:row.Provider;
                var provider=label==null?name:label(name);
                var local=row.Utc.ToLocalTime();
                int key=local.Year*100+local.Month;
                Dictionary<int,Bucket> months;
                if(!providers.TryGetValue(provider,out months))providers.Add(provider,months=new Dictionary<int,Bucket>());
                Bucket bucket;
                if(!months.TryGetValue(key,out bucket)){
                    var entry=new Activity{Provider=provider,Month=Period(local),Utc=stamp};
                    months.Add(key,bucket=new Bucket{Result=entry});
                    results.Add(entry);
                }
                var item=bucket.Result;
                item.Count++;
                if(bucket.Dates.Add(local.Day))item.Days++;
                if(row.State=="完了" && !(row.Detail??"").Contains("中止"))item.Completed++;
            }
            return results.OrderByDescending(x=>x.Month).ThenBy(x=>x.Provider).ToList();
        }
    }

    internal sealed class MonthlyRow
    {
        internal string Person,Provider;
        internal int Prompts,Manual,Tasks;
        internal Activity Activity;
        internal Bill Bill;
        internal AccountData Account;
        internal bool Conflict,ActivityConflict,AccountConflict;
        internal bool Mine {get{return Person==null;}}
        internal string Name {get{return Mine?"自分":Person;}}
        internal static string Number(decimal? n){return n.HasValue?n.Value.ToString("#,0.######",CultureInfo.InvariantCulture):"—";}
        internal decimal? Reported
        {
            get {
                if(Bill==null || (!Bill.Fee.HasValue && (Bill.Estimate || !Bill.Usage.HasValue)))return null;
                return (Bill.Fee??0)+(Bill.Estimate?0:(Bill.Usage??0));
            }
        }
        internal decimal? Estimate {get{return Bill!=null && Bill.Estimate?Bill.Usage:null;}}
        internal decimal? Known {get{return Reported==null && Estimate==null?(decimal?)null:(Reported??0)+(Estimate??0);}}
        internal bool Partial {get{return Bill!=null && (Bill.Fee==null || Bill.Usage==null);}}
        internal int Alert
        {
            get {
                if(Bill==null || !Bill.Budget.HasValue || !Known.HasValue)return -1;
                if(Known>Bill.Budget)return 3;
                if(Known==Bill.Budget)return 2;
                return Known>=Bill.Budget*0.8m?1:0;
            }
        }
        internal string BudgetText
        {
            get {
                if(Alert<0)return "—";
                var left=Bill.Budget.Value-Known.Value;
                var value=Alert==3?"超過 "+Number(-left):Alert==2?"上限到達":(Alert==1?"注意 ":"")+"残 "+Number(left);
                return value+(Partial || Estimate.HasValue?" ※":"");
            }
        }
        internal static List<MonthlyRow> Build(string month,List<Activity> local,List<Bill> bills,
            IEnumerable<KeyValuePair<string,PromptItem>> peers)
        {
            // A null identity is reserved for this computer. A peer named 自分 is still a peer.
            var rows=new Dictionary<Tuple<string,string>,MonthlyRow>();
            Func<string,string,MonthlyRow> find=(name,provider)=>{
                var key=Tuple.Create(name,provider);
                MonthlyRow x;
                if(!rows.TryGetValue(key,out x))rows.Add(key,x=new MonthlyRow{Person=name,Provider=provider});
                return x;
            };
            foreach(var a in local.Where(x=>x.Month==month))find(null,a.Provider).Activity=a;
            foreach(var b in bills.Where(x=>x.Month==month))find(null,b.Provider).Bill=b;
            var seen=new HashSet<Tuple<string,string,string,DateTime,string>>();
            foreach(var pair in peers.Where(p=>!String.IsNullOrWhiteSpace(p.Key)).OrderByDescending(p=>p.Value.Utc))
            {
                var p=pair.Value;
                if(!seen.Add(Tuple.Create(pair.Key,p.Provider,p.Kind,p.Utc,p.Text)))continue;
                if(p.Kind=="account")
                {
                    var a=AccountData.Parse(p);
                    if(a.Month!=month)continue;
                    var x=find(pair.Key,p.Provider);
                    if(x.Account==null && !x.AccountConflict)x.Account=a;
                    else if(x.Account!=null && x.Account.Stamp==a.Stamp){x.AccountConflict=true;x.Account=null;}
                }
                else if(p.Kind=="activity")
                {
                    var a=UsageSessions.Activity.Parse(p);
                    if(a.Month!=month)continue;
                    var x=find(pair.Key,p.Provider);
                    if(x.Activity==null && !x.ActivityConflict)x.Activity=a;
                    else if(x.Activity!=null && x.Activity.Utc==a.Utc){x.ActivityConflict=true;x.Activity=null;}
                }
                else if(p.Kind=="billing")
                {
                    var b=UsageSessions.Bill.Parse(p);
                    if(b.Month!=month)continue;
                    var x=find(pair.Key,p.Provider);
                    if(x.Bill==null && !x.Conflict)x.Bill=b;
                    else if(x.Bill!=null && x.Bill.Utc==b.Utc){x.Conflict=true;x.Bill=null;}
                }
                else if(UsageSessions.Activity.Period(p.Utc.ToLocalTime())==month)
                {
                    var x=find(pair.Key,p.Provider);
                    if(p.Kind=="prompt")x.Prompts++;
                    if(p.Kind=="manual")x.Manual++;
                    if(p.Kind=="task")x.Tasks++;
                }
            }
            return rows.Values.OrderBy(x=>x.Mine?0:1).ThenBy(x=>x.Person).ThenBy(x=>x.Provider).ToList();
        }
    }
}
