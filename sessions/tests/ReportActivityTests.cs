using System;
using System.Linq;

namespace UsageSessions
{
    internal static class ReportActivityTests
    {
        static void Check(bool ok){if(!ok)throw new Exception("Activity report mismatch");}
        public static void Main(){
            var now=DateTime.UtcNow.AddMinutes(-1);
            var then=now.ToLocalTime().AddMonths(-1).ToUniversalTime();
            var data=new Snapshot{Loaded=now};
            var child=new Row{Provider="Claude Code",Id="child",Utc=now,Model="fugu-max"};
            data.Children.Add(child.Key);
            data.Rows.AddRange(new[]{
                new Row{Provider="Sakana",Id="id-A",Utc=then},
                new Row{Provider="Codex",Id="native",Utc=now,Model="fugu-ultra-v1.1"},
                new Row{Provider="Claude Code",Id="native2",Utc=now,Model="opus"},child,
                new Row{Provider="Codex",Id="other:feed",Utc=now,Model="fugu"}
            });
            data.DesktopSignals.Add(new Row{Provider="Muse",Id="muse:desktop",Utc=now});
            var extra=new[]{
                new Row{Provider="Sakana",Id="id-a",Utc=now},
                new Row{Provider="Sakana",Id="id-B",Utc=now},
                new Row{Provider="Muse",Id="id-A",Utc=now,Title="private-title"},
                new Row{Provider="Muse",Id="id-A",Utc=then},
                new Row{Provider="Codex",Id="other",Utc=now}
            };
            var view=UsageReport.WithLocalHistory(data,extra);
            var report=UsageReport.Build(view,now.ToLocalTime(),false,null,false);
            Check(report.Current.Count==6 && report.Providers.Count==4);
            Check(report.Providers.Single(x=>x.Name=="Sakana").Count==3);
            Check(report.Providers.Single(x=>x.Name=="Muse").Count==1);
            Check(!report.Partial && report.Trend.Sum(x=>x.Count)==6);
            var csv=report.Csv();
            var html=UsageHtml.Render(report);
            Check(csv.Contains(",Muse,1,") && csv.Contains(",Sakana,3,"));
            Check(html.Contains("Muse") && html.Contains("Sakana"));
            Check(!html.Contains("private-title") && !csv.Contains("id-A"));
            Check(data.Rows.Count==5 && data.Rows[0].Utc==then);
            var original=Activity.Local(data,forSharing:true);
            Check(original.Single(x=>x.Provider=="Codex").Count==2 && !original.Any(x=>x.Provider=="Muse"));
            var blank=UsageReport.Build(new Snapshot(),now.ToLocalTime(),false,null,false);
            blank.DescribeLocalSources(true);
            Check(blank.Current.Count==0 && blank.Csv().Contains(UsageReport.MissingSakana));
            Check(UsageHtml.Render(blank).Contains("Sakana の会話数は未確認"));
            report.DescribeLocalSources(true);
            Check(!report.SakanaUnknown);
            foreach(string name in new[]{"fugu[1m]","fugu-max[1m]","fugu-ultra[1m]","sakana-namazu"})
                Check(new Row{Provider="Claude Code",Id="native",Model=name}.WorkProvider=="Sakana");
            Console.WriteLine("ReportActivityTests OK");
        }
    }
}
