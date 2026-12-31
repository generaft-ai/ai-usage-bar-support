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
        static AccountData Account(string ai,string plan,decimal? jpy=null,decimal? usd=null,decimal? meter=null){
            return new AccountData{Provider=ai,Month="2025-02",Plan=plan,Stamp=Stamp,Jpy=jpy,Usd=usd,Meter=meter,
                PaidDay=(jpy!=null || usd!=null)?"2025-02-01":""};
        }
        static void AccountCases(){
            var data=new Snapshot{Loaded=Stamp};
            data.Rows.Add(Record("Codex","first",Stamp));
            var latest=Account("Codex","Plus",1200,1.25m,0.1m).Item();
            var old=Account("Codex","Business",9999).Item();old.Utc=Stamp.AddHours(-1);
            var other=Account("Codex","Go",8888);other.Month="2025-01";other.PaidDay="2025-01-20";
            var peers=new List<KeyValuePair<string,PromptItem>>{
                Peer("private-person",latest),Peer("private-person",old),Peer("private-person",latest),
                Peer("private-person",other.Item()),Peer("private-person",Count("Codex",4,Stamp)),
                Peer("local",Account("Codex","Pro",1800,2.5m,0.025m).Item()),
                Peer("自分",Account("Codex","Plus",0).Item()),
                Peer("自分",Account("Kimi","",null,0,1.25m).Item()),
                Peer("自分",Account("Claude Code","Ultra").Item()),
                Peer("private-person",Account("Grok","",null,null,0).Item()),
                Peer("private-person",new Bill{Provider="Grok",Month="2025-02",Utc=Stamp,
                    Fee=321,Usage=123,Estimate=true,Currency="USD",Plan="private-ignore"}.Item())
            };
            var own=Account("Codex","Free",0,5);
            var local=new[]{own,own,other,Account("Sakana","Standard")};
            var team=UsageReport.Build(data,Month,true,peers,false,local);
            Check(!team.Partial && team.HasShared && team.Lines.Count==6,"selected month account-only records");
            Check(team.Current.Count==5 && team.Current.Tools==1 && team.Current.Shared==1,"accounts never add conversations or sources");
            var mine=team.Lines.Single(x=>x.Name=="Codex" && !x.Shared);
            Check(mine.Count==1 && mine.Plans=="Free" && mine.Paid=="¥0 / $5" && mine.Meter==null,"local data isolated");
            var shared=team.Lines.Single(x=>x.Name=="Codex" && x.Shared);
            Check(shared.Count==4 && shared.Plans=="Plus / Pro","distinct plans without identifying peers");
            Check(shared.Jpy==3000 && shared.Usd==3.75m && shared.Meter==0.125m &&
                shared.Paid=="¥3,000 / $3.75","latest per source, separate currencies and meter");
            var kimi=team.Lines.Single(x=>x.Name=="Kimi");
            Check(kimi.Count==null && kimi.Plans=="" && kimi.Jpy==null && kimi.Usd==0 && kimi.Paid=="$0","zero receipt without plan or count");
            var claude=team.Lines.Single(x=>x.Name=="Claude Code");
            Check(claude.Count==null && claude.Plans=="Ultra" && claude.Paid=="—" && claude.Meter==null,"plan-only grant");
            var grok=team.Lines.Single(x=>x.Name=="Grok");
            Check(grok.Count==null && grok.Plans=="" && grok.Paid=="—" && grok.Meter==0,"meter-only and no manual billing");
            var csv=team.Csv().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            Check(csv.All(x=>x.Split(',').Length==14) && csv.Any(x=>x.StartsWith("内訳,共有分,2025-02,Codex,4,")
                && x.EndsWith(",Plus / Pro,3000,3.75,0.125")),"CSV plan and payments without thousands separator");
            Check(csv.Any(x=>x.StartsWith("内訳,共有分,2025-02,Kimi,,,,") && x.EndsWith(",,,0,1.25")),"CSV distinguishes unknown and zero");
            var html=UsageHtml.Render(team);
            Check(html.Contains("Plus / Pro") && html.Contains("¥3,000") && html.Contains("$3.75") &&
                html.Contains("$0.125") && html.Contains("$0.00") && html.Contains("Ultra"),"visible HTML breakdown");
            Private(team);
            var personal=UsageReport.Build(data,Month,false,peers,true,local);
            Check(!personal.HasShared && !personal.Partial && personal.Lines.Count==2 &&
                !personal.Csv().Contains("Ultra") && !UsageHtml.Render(personal).Contains("Ultra"),"team disabled");
            var january=UsageReport.Build(data,Month.AddMonths(-1),true,peers,false);
            Check(january.HasShared && january.Lines.Single().Jpy==8888 && january.Current.People==0 &&
                UsageHtml.Render(january).Contains("¥8,888"),"payment without activity in selected month");
            peers.Add(Peer("private-person",Account("Codex","Max",15).Item()));
            var conflict=UsageReport.Build(data,Month,true,peers,false,local);
            var rest=conflict.Lines.Single(x=>x.Shared && x.Name=="Codex");
            Check(conflict.Partial && rest.Jpy==1800 && rest.Usd==2.5m && rest.Meter==0.025m &&
                rest.Count==4 && rest.Plans=="Plus / Pro","exclude conflicted account without losing valid activity");
            var bad=Account("Kimi","Pro").Item();bad.Text+="\nprivate-extra";
            var guarded=UsageReport.Build(data,Month,true,new[]{Peer("private-label",bad),
                Peer("private-person",Account("Codex","private-label",92).Item())},false);
            Check(guarded.Partial && guarded.Lines.Single(x=>x.Shared).Plans=="" &&
                guarded.Lines.Single(x=>x.Shared).Jpy==92,"unknown free text plan never exported");
            guarded.Lines.First().Plans="=HYPERLINK(private-data),@SUM(1,2)";
            Private(guarded);
            var grant=new MailView{Peer=new Peer{Name="private-source",Enabled=true,Secret="test"},Status="受信中"};
            grant.Items.Add(latest);grant.Items.Add(Count("Codex",4,Stamp));
            foreach(var item in grant.Items)item.SharedUtc=Stamp;
            Func<UsageReport> read=()=>UsageReport.Build(data,Month,true,PromptCenter.GrantedItems(grant,Stamp)
                .Select(item=>Peer(grant.Peer.Name,item)),false);
            var before=read();
            Check(before.HasShared && before.Lines.Single(x=>x.Shared).Count==4 &&
                before.Lines.Single(x=>x.Shared).Jpy==1200,"active grant");
            grant.Items.Clear();
            var changed=Account("Codex","Pro").Item();changed.SharedUtc=Stamp;grant.Items.Add(changed);
            var restricted=read();
            Check(restricted.HasShared && restricted.Lines.Single(x=>x.Shared).Count==null &&
                restricted.Lines.Single(x=>x.Shared).Jpy==null,"updated grant drops previously granted fields");
            grant.Status="共有終了";
            var after=read();
            Check(!after.HasShared && after.Lines.Count==1 && !after.Csv().Contains("内訳,共有分,"),"stopped grant");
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
            Check(lines.Length==7 && lines.All(line=>line.Split(',').Length==14),"CSV header and six consistent rows");
            foreach(var m in empty.Trend){
                var key=Activity.Period(m.Month);
                Check(lines.Any(line=>line.Contains(","+key+",,,,,記録未確認,")),
                    "missing count left blank for "+key);
            }
            var demo=UsageReport.Demo();
            Check(demo.Sample && demo.Team && demo.Month==new DateTime(2026,9,1),"fixed demonstration month");
            Check(demo.Current.Count==248 && demo.Current.People==5 && demo.Current.Tools==6,"demonstration figures");
            Check(demo.Providers.Sum(p=>p.Count)==demo.Current.Count,"demo rows reconcile");
            Check(demo.HasShared && demo.Lines.Any(x=>x.Meter>0) &&
                demo.Providers.All(x=>demo.Lines.Where(y=>y.Name==x.Name).Sum(y=>y.Count)==x.Count),"sample detail reconciles");
            Check(UsageHtml.Render(demo).Contains("架空データ") && UsageHtml.Render(demo).Contains("サンプル") &&
                demo.Csv().Contains("架空データ"),
                "visible sample label");
            Private(demo);
            AccountCases();
            Console.WriteLine("Usage report: "+tests+" checks passed.");
        }
    }
}
