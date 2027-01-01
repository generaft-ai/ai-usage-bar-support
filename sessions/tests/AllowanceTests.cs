using System;
using System.Linq;
namespace UsageSessions
{
    static class AllowanceTests
    {
        static void Check(bool pass,string label){if(!pass)throw new Exception(label);}
        static void Main()
        {
            var screen=new QuotaScreen();
            screen.Feed("untrusted \u001b]52;x;abc\u0007\u001b[2J\u001b[1;1HUsage limit\r\nWeekly limit (SuperGrok)\r\n\u001b[36m"+new string('█',15)+new string('░',15)+"  50%\u001b[0m\r\nResets: May 29, 00:00");
            var g=Allowance.Parse(false,screen.Text);
            Check(g.Count==1 && g[0].Remaining==50 && g[0].Label=="週間" && g[0].Detail.Contains("May 29, 00:00"),"Grok allowance");
            var grok=Allowance.Parse(false,screen.Text.Replace("May 29, 00:00","in 3d 2h 5m")).Single();
            Check(grok.ResetUtc==grok.Utc.AddDays(3).AddMinutes(125),"Grok countdown");
            Check(g[0].ResetUtc==DateTime.MinValue,"Grok unzoned time remains text");
            Check(TeamGrid.ResetStamp(g[0])=="5/29 00:00 時差不明","Grok screen clock without a guessed date or offset");
            var clock=Allowance.Parse(false,screen.Text.Replace("May 29, 00:00","January 5, 09:45")).Single();
            var fresh=new PersonalReading{Provider="Grok",Slot=2,Kind="login",Quotas={clock}}.At(clock.Utc);
            Check(clock.ResetUtc==DateTime.MinValue && clock.Detail.Contains("タイムゾーンの記載なし") &&
                TeamGrid.ResetStamp(fresh.Quotas.Single())=="1/5 09:45 時差不明" &&
                PersonalBook.NextRead(fresh,clock.Utc,300)==clock.Utc.AddSeconds(300),"Grok per-account copy, not a scheduler instant");
            foreach(string bad in new[]{"February 30, 14:00","January 15, 24:00","May 29, 10:60","January 5, 09:45 unrelated","09:45"})
                Check(Allowance.Parse(false,screen.Text.Replace("May 29, 00:00",bad)).Single().GrokResetClock=="","invalid Grok clock "+bad);
            var clocks=Allowance.Parse(false,"Usage limit\nDaily limit\n"+new string('░',30)+" 10%\nResets: June 3, 07:28\n"+
                "Weekly limit\n"+new string('█',30)+" 58%\nResets: June 8, 20:03");
            Check(clocks.Count==2 && clocks[0].GrokResetClock=="6/3 07:28" && clocks[1].GrokResetClock=="6/8 20:03" &&
                clocks.All(q=>q.ResetUtc==DateTime.MinValue),"distinct Grok clocks without time zones");
            var stamp=DateTime.UtcNow.AddHours(20);
            var grokPair=Allowance.Parse(false,"Usage limit\nDaily limit\n"+new string('░',30)+" 10%\nResets: "+
                stamp.ToString("o",System.Globalization.CultureInfo.InvariantCulture)+"\nWeekly limit\n"+new string('█',30)+" 58%\nResets in 2d");
            Check(grokPair.Count==2 && grokPair[0].ResetUtc==stamp && grokPair[1].ResetUtc==grokPair[1].Utc.AddDays(2),
                "distinct Grok instants and countdowns");
            Check(Allowance.Parse(false,screen.Text.Replace("May 29, 00:00","in 8d")).Single().ResetUtc==DateTime.MinValue,
                "reject impossible Grok countdown");
            screen.Feed("\u001b[3;33H100%");
            Check(Allowance.Parse(false,screen.Text).Single().Remaining==0,"Grok redraw");
            Check(!screen.Text.Contains("abc"),"skip terminal controls");
            string usage="Usage limit\nMonthly limit\n"+new string('░',30)+"  0%\nUsage: $34.00 / $100.00 per month\n";
            Check(Allowance.Parse(false,usage).Single().Remaining==100,"monthly");
            Check(Allowance.Parse(false,"Usage limit\nSession usage\n"+new string('░',30)+"  30%").Count==0,"not session");
            Check(Allowance.Parse(false,usage.Replace("  0%","  102%")).Count==0,"out of range");
            Check(Allowance.Parse(false,usage.Replace("Usage limit","Context usage")).Count==0,"context");
            Check(Allowance.Parse(false,"Usage limit\nUsage limits are managed by your team.\n"+usage).Count==0,"team");
            string s="Settings Status Config Usage Stats\nCurrent session\n██  12% used\nResets 3pm (Asia/Tokyo)\nCurrent week (all models)\n██ 35% used\nCurrent week (Fable)\n██ 50% used\n56% of your usage was in parallel\n";
            var c=Allowance.Parse(true,s);
            Check(c.Count==3 && c[0].Remaining==88 && c[1].Remaining==65 && c[2].Remaining==50 && c[2].Label=="Fable","Claude windows");
            Check(Allowance.Parse(true,"Usage\n54% of your usage\n37% used").Count==0,"unrelated percentage");
            Check(Allowance.Parse(true,"Settings Usage\nCurrent Session\n██  12% left\n").Single().Remaining==12,"remaining is not used");
            Check(Allowance.Parse(true,"Usage\nSession\nTotal cost: $0\nUsage: 0 tokens\nCurrent week (All models)\n██  55% used\nCurrent week (Fable)\n██  7% used")
                .Select(x=>x.Label).SequenceEqual(new[]{"7日","Fable"}),"weekly-only account");
            var separate=Allowance.Parse(true,"Usage\nCurrent week (all models)\n██ 30% used\nCurrent week (Fable)\n██ 75% used\n"+
                "Current week (Opus only)\n██ 48% used\nCurrent session (Opus only)\n██ 17% remaining\n"+
                "Current week (Focus)\n░░░░\n21.5% used\nCurrent week (Sonnet & Haiku)\n██ 20% used");
            Check(separate.Select(x=>x.Label).SequenceEqual(new[]{"7日","Fable","Opus","Opus 5時間","Focus","Sonnet & Haiku"}) &&
                separate.Select(x=>x.Remaining).SequenceEqual(new[]{70d,25d,52d,17d,78.5d,80d}),"distinct model and period windows, including wrapped bar");
            Check(Allowance.Parse(true,"Usage\nCurrent session\nCurrent week (all models)\n20% of your usage was in parallel\nCurrent week (Fable)\n40% used")
                .Select(x=>x.Label).SequenceEqual(new[]{"Fable"}),"do not infer general quotas from other sections");
            Check(Allowance.Parse(true,"Usage\nCurrent week (Fable only)\n7% used\nCurrent week (fable)\n7% used").Count==1,"normalize duplicate scope");
            var pair=Allowance.Parse(true,"Usage\nCurrent week (all models)\n11% used\nCurrent week (OPUS only)\n12% used\n"+
                "Current week (Fable or Mythos)\n██ 37% used\nCurrent session (Mythos / Fable)\n██ 28% remaining\n"+
                "Current week (Fable & Mythos only)\n37% used\nCurrent month (opus 5.6)\n15% used");
            Check(pair.Select(q=>q.Label).SequenceEqual(new[]{"7日","Opus","Fable/Mythos","Fable/Mythos 5時間","Opus 5.6 月間"}) &&
                pair.Select(q=>q.Remaining).SequenceEqual(new[]{89d,88d,63d,28d,85d}),"explicit joint meter, separate total and periods");
            Check(Allowance.Parse(true,"Usage\nCurrent week (Fable)\n74% used\nCurrent week (Mythos)\n74% used")
                .Select(q=>q.Label).SequenceEqual(new[]{"Fable","Mythos"}),"do not merge equal standalone meters");
            Check(Allowance.Parse(true,"Usage\nCurrent week (all models)\n44% used\nCurrent week (FableまたはMythos)\n91% used")
                .Select(q=>q.Label).SequenceEqual(new[]{"7日","Fable/Mythos"}),"no derived Opus quota");
            Check(Allowance.Parse(true,"Usage\nCurrent day\n0% used\nCurrent month (Opus)\n49% used\nSpend limit\n25% used")
                .Select(x=>x.Label).SequenceEqual(new[]{"日間","Opus 月間","支出枠"}),"explicit periods, spend cap");
            Check(ClaudeWeb.LimitLabel("すべてのモデル")=="7日" && ClaudeWeb.LimitLabel("Opus のみ")=="Opus" &&
                ClaudeWeb.LimitLabel("Focus only")=="Focus" && ClaudeWeb.LimitLabel("Fable")=="Fable" &&
                ClaudeWeb.LimitLabel("Sonnetのみ")=="Sonnet" && ClaudeWeb.LimitLabel("Use Opus") == null &&
                ClaudeWeb.LimitLabel("Other account") == null && ClaudeWeb.LimitLabel(null)==null,"distinct website model headings only");
            Check(ClaudeWeb.LimitLabel("Fable or Mythos only")=="Fable/Mythos" &&
                ClaudeWeb.LimitLabel("Mythos／Fable のみ")=="Fable/Mythos" &&
                ClaudeWeb.LimitLabel("Fable と Mythos")=="Fable/Mythos" &&
                ClaudeWeb.LimitLabel("Fable or Mythos demo")==null &&
                ClaudeWeb.LimitLabel("Opus and Fable")==null,"exact combined web headings only");
            Check(ClaudeWeb.HasUsageSections(new[]{"Opus","Fable/Mythos"}) &&
                ClaudeWeb.HasUsageSections(new[]{"7日","Fable"}) &&
                !ClaudeWeb.HasUsageSections(new[]{"Fable","Mythos"}) &&
                !ClaudeWeb.HasUsageSections(new[]{"Opus","Opus"}),"two explicit categories can anchor the official usage view");
            Check(!Allowance.Ready(true,"Claude Code Safe mode\n❯ \nOAuth session expired"),"expired OAuth");
            var now=new DateTime(2026,12,30,13,0,0,DateTimeKind.Utc);
            Check(Allowance.ClaudeReset("Resets Jan 2, 11am (Asia/Tokyo)",now)==new DateTime(2027,1,2,2,0,0,DateTimeKind.Utc) &&
                Allowance.ClaudeReset("Resets 12:30am (Asia/Tokyo)",now)==now.AddMinutes(150) &&
                Allowance.ClaudeReset("Resets 1pm (America/New_York)",now)==DateTime.MinValue &&
                Allowance.ClaudeReset("Resets Dec 1, 11am (Asia/Tokyo)",now)==DateTime.MinValue &&
                Allowance.ClaudeReset("Resets 12:60pm (UTC)",now)==DateTime.MinValue,"reset time, rollover, unknown timezone");
            Check(ClaudeWeb.IsPage("https://claude.ai/settings/usage") && !ClaudeWeb.IsPage("https://claude.ai/settings/usage?other") &&
                ClaudeWeb.IsPage("https://claude.ai/new#settings/usage") &&
                !ClaudeWeb.IsPage("https://claude.ai/new#settings/usage?other") &&
                !ClaudeWeb.IsPage("https://claude.ai/new#settings/profile") &&
                !ClaudeWeb.IsPage("https://claude.ai.example/new#settings/usage") &&
                !ClaudeWeb.IsPage("https://claude.ai.example/settings/usage") && !ClaudeWeb.IsPage("https://claude.ai/chat"),"official page only");
            Check(ClaudeWeb.Remaining("20% used")==80 && ClaudeWeb.Remaining("15.5% 使用済み")==84.5 &&
                ClaudeWeb.Remaining("使用率：100%")==0 && !ClaudeWeb.Remaining("50% left").HasValue &&
                !ClaudeWeb.Remaining("101% used").HasValue && !ClaudeWeb.Remaining("41% of your usage").HasValue,"display percentages");
            string[] week={"今週","2 倍","6:00 (金曜日) にリセット","現在：7 日中 4 日目","34%","Claude Code","34%"};
            string[] fable={"Fable","週間の利用上限の最大 50%","Fable の上限の 71%"};
            Func<string[],string[],Quota[]> jp=(w,f)=>ClaudeWeb.JapaneseWeekly(new[]{w},new[]{f}).ToArray();
            var ultra=jp(week,fable);
            Check(ClaudeWeb.LimitLabel("今週")=="7日" &&
                ultra.Select(q=>q.Label).SequenceEqual(new[]{"7日","Fable"}) &&
                ultra.Select(q=>q.Remaining).SequenceEqual(new[]{66d,29d}) && ultra.All(ClaudeWeb.IsWeb),
                "Japanese weekly total, independent Fable, neither ceiling nor duplicate product share");
            Check(jp(week.Take(5).ToArray(),fable).Length==2 &&
                jp(week.Take(6).Concat(new[]{"5%"}).ToArray(),fable)[0].Remaining==66,
                "breakdown is optional and never supplies usage");
            var duet=new[]{"Duet","クレジット","82%"};
            string[] fullFable={"Fable","週間の利用上限の最大 50%","6:00 (金曜日) にリセット","現在：7 日中 4 日目",
                "Fable の上限の 71%","Claude Duet クレジット","当社が負担する使用量","82%"};
            foreach(var card in new[]{fullFable,fullFable.Take(5).ToArray(),fullFable.Where((t,i)=>i!=2).ToArray(),
                fullFable.Where((t,i)=>i!=3).ToArray(),fullFable.Where((t,i)=>i!=5).ToArray()})
                Check(jp(week,card).Select(q=>q.Remaining).SequenceEqual(new[]{66d,29d}),
                    "Japanese Ultra Fable with optional reset and progress, before Duet and covered usage");
            Check(jp(week,fullFable.Where((t,i)=>i!=4).ToArray()).Length==0 &&
                jp(week,new[]{fable[0],fable[1],"26:00 (金曜日) にリセット",fable[2]}).Length==0 &&
                jp(week,new[]{fable[0],fable[1],"現在：7 日中 8 日目",fable[2]}).Length==0,
                "credits, invalid reset or invalid day do not establish Fable usage");
            Check(jp(week,fable.Concat(duet).ToArray()).Select(q=>q.Remaining).SequenceEqual(new[]{66d,29d}) &&
                jp(week.Concat(duet).ToArray(),fable).Length==2 && jp(duet,fable).Length==0 &&
                jp(week,duet).Length==0 && jp(week.Take(4).Concat(duet).ToArray(),fable).Length==0,
                "a separate Duet section cannot replace either required weekly observation");
            Check(ClaudeWeb.JapaneseWeekly(new[]{new[]{"今週"},week},new[]{new[]{"Fable"},fable}).Count==2,
                "the two cards can sit one level above their headings");
            Check(jp(new[]{"今週","6:00（金曜日）にリセット","現在: 7日中1日目","38.5","％"},
                new[]{"Fable","週間の利用上限の最大","50%","Fable の上限の","100%"}).Select(q=>q.Remaining)
                .SequenceEqual(new[]{61.5d,0d}),"split text nodes and boundaries");
            Check(!ClaudeWeb.Remaining("34%").HasValue && !ClaudeWeb.Remaining(fable[1]).HasValue &&
                !ClaudeWeb.Remaining(fable[2]).HasValue,"bare or model percentages not recognized out of context");
            Check(ClaudeWeb.BarRemaining("今週",0,100,34)==66 &&
                ClaudeWeb.BarRemaining("Fable",0,100,71)==29 &&
                ClaudeWeb.BarRemaining("今週",0,100,0)==100 &&
                ClaudeWeb.BarRemaining("Fable",0,100,100)==0,"Chrome Japanese weekly and Fable progress bars");
            foreach(var name in new[]{"Claude Code","Claude Duet クレジット","当社が負担する使用量","Opus","Fable の上限","",null})
                Check(!ClaudeWeb.BarRemaining(name,0,100,34).HasValue,"ignore unrelated progress bars");
            Check(!ClaudeWeb.BarRemaining("今週",0,1,0.38).HasValue &&
                !ClaudeWeb.BarRemaining("今週",1,100,34).HasValue &&
                !ClaudeWeb.BarRemaining("Fable",0,100,-1).HasValue &&
                !ClaudeWeb.BarRemaining("Fable",0,100,101).HasValue &&
                !ClaudeWeb.BarRemaining("今週",0,100,Double.NaN).HasValue &&
                !ClaudeWeb.BarRemaining("今週",0,100,Double.PositiveInfinity).HasValue,"progress range validation");
            foreach(var bad in new[]{week.Where(t=>t!="34%").ToArray(),week.Where((t,i)=>i!=4).ToArray(),
                week.Where((t,i)=>i!=2).ToArray(),week.Where((t,i)=>i!=3).ToArray(),week.Concat(new[]{"34%"}).ToArray(),
                new[]{"今週","34%"},new[]{"今週","6:00 (金曜日) にリセット","現在：7日中8日目","34%"},
                week.Take(4).Concat(new[]{"101%"}).ToArray(),week.Take(4).Concat(new[]{"クレジット","34%"}).ToArray()})
                Check(jp(bad,fable).Length==0,"unknown, incomplete or ambiguous weekly card");
            foreach(var bad in new[]{fable.Take(2).ToArray(),new[]{"Fable","71%"},new[]{"Fable",fable[1],"71%"},
                new[]{"Fable",fable[1],"クレジットの上限の 71%"},new[]{"Fable",fable[1],"Fable の上限の 101%"},
                new[]{"Fable",fable[1],fable[2],"クレジット 71%"},new[]{"Fable",fable[1],fable[2],fable[2]}})
                Check(jp(week,bad).Length==0,"no ceiling, credits, duplicate or unrelated usage");
            Check(!Allowance.UsageMenu(true,"> /usage\n/usage-credits Configure usage"),"no credits");
            Check(Allowance.UsageMenu(true,"> /usage\n/usage    Show session cost, plan usage, and activity stats"),"Claude command");
            Check(!Allowance.UsageMenu(false,"Dispatch a new agent\n❯ /usage"),"no guess");
            Check(Allowance.UsageMenu(false,"❯ /usage     View usage\n│ ❯ /usage  │"),"Grok command");
            Check(Allowance.Ready(false,"│+ New Agent    Enable Worktree\n│ >       │"),"Grok dashboard");
            Check(Allowance.UsageMenu(false,"> /usage View usage\n│ > /usage    │"),"Grok Build command");
            Check(!Allowance.UsageMenu(false,"> /usage View usage\n│ > /usage manage    │"),"prevent other command");
            Check(Allowance.ShowSelected("❯ show   View usage\n  manage   Manage billing\n│ ❯ /usage  │"),"Grok show");
            Check(!Allowance.ShowSelected("  show   View usage\n❯ manage   Manage billing\n│ ❯ /usage  │"),"never manage");
            Check(!Allowance.Ready(false,"I trust this folder\n+ New Agent\nDispatch a new agent"),"trust gate");
            Console.WriteLine("CLI allowance fixtures passed");
        }
    }
}
