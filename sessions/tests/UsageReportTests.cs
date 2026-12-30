using System;
using System.Collections.Generic;
using System.Linq;

namespace UsageSessions
{
    internal static class UsageReportTests
    {
        static int tests;
        static readonly DateTime Month=new DateTime(2025,2,1);
        static readonly DateTime Stamp=new DateTime(2025,2,12,10,0,0,DateTimeKind.Utc);
        static void Check(bool value,string why){
            tests++;
            if(!value)throw new Exception("Usage report: "+why);
        }
        static Row Record(string ai,string id,DateTime utc){
            return new Row{Provider=ai,Id="private-id-"+id,Utc=utc,Title="private-title",
                Detail="private-detail",WorkProject="private-project",Model="private-model"};
        }
        static KeyValuePair<string,PromptItem> Peer(string who,PromptItem item){
            return new KeyValuePair<string,PromptItem>(who,item);
        }
        static PromptItem Count(string ai,int n,DateTime stamp){
            return new Activity{Provider=ai,Month="2025-02",Count=n,Days=1,Utc=stamp}.Item();
        }
        static void Private(UsageReport report){
            var html=UsageHtml.Render(report);
            var csv=report.Csv();
            foreach(var text in new[]{html,csv}){
                foreach(var raw in new[]{"private-","<script","HYPERLINK","onerror=","@SUM("})
                    Check(text.IndexOf(raw,StringComparison.OrdinalIgnoreCase)<0,"private or active text in export: "+raw);
            }
            Check(html.Contains("default-src 'none'") && html.Contains("@media print"),"offline print document");
        }
        static void Main(){
            var s=new Snapshot{Loaded=Stamp};
            var first=Stamp.AddDays(-3);
            s.Rows.Add(Record("Codex","repeat",first.AddMonths(-1)));
            s.Rows.Add(Record("Codex","repeat",first));
            s.Rows.Add(Record("Codex","repeat",first));
            s.Rows.Add(Record("Codex","same-day",first));
            s.Rows.Add(Record("Codex","next-day",first.AddDays(1)));
            var child=Record("Codex","child",first);
            s.Children.Add(child.Key);
            s.Rows.Add(child);
            s.Rows.Add(Record("Grok","old",first.AddMonths(-1)));
            s.Rows.Add(Record("Kimi","edge",first.AddMonths(-5)));
            s.Rows.Add(Record("Kimi","outside",first.AddMonths(-6)));
            s.Rows.Add(Record("Kimi","future-month",first.AddMonths(1)));
            // Equal IDs on different services remain distinct. Labels must never appear in exports.
            s.Rows.Add(Record("=HYPERLINK(\"private-link\")","repeat",first));
            s.Rows.Add(Record("<script>private-script</script>","repeat",first));
            var latest=Count("Codex",7,Stamp);
            var peers=new List<KeyValuePair<string,PromptItem>>{
                Peer("private-person",Count("Codex",11,Stamp.AddMinutes(-1))),
                Peer("private-person",latest),Peer("private-person",latest),
                Peer("private-person",Count("Grok",3,Stamp)),
                Peer("自分",Count("Codex",2,Stamp))
            };
            foreach(var kind in new[]{"prompt","manual","task","template","account","billing"})
                peers.Add(Peer("private-ignored",new PromptItem{Kind=kind,Provider="Kimi",Session="private-session",
                    Utc=Stamp,Text="@SUM(1,2) private-prompt <img onerror=private-attribute>"}));
            var own=UsageReport.Build(s,Month,false,peers,false);
            Check(!own.Team && !own.Sample && !own.Partial,"personal report ignores peer records");
            Check(own.Current.Count==5 && own.Current.People==1 && own.Current.Shared==0,"personal scope");
            Check(own.Trend.Count==6 && own.Trend.First().Month==Month.AddMonths(-5) &&
                own.Trend.Last().Month==Month && own.Trend.Sum(m=>m.Count)==7,"six months across year boundary");
            Check(own.Trend.Single(m=>m.Month==Month.AddMonths(-1)).Count==1,"latest month only");
            var codex=own.Providers.Single(x=>x.Name=="Codex");
            Check(codex.Count==3 && codex.Days==2 && codex.People==1,"top-level IDs and distinct update days");
            var other=own.Providers.Single(x=>x.Name=="その他");
            Check(own.Current.Tools==2 && other.Count==2 && other.People==1 && other.Days==1,"custom labels grouped, union of days");
            Check(own.Csv().Contains(",自分のみ,2025-02,Codex,3,1,2,") &&
                own.Csv().Contains(",2025-01,Grok,1,1,1,") && !own.Csv().Contains("2025-03"),"personal CSV month boundaries");
            Check(!UsageHtml.Render(own).Contains("チーム集計") && !UsageHtml.Render(own).Contains("架空データ"),
                "personal scope in HTML");
            Private(own);

            var team=UsageReport.Build(s,Month,true,peers,false);
            Check(team.Team && !team.Partial && team.Current.Count==17,"latest activity only, no prompt or account records");
            Check(team.Current.People==3 && team.Current.Shared==2 && team.Current.Tools==3,"distinct sources including peer named 自分");
            Check(team.Providers.Single(x=>x.Name=="Codex").Count==12 &&
                team.Providers.Single(x=>x.Name=="Codex").People==3,"source count per provider");
            Check(team.Providers.All(x=>x.Days==-1),"no sum of team days");
            Check(team.Csv().Contains(",自分＋共有分,2025-02,Codex,12,3,,") &&
                team.Csv().Contains(",2025-02,その他,2,1,,"),"provider totals and omitted team days in CSV");
            Private(team);

            var privateServices=new[]{
                Peer("private-sender",Count("private-client",4,Stamp)),
                Peer("private-sender",Count("private-vendor",5,Stamp))
            };
            var sharedOnly=UsageReport.Build(new Snapshot{Loaded=Stamp},Month,true,privateServices,false);
            Check(!sharedOnly.Partial && sharedOnly.Current.People==1 && sharedOnly.Current.Shared==1 &&
                sharedOnly.Providers.Single().Name=="その他" && sharedOnly.Providers.Single().Count==9,
                "custom shared services included once without adding an empty local source");
            Private(sharedOnly);

            peers.Add(Peer("private-person",Count("Codex",15,Stamp)));
            var conflict=UsageReport.Build(s,Month,true,peers,false);
            Check(conflict.Partial && conflict.Current.Count==10,"exclude entire conflicting provider, retain other sources");
            Check(UsageHtml.Render(conflict).Contains("一部") && conflict.Csv().Contains("一部集計不可"),"partial report warning");
            var invalid=new[]{Peer("private-person",new PromptItem{Kind="activity",Provider="Kimi",Utc=Stamp,Text="private-invalid"})};
            var rejected=UsageReport.Build(s,Month,true,invalid,false);
            Check(rejected.Partial && rejected.Current.Count==5,"malformed shared activity");
            Check(!UsageReport.Build(s,Month,false,invalid,true).Partial,"personal report skips failing team data");
            Private(rejected);
            var none=new KeyValuePair<string,PromptItem>[0];
            Check(UsageReport.Build(s,Month,true,none,true).Partial,"sharing read failure");
            s.Errors++;
            Check(UsageReport.Build(s,Month,false,none,false).Partial,"local read failure");

            var empty=UsageReport.Build(new Snapshot{Loaded=Stamp},Month,false,none,false);
            var page=UsageHtml.Render(empty);
            Check(empty.Current.Count==0 && empty.Current.People==0 && empty.Providers.Count==0,"no invented sources");
            Check(page.Contains("利用がなかったとは限りません") && page.Contains("<dd>—</dd>") &&
                !page.Contains("<dd>0") && !page.Contains("<b>0</b>"),"absence is not zero usage");
            var lines=empty.Csv().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            Check(lines.Length==7 && lines.All(line=>line.Split(',').Length==10),"CSV header and six consistent rows");
            foreach(var m in empty.Trend){
                var key=Activity.Period(m.Month);
                Check(lines.Any(line=>line.Contains(","+key+",,,,,記録未確認,")),
                    "missing count left blank for "+key);
            }
            var demo=UsageReport.Demo();
            Check(demo.Sample && demo.Team && demo.Month==new DateTime(2026,9,1),"fixed demonstration month");
            Check(demo.Current.Count==248 && demo.Current.People==5 && demo.Current.Tools==6,"demonstration figures");
            Check(demo.Providers.Sum(p=>p.Count)==demo.Current.Count,"demo rows reconcile");
            Check(UsageHtml.Render(demo).Contains("架空データ") && UsageHtml.Render(demo).Contains("サンプル") &&
                demo.Csv().Contains("架空データ"),
                "visible sample label");
            Private(demo);
            Console.WriteLine("Usage report: "+tests+" checks passed.");
        }
    }
}
