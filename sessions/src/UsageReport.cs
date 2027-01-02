using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    internal sealed class UsageSlice
    {
        internal string Name;
        internal long Count;
        internal int People,Days;
    }
    internal sealed class UsageMonth
    {
        internal DateTime Month;
        internal long Count;
        internal int People,Shared;
        internal readonly List<UsageSlice> Slices=new List<UsageSlice>();
        internal int Tools {get{return Slices.Count;}}
    }
    internal sealed class UsageLine
    {
        internal string Name,Plans="";
        internal bool Shared;
        internal long? Count;
        internal decimal? Jpy,Usd,Meter;
        internal string Paid {get{return new AccountData{Jpy=Jpy,Usd=Usd}.Paid;}}

        // AccountData.ValidPlan checks syntax on the wire. For export, allow only
        // labels used by the collectors and receipt-sync, never free-form text.
        static readonly HashSet<string> Labels=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
            "Free","Go","Plus","Pro","Pro Lite","Pro Max","ChatGPT Pro 500","Team","Business","Business Premium","Enterprise","Edu","Edu Plus","Edu Pro",
            "self_serve_business_prolite","self_serve_business_usage_based","enterprise_cbp_automation",
            "enterprise_cbp_usage_based","ent26","hc_consumption","law","finserv","sci","sci_plus",
            "Max","Ultra","Premium","Super","Pro+","Teams","SuperGrok","SuperGrok Plus","SuperGrok Heavy",
            "SuperGrok Lite","X Premium+","Grok Business","Grok Enterprise","Grok Build Pro","Grok Build Pro+",
            "Grok Build Ultra","Grok Build Teams","Grok Build Enterprise","Andante","Moderato","Allegretto",
            "Allegro","Vivace","Presto","Adagio","Membership Plan","Standard","Google AI Free","Google AI Plus",
            "Google AI Pro","Google AI Pro Trial","Google AI Ultra","Gemini Team"
        };
        internal static bool KnownPlan(string plan){return Labels.Contains(plan);}
        internal static string SafePlans(string plans)
        {
            return String.Join(" / ",(plans??"").Split(new[]{" / "},StringSplitOptions.RemoveEmptyEntries)
                .Where(KnownPlan).Distinct(StringComparer.OrdinalIgnoreCase));
        }
    }
    // The export model never retains member identifiers, user-defined labels or raw records.
    internal sealed class UsageReport
    {
        internal bool Sample,Team,Partial,InProgress;
        internal DateTime Month,AsOf;
        internal readonly List<UsageMonth> Trend=new List<UsageMonth>();
        internal readonly List<UsageLine> Lines=new List<UsageLine>();
        internal bool HasShared {get{return Lines.Any(x=>x.Shared);}}
        // Keep only the scope of a contribution, never a peer name or its text.
        // A changed amount/count does not authorize an out-of-cycle refresh.
        HashSet<string> sharedScope;
        internal static HashSet<string> Scope(IEnumerable<KeyValuePair<string,PromptItem>> peers,DateTime month)
        {
            var keys=new HashSet<string>();
            string first=Activity.Period(month.AddMonths(-5)),last=Activity.Period(month);
            using(var hash=System.Security.Cryptography.SHA256.Create())
            foreach(var pair in peers){
                var item=pair.Value;
                if(item==null || (item.Kind!="activity" && item.Kind!="account") ||
                   (item.Kind=="account" && !String.IsNullOrEmpty(item.Session)) || Sharing.Check(item)!="")continue;
                string period=PromptCenter.TargetMonth(item);
                if(String.CompareOrdinal(period,first)<0 || String.CompareOrdinal(period,last)>0)continue;
                string fields="";
                if(item.Kind=="account"){
                    if(period!=last)continue;
                    var a=AccountData.Parse(item);
                    fields=(a.Plan!=""?"P":"")+(a.Jpy.HasValue?"J":"")+(a.Usd.HasValue?"U":"")+(a.Meter.HasValue?"M":"");
                }
                string key=String.Join("\0",pair.Key,item.Kind,item.Provider,period,fields,item.SharedUtc==DateTime.MinValue?"single":"live");
                keys.Add(Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(key))));
            }
            return keys;
        }
        internal bool StillShared()
        {
            if(sharedScope==null || sharedScope.Count==0)return true;
            bool problems;
            var peers=PromptCenter.ReportRows(out problems,summaryOnly:true);
            return sharedScope.IsSubsetOf(Scope(peers,Month));
        }
        internal UsageMonth Current {get{return Trend.Last();}}
        internal List<UsageSlice> Providers {get{return Current.Slices;}}
        internal bool SakanaUnknown;
        internal int SakanaApiCount,SakanaChecks,SakanaExternalCount,SakanaHermes,SakanaOpenCode;
        internal string SakanaNote {get{
            var note=SakanaApiCount==0?"":"Sakana 01 の API 会話 "+SakanaApiCount.ToString(Activity.Iso)+" 件（アプリ内 "+
                (SakanaApiCount-SakanaExternalCount).ToString(Activity.Iso)+" 件、外部連携 "+SakanaExternalCount.ToString(Activity.Iso)+" 件"+
                (SakanaChecks>0?"、うち動作確認 "+SakanaChecks.ToString(Activity.Iso)+" 件":"")+"）。";
            if(SakanaHermes+SakanaOpenCode>0)note+=" 別集計（アカウント未確認） Hermes "+SakanaHermes.ToString(Activity.Iso)+
                " 件、OpenCode "+SakanaOpenCode.ToString(Activity.Iso)+" 件。";
            return note;
        }}
        internal void DescribeApps(IEnumerable<Row> entries)
        {
            var month=entries.Where(x=>x.Utc.Kind==DateTimeKind.Utc && x.Utc<=AsOf.ToUniversalTime().AddMinutes(2)
                && Activity.Period(x.Utc.ToLocalTime())==Activity.Period(Month)).Select(x=>x.Id).Distinct().ToList();
            SakanaHermes=month.Count(x=>x.StartsWith(SakanaExternal.HermesPrefix,StringComparison.Ordinal));
            SakanaOpenCode=month.Count(x=>x.StartsWith(SakanaExternal.OpenCodePrefix,StringComparison.Ordinal));
        }
        internal void DescribeApi(IEnumerable<Row> entries)
        {
            var rows=entries.Where(x=>x.Utc.Kind==DateTimeKind.Utc && x.Utc<=AsOf.ToUniversalTime().AddMinutes(2)
                && Activity.Period(x.Utc.ToLocalTime())==Activity.Period(Month)).ToList();
            SakanaApiCount=rows.Count;
            SakanaExternalCount=rows.Count(x=>x.Id.StartsWith(SakanaApiLog.External,StringComparison.Ordinal)
                || x.Id.StartsWith(SakanaApiLog.ExternalCheck,StringComparison.Ordinal));
            SakanaChecks=rows.Count(x=>x.Id.StartsWith(SakanaApiLog.Check,StringComparison.Ordinal));
        }
        internal const string MissingSakana="Sakana は残量連携のみでは会話数を確認できません。";
        internal void DescribeLocalSources(bool linked)
        {
            SakanaUnknown=linked && !Sample && !Lines.Any(x=>!x.Shared && x.Name=="Sakana" && x.Count.HasValue);
        }
        internal static string Category(string name){return (Feeds.QuotaSources.Contains(name) || WorkAi.Known(name))?name:"その他";}

        // These are report-only observations. Never add them to live tasks,
        // prompt exports, sharing, or the receipt and billing inputs.
        internal static Snapshot WithLocalHistory(Snapshot data,IEnumerable<Row> extra)
        {
            var view=new Snapshot{Rows=new List<Row>(data.Rows),Children=data.Children,
                Loaded=data.Loaded,Errors=data.Errors};
            var ids=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var row in data.Rows)
                if(row.Provider=="Sakana" && !String.IsNullOrEmpty(row.Id))ids[row.Id]=row.Id;
            foreach(var row in extra){
                if(row==null || String.IsNullOrEmpty(row.Id) || (row.Provider!="Muse" && row.Provider!="Sakana"))continue;
                // Preserve the existing key for case variants on Windows. Activity.Latest
                // resolves overlaps by timestamp before assigning the month.
                string id;
                if(row.Provider=="Sakana"){
                    if(!ids.TryGetValue(row.Id,out id))ids[row.Id]=id=row.Id;
                }else id=row.Id;
                view.Rows.Add(new Row{Provider=row.Provider,Id=id,Utc=row.Utc});
            }
            return view;
        }
        internal static UsageReport Load(Snapshot data,DateTime selected,bool team)
        {
            bool problem=false;
            var peers=team?PromptCenter.ReportRows(out problem,summaryOnly:true):null;
            var cache=ReceiptCache.Load();
            var period=Activity.Period(selected);
            var accounts=Feeds.Sources.Select(p=>AccountData.Local(p,period,cache)).Where(a=>!a.Empty);
            var extra=new List<Row>();
            int failures=0;
            // An isolated profile must not import the Windows user's conversations.
            if(Feeds.Root==Feeds.UserRoot)foreach(var scan in new Func<List<Row>>[]{MuseActivity.Scan,SakanaActivity.Scan}){
                try{extra.AddRange(scan());}catch(Exception){failures++;}
            }
            var direct=new List<Row>();
            var apps=new List<Row>();
            if(Feeds.Root==Feeds.UserRoot){
                try{direct=SakanaApiLog.Scan();}catch(Exception){failures++;}
                try{apps=SakanaExternal.Scan();}catch(Exception){failures++;}
            }
            var view=WithLocalHistory(data,extra.Concat(direct).Concat(apps));
            view.Errors+=failures;
            var report=Build(view,selected,team,peers,problem,accounts);
            if(team && !UsageSchedule.Continuous)report.sharedScope=Scope(peers,report.Month);
            report.DescribeLocalSources(SakanaLink.Registered);
            report.DescribeApi(direct);
            report.DescribeApps(apps);
            if(cache.Failed || (report.InProgress && cache.Updated!=DateTime.MinValue &&
                cache.Updated<DateTime.UtcNow.AddHours(-48)))report.Partial=true;
            return report;
        }
        internal static UsageReport Build(Snapshot data,DateTime selected,bool team,
            IEnumerable<KeyValuePair<string,PromptItem>> peers,bool problems,IEnumerable<AccountData> accounts=null)
        {
            var month=new DateTime(selected.Year,selected.Month,1);
            var now=DateTime.Now;
            var report=new UsageReport{Month=month,AsOf=now,Team=team,
                Partial=data.Errors>0 || (team && problems),
                InProgress=month==new DateTime(now.Year,now.Month,1)};
            var counts=new List<KeyValuePair<string,PromptItem>>();
            var sharedAccounts=new List<KeyValuePair<string,PromptItem>>();
            if(team && peers!=null)foreach(var pair in peers)
            {
                if(pair.Value==null || (pair.Value.Kind!="activity" && pair.Value.Kind!="account"))continue;
                if(pair.Value.Kind=="account" && !String.IsNullOrEmpty(pair.Value.Session))continue;
                if(String.IsNullOrWhiteSpace(pair.Key) || Sharing.Check(pair.Value)!=""){report.Partial=true;continue;}
                if(pair.Value.Kind=="activity")counts.Add(pair);
                else sharedAccounts.Add(pair);
            }
            // Merge custom providers only after deduplication so the day count is a union.
            var local=Activity.Local(data,Category,forReport:true);
            var until=now.ToUniversalTime().AddMinutes(2);
            if(data.Rows.Any(r=>String.IsNullOrEmpty(r.Id) || String.IsNullOrEmpty(r.Provider) ||
                r.Utc.Kind!=DateTimeKind.Utc || r.Utc.Year<1970 || r.Utc>until))report.Partial=true;
            for(int i=-5;i<=0;i++)
            {
                var m=new UsageMonth{Month=month.AddMonths(i)};
                var period=Activity.Period(m.Month);
                var rows=MonthlyRow.Build(period,local,new List<Bill>(),i==0?counts.Concat(sharedAccounts):counts);
                if(i==0)report.Details(rows,accounts,period);
                if(rows.Any(x=>x.ActivityConflict))report.Partial=true;
                var included=rows.Where(x=>x.Activity!=null).ToList();
                m.People=included.Select(x=>x.Person).Distinct().Count();
                m.Shared=included.Where(x=>!x.Mine).Select(x=>x.Person).Distinct().Count();
                m.Slices.AddRange(included.GroupBy(x=>Category(x.Provider)).Select(g=>new UsageSlice{
                    Name=g.Key,Count=g.Sum(x=>(long)x.Activity.Count),
                    People=g.Select(x=>x.Person).Distinct().Count(),Days=team?-1:g.Single().Activity.Days
                }).OrderByDescending(x=>x.Count).ThenBy(x=>x.Name,StringComparer.Ordinal));
                m.Count=m.Slices.Sum(x=>x.Count);
                report.Trend.Add(m);
            }
            return report;
        }
        static decimal? SumKnown(IEnumerable<decimal?> values)
        {
            var known=values.Where(x=>x.HasValue).ToList();
            return known.Count==0?null:known.Sum();
        }
        void Details(List<MonthlyRow> rows,IEnumerable<AccountData> accounts,string period)
        {
            // Run local summaries through the same monthly conflict rules, isolated
            // from all peers (including one using the same display name).
            var personal=new List<KeyValuePair<string,PromptItem>>();
            if(accounts!=null)foreach(var a in accounts.Where(x=>x!=null && x.Month==period && !x.Empty)){
                var item=a.Item();
                if(Sharing.Check(item)!=""){Partial=true;continue;}
                personal.Add(new KeyValuePair<string,PromptItem>("local",item));
            }
            foreach(var row in MonthlyRow.Build(period,new List<Activity>(),new List<Bill>(),personal)){
                row.Person=null;
                rows.Add(row);
            }
            if(rows.Any(x=>x.AccountConflict))Partial=true;
            foreach(var group in rows.GroupBy(x=>new{Shared=!x.Mine,Name=Category(x.Provider)})
                .OrderBy(g=>g.Key.Shared).ThenBy(g=>g.Key.Name,StringComparer.Ordinal)){
                var activity=group.Where(x=>x.Activity!=null).ToList();
                var facts=group.Where(x=>x.Account!=null).Select(x=>x.Account).ToList();
                var plans=facts.Select(a=>a.Plan).Where(p=>!String.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase);
                if(plans.Any(p=>!UsageLine.KnownPlan(p)))Partial=true;
                var line=new UsageLine{Name=group.Key.Name,Shared=group.Key.Shared,
                    Count=activity.Count==0?(long?)null:activity.Sum(x=>(long)x.Activity.Count),
                    Plans=String.Join(" / ",plans.Where(UsageLine.KnownPlan).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)),
                    Jpy=SumKnown(facts.Select(a=>a.Jpy)),Usd=SumKnown(facts.Select(a=>a.Usd)),Meter=SumKnown(facts.Select(a=>a.Meter))};
                if(line.Count!=null || line.Plans!="" || line.Jpy!=null || line.Usd!=null || line.Meter!=null)Lines.Add(line);
            }
        }

        internal static UsageReport Demo()
        {
            var r=new UsageReport{Month=new DateTime(2026,9,1),AsOf=new DateTime(2026,10,1,9,0,0),Sample=true,Team=true};
            int[][] values={new[]{39,29,11,7,0,0},new[]{46,35,16,10,5,0},new[]{43,31,14,9,7,0},
                new[]{55,48,22,16,10,5},new[]{72,59,31,21,14,8},new[]{86,68,38,26,18,12}};
            for(int i=0;i<6;i++){
                int n=Math.Min(5,2+i);
                var m=new UsageMonth{Month=r.Month.AddMonths(i-5),People=n,Shared=n-1};
                for(int j=0;j<6;j++){
                    int count=values[i][j];if(count==0)continue;
                    m.Slices.Add(new UsageSlice{Name=Feeds.Sources[j],Count=count,People=Math.Max(1,n-j/2),Days=-1});
                    m.Count+=count;
                }
                r.Trend.Add(m);
            }
            r.Lines.Add(new UsageLine{Name="Codex",Count=20,Plans="Plus",Usd=20});
            foreach(var x in r.Providers){
                var line=new UsageLine{Shared=true,Name=x.Name,Count=x.Count-(x.Name=="Codex"?20:0)};
                if(x.Name=="Codex"){line.Plans="Plus / Pro";line.Jpy=3000;line.Usd=200;}
                if(x.Name=="Claude Code"){line.Plans="Pro";line.Usd=20;}
                if(x.Name=="Kimi"){line.Plans="Membership Plan";line.Meter=1.25m;}
                r.Lines.Add(line);
            }
            return r;
        }
        static string Value(decimal? v){return v.HasValue?v.Value.ToString("0.######",Activity.Iso):"";}
        // Six-month totals followed by explicitly separate selected-month detail.
        // Empty fields mean unavailable, never measured zero.
        internal string Csv()
        {
            var b=new StringBuilder("データ,対象,最終更新月,AI区分,会話・作業の記録数,集計元数（人数ではありません）,更新日数（自分のみ）,記録の有無,期間,集計上の注意,契約プラン,支払済みJPY,支払済みUSD,追加利用USD（参考・支払額に含めない）\r\n");
            foreach(var m in Trend)foreach(var x in m.Slices.DefaultIfEmpty()){
                b.Append(Sample?"見本（架空データ）":"集計").Append(Team?",自分＋共有分,":",自分のみ,")
                    .Append(Activity.Period(m.Month)).Append(',');
                if(x==null)b.Append(",,,,記録未確認,");
                else b.Append(Category(x.Name)).Append(',').Append(x.Count.ToString(CultureInfo.InvariantCulture))
                    .Append(',').Append(x.People.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(x.Days>0?x.Days.ToString(CultureInfo.InvariantCulture):"").Append(",記録あり,");
                b.Append(InProgress && m==Current?"月の途中":"過去の月").Append(',');
                if(Partial)b.Append("一部集計不可・");
                if(Team)b.Append("共有範囲は月ごとに異なります（Gmail は当月のみ）・");
                if(SakanaUnknown && m==Current)b.Append(MissingSakana);
                if(m==Current && x!=null && x.Name=="Sakana" && SakanaNote!="")
                    b.Append(SakanaNote).Append("いずれもこの PC の集計の内数です。");
                b.Append("手入力を含む最終更新月別。送信回数や利用率は示しません,,,,\r\n");
            }
            foreach(var line in Lines){
                b.Append(Sample?"見本内訳（架空データ）":"内訳").Append(line.Shared?",共有分,":",自分,")
                    .Append(Activity.Period(Month)).Append(',').Append(Category(line.Name)).Append(',')
                    .Append(line.Count.HasValue?line.Count.Value.ToString(Activity.Iso):"").Append(",,,記録あり,")
                    .Append(InProgress?"月の途中":"過去の月").Append(',');
                if(Partial)b.Append("一部集計不可・");
                b.Append("会話数は集計の内訳。支払済みは領収書で確認できた分のみ。空欄は未確認,")
                    .Append(UsageLine.SafePlans(line.Plans)).Append(',').Append(Value(line.Jpy)).Append(',')
                    .Append(Value(line.Usd)).Append(',').Append(Value(line.Meter)).Append("\r\n");
            }
            return b.ToString();
        }
    }
}
