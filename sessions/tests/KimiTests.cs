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
                    " model="+rows.Count(x=>x.Model!="")+" context="+rows.Count(x=>x.Detail.Contains("文脈")));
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
            Check(Kimi.Parse(vt.Text).Single().Remaining==50,"terminal");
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
                File.WriteAllText(Path.Combine(cli,"state.json"),"{\"title\":\"synthetic\",\"archived\":true}");
                Check(Kimi.ScanAt(temp,temp).Count==1,"archived");
                Console.WriteLine("Kimi fixtures passed");
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp,true); }
        }
    }
}
