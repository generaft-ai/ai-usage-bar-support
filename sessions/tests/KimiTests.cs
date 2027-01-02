using System;
using System.IO;
using System.Linq;
using System.Text;
namespace UsageSessions
{
    internal static class KimiTests
    {
        static void Check(bool pass,string label) { if (!pass) throw new Exception(label); }
        public static void Main(string[] args)
        {
            if (args.Contains("--local-counts"))
            {
                var rows=Kimi.Scan();
                Console.WriteLine("Sessions="+rows.Count+" titled="+rows.Count(x=>!x.Title.Contains(" · "))+
                    " model="+rows.Count(x=>x.Model!="")+" context="+rows.Count(x=>x.Detail.Contains("文脈"))+
                    " effort="+rows.Count(x=>x.Effort!="")+" selected="+rows.Count(x=>Row.FromSetting(x.EffortSource)));
                foreach(var g in rows.GroupBy(x=>x.State))Console.WriteLine(g.Key+"="+g.Count());
                return;
            }
            if (args.Contains("--live-usage"))
            {
                string status;
                var quotas=Kimi.Probe(out status);
                Console.WriteLine("Windows="+quotas.Count+" "+status);
                foreach(var q in quotas) Console.WriteLine(q.Label+" "+q.Percent);
                return;
            }
            const string header="Welcome to Kimi Code!\nSession: test\nModel: test\n│ >   │";
            const string command="│ > /usage   │\n→ /usage   Show session tokens + context window + plan quotas";
            Check(Kimi.Ready(header) && !Kimi.Ready(header+"\nTrust this project?") &&
                !Kimi.Ready(header+"\nRun /login or /provider to get started."),"welcome");
            Check(Kimi.UsageMenu(command) && Kimi.UsageMenu(command.Replace("→ /usage","│   → usage")) &&
                !Kimi.UsageMenu(command.Replace("quotas","other")) &&
                !Kimi.UsageMenu(command.Replace("> /usage","> /usage other")),"guard");
            Check(Kimi.Parse("Plan usage\n5h limit  ████░░░░░  41% used\nWeekly limit  ░░░░  0% used\nMonthly limit ██ 101% used").Count==2,"English");
            Check(Kimi.Parse("套餐用量\n每月限额  ██████  已用 70%").Single().Remaining==30,"Chinese");
            Check(!Kimi.Parse("Context window  50% used").Any(),"context");
            Check(!Kimi.Parse("Plan usage\n5h limit  ████  41% left\nMonthly limit ██ -2% used").Any(),"ambiguous or negative");
            var vt=new QuotaScreen();
            vt.Feed("\x1b[1mPlan usage\x1b[0m\r\n  5h limit  ██████████░░░░░░░░░░  50% used  resets in 2h 5m\r\n");
            var expected=Kimi.Parse(vt.Text).Single();
            Check(expected.Remaining==50 && expected.ResetUtc==expected.Utc.AddMinutes(125),"terminal countdown");
            DateTime now=new DateTime(2026,12,31,23,5,1,DateTimeKind.Utc);
            var intervals=Kimi.Parse("Plan usage\n5h limit ██ 60% used (resets in 2h 5m)\n"+
                "Weekly limit █░ 1% used\n│ resets in 3 days 1 hour 1 minute 5 seconds │\n"+
                "Monthly limit ░░ 0% used  resets at 2027-01-20T08:10:00+09:00",now);
            Check(intervals.Select(q=>q.ResetUtc).SequenceEqual(new[]{now.AddMinutes(125),now.AddDays(3).AddSeconds(3665),
                new DateTime(2027,1,19,23,10,0,DateTimeKind.Utc)}),"three periods including wrap and UTC offset");
            Check(Kimi.Parse("套餐用量\n每周限额 ██ 已用 54% 1天2小时4分钟后重置",now).Single().ResetUtc==
                now.AddDays(1).AddMinutes(124),"Chinese countdown");
            var sparse=Kimi.Parse("Plan usage\n5h limit █░ 41% used\nWeekly limit ██ 92% used  resets in 1d",now);
            Check(sparse[0].ResetUtc==DateTime.MinValue && sparse[1].ResetUtc==now.AddDays(1),"never steal next reset");
            foreach(string suffix in new[]{"","resets in 0m","resets in 1h 79m","2h","resets in -1h","resets in 7h",
                "resets at 2027-01-01T01:10:00","resets at 2026-12-31T23:05:00Z","resets in 1h 50m unrelated text"})
                Check(Kimi.Parse("Plan usage\n5h limit ██ 10% used "+suffix,now).Single().ResetUtc==DateTime.MinValue,
                    "no guess for "+suffix);
            var temp=Path.Combine(Environment.CurrentDirectory,"synthetic-kimi-"+Guid.NewGuid().ToString("N"));
            try
            {
                var desktop=Path.Combine(temp,"kimi-agent");
                var cli=Path.Combine(temp,"sessions","project","abc12345");
                Directory.CreateDirectory(desktop);
                Directory.CreateDirectory(cli);
                var key="test:private:"+Guid.NewGuid();
                File.WriteAllText(Path.Combine(desktop,"conversation-statuses.json"),"{\""+key+"\":\"completed\"}");
                File.WriteAllText(Path.Combine(desktop,"conversation-context-usage.json"),"{\""+key+"\":{\"model\":\"example\",\"maxContextTokens\":500,\"remainingContextTokens\":55}}");
                File.WriteAllText(Path.Combine(cli,"state.json"),"{\"title\":\"synthetic\",\"lastPrompt\":\"private\"}");
                var found=Kimi.ScanAt(temp,temp);
                Check(found.Count==2 && found.All(x=>!x.Title.Contains("private") && !x.Id.Contains("private")) &&
                    found.Any(x=>x.State=="完了" && x.Detail.Contains("55 / 500")),"sessions");
                Func<Row> desktopRow=()=>Kimi.ScanAt(temp,temp).Single(x=>x.Id.StartsWith("desktop:"));
                string usage=Path.Combine(desktop,"conversation-context-usage.json");
                string choices=Path.Combine(desktop,"conversation-kimi-work-models.json");
                string choice="{\""+key+"\":{\"modelKey\":\"k3d2-flash\",\"thinkingLevel\":\"high\"}}";
                File.WriteAllText(Path.Combine(desktop,"conversation-models.json"),"{\""+key+"\":\"agent\"}");
                File.WriteAllText(choices,choice);
                Check(desktopRow().Model=="example" && desktopRow().Effort=="","do not mix selected and recorded models");
                File.WriteAllText(usage,choice.Replace("modelKey","model").Replace("high","low"));
                var response=desktopRow();
                Check(response.Model=="k3d2-flash" && response.Effort=="low" && !Row.FromSetting(response.EffortSource),"recorded level wins");
                File.WriteAllText(usage,"{}");
                var selected=desktopRow();
                Check(selected.Model=="k3d2-flash" && selected.Effort=="high" && Row.FromSetting(selected.ModelSource) &&
                    Row.FromSetting(selected.EffortSource),"explicit per-conversation choice, not agent mode");
                File.WriteAllText(choices,choice.Replace("\"modelKey\"","\"pendingRuntime\":true,\"modelKey\""));
                Check(desktopRow().Model=="" && desktopRow().Effort=="","ignore pending selection");
                Func<Row> cliRow=()=>Kimi.ScanAt(temp,temp).Single(x=>x.Id.StartsWith("cli:"));
                string state=Path.Combine(cli,"state.json");
                long ms=(long)(DateTime.UtcNow-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds;
                string last="{\"title\":\"example\",\"lastTurnReason\":\"completed\",\"updatedAt\":"+(ms-5000)+"}";
                File.WriteAllText(state,last);
                Check(cliRow().State=="完了","Kimi Code last turn");
                File.WriteAllText(state,last.Replace("completed","failed"));
                Check(cliRow().State=="要確認","failure");
                File.WriteAllText(state,last.Replace("{","{\"status\":\"idle\","));
                Check(cliRow().State=="待機","explicit status takes priority");
                File.WriteAllText(state,last);
                string wire=Path.Combine(Directory.CreateDirectory(Path.Combine(cli,"agents","main")).FullName,"wire.jsonl");
                string prompt="{\"agentId\":\"main\",\"type\":\"turn.prompt\",\"time\":"+ms+",\"input\":\"PRIVATE\"}\n";
                File.WriteAllText(wire,new string('x',70000)+"\n"+prompt+"{");
                var active=cliRow();
                Check(active.State=="作業中" && !(active.Title+active.Detail).Contains("PRIVATE"),"recent main prompt, bounded tail");
                File.WriteAllText(wire,prompt.Replace("main","sub"));
                Check(cliRow().State=="完了","ignore other agents");
                File.WriteAllText(wire,prompt.Replace(ms.ToString(),(ms-7000).ToString()));
                Check(cliRow().State=="完了","ignore old prompts");
                File.WriteAllText(wire,prompt.Replace("turn.prompt","context.append_loop_event").Replace("\"input\"","\"event\":{\"type\":\"tool.call\"},\"input\""));
                Check(cliRow().State=="作業中","recent tool activity");
                File.AppendAllText(wire,"{\"agentId\":\"main\",\"type\":\"prompt.completed\",\"reason\":\"completed\",\"time\":"+ms+"}\n");
                Check(cliRow().State=="完了","end supersedes tool activity");
                string step="{\"agentId\":\"main\",\"type\":\"context.append_loop_event\",\"time\":"+ms+
                    ",\"event\":{\"type\":\"step.end\",\"model\":\"k3.2-flash\",\"requestId\":\"final\",\"thinkingEffort\":\"high\"}}\n";
                string end="{\"agentId\":\"main\",\"type\":\"turn.ended\",\"time\":"+ms+
                    ",\"requestId\":\"final\",\"reason\":\"completed\",\"replyModel\":{\"model\":\"k3.2-flash\"}}\n";
                string history=prompt+step+step.Replace("final","other").Replace("high","low")+end;
                File.WriteAllText(wire,history.Replace(ms.ToString(),(ms-7200000).ToString()));
                File.SetLastWriteTimeUtc(wire,DateTime.UtcNow.AddHours(-2));
                var actual=cliRow();
                Check(actual.Model=="k3.2-flash" && actual.Effort=="high" && actual.State=="完了" && !Row.FromSetting(actual.EffortSource),
                    "historical reply paired with exact request, stale status ignored");
                Check(cliRow().Effort=="high","cached metadata");
                File.AppendAllText(wire,prompt);
                Check(cliRow().Model=="" && cliRow().Effort=="","next prompt does not inherit previous response");
                File.WriteAllText(wire,prompt+step+end.Replace("final","unmatched"));
                Check(cliRow().Model=="k3.2-flash" && cliRow().Effort=="","mismatched request");
                File.WriteAllText(wire,prompt+step+end.Replace("k3.2-flash","other-model"));
                Check(cliRow().Model=="other-model" && cliRow().Effort=="","mismatched model");
                File.WriteAllText(wire,prompt+step.Replace("high","PRIVATE")+end);
                Check(cliRow().Effort=="","never use reasoning text as a setting");
                File.WriteAllText(wire,prompt+step.Replace("main","sub")+end);
                Check(cliRow().Effort=="","ignore subagent effort");
                File.WriteAllText(wire,prompt+step);
                Check(cliRow().Model=="k3.2-flash" && cliRow().Effort=="high","running turn last completed model step");
                File.WriteAllText(Path.Combine(cli,"state.json"),"{\"title\":\"synthetic\",\"archived\":true}");
                Check(Kimi.ScanAt(temp,temp).Count==1,"archived");
                Console.WriteLine("Kimi fixtures passed");
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp,true); }
        }
    }
}
