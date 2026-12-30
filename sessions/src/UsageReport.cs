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
    // The export model never retains member identifiers, user-defined labels or raw records.
    internal sealed class UsageReport
    {
        internal bool Sample,Team,Partial,InProgress;
        internal DateTime Month,AsOf;
        internal readonly List<UsageMonth> Trend=new List<UsageMonth>();
        internal UsageMonth Current {get{return Trend.Last();}}
        internal List<UsageSlice> Providers {get{return Current.Slices;}}
        internal static string Category(string name){return (Feeds.Sources.Contains(name) || WorkAi.Known(name))?name:"その他";}

        internal static UsageReport Load(Snapshot data,DateTime selected,bool team)
        {
            bool problem=false;
            var peers=team?PromptCenter.ReportRows(out problem,true):null;
            return Build(data,selected,team,peers,problem);
        }
        internal static UsageReport Build(Snapshot data,DateTime selected,bool team,
            IEnumerable<KeyValuePair<string,PromptItem>> peers,bool problems)
        {
            var month=new DateTime(selected.Year,selected.Month,1);
            var now=DateTime.Now;
            var report=new UsageReport{Month=month,AsOf=now,Team=team,
                Partial=data.Errors>0 || (team && problems),
                InProgress=month==new DateTime(now.Year,now.Month,1)};
            var counts=new List<KeyValuePair<string,PromptItem>>();
            if(team && peers!=null)foreach(var pair in peers)
            {
                if(pair.Value==null || pair.Value.Kind!="activity")continue;
                if(String.IsNullOrWhiteSpace(pair.Key) || Sharing.Check(pair.Value)!=""){report.Partial=true;continue;}
                counts.Add(pair);
            }
            // Merge custom providers only after deduplication so the day count is a union.
            var local=Activity.Local(data,Category);
            var until=now.ToUniversalTime().AddMinutes(2);
            if(data.Rows.Any(r=>String.IsNullOrEmpty(r.Id) || String.IsNullOrEmpty(r.Provider) ||
                r.Utc.Kind!=DateTimeKind.Utc || r.Utc.Year<1970 || r.Utc>until))report.Partial=true;
            for(int i=-5;i<=0;i++)
            {
                var m=new UsageMonth{Month=month.AddMonths(i)};
                var rows=MonthlyRow.Build(Activity.Period(m.Month),local,new List<Bill>(),counts);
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
            return r;
        }
        // One row per service per month. Empty fields mean unavailable, never measured zero.
        internal string Csv()
        {
            var b=new StringBuilder("データ,対象,最終更新月,AI区分,会話・作業の記録数,集計元数（人数ではありません）,更新日数（自分のみ）,記録の有無,期間,集計上の注意\r\n");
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
                b.Append("手入力を含む最終更新月別。送信回数や利用率は示しません\r\n");
            }
            return b.ToString();
        }
    }
}
