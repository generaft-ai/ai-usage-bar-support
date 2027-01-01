using System;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace UsageSessions
{
    internal static class SakanaUsageTests
    {
        static readonly DateTime Now=new DateTime(2026,11,20,9,0,0,DateTimeKind.Utc);
        static void Check(bool ok,string scenario)
        {
            if(!ok)throw new Exception("Sakana usage check failed: "+scenario);
        }
        static void Reject(string json,string scenario)
        {
            string status;
            Check(SakanaUsage.Parse(json,Now,out status).Count==0,scenario);
            Check(!String.IsNullOrEmpty(status) && !status.Contains("PRIVATE"),"safe error status");
            Check(!SakanaUsage.BalanceOnly(status),"missing data is not a valid balance");
        }
        static void Main()
        {
            // Offline tests only. No credentials are read or sent.
            string status;
            Check(SakanaUsage.Endpoint=="https://api.sakana.ai/v1/usage","fixed origin");
            foreach(string invalid in new[]{null,"","abc","PRIVATE bad value","PRIVATE\r\nHeader: value",new string('A',4097)})
                Check(SakanaUsage.Fetch(invalid,out status).Count==0 && !status.Contains("PRIVATE"),"invalid key");

            Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");
            var items=SakanaUsage.Parse(@"{
                ""billing_mode"": ""subscription"", ""plan"": null, ""window_seconds"": 18000,
                ""weekly_usage"": {""usage_percent"": 13.25, ""reset_at"": ""2026-11-23T00:00:00Z""},
                ""window_usage"": {""usage_percent"": 10.125, ""reset_at"": ""2026-11-20T19:43:32.123456789+09:00""},
                ""pay_as_you_go"": {""available_amount_micro_usd"": 12340001},
                ""extra"": {""message"": ""PRIVATE ,} \""}{""}
            }",Now,out status);
            Check(items.Count==2 && items.All(q=>q.Provider=="Sakana" && q.Utc==Now && q.Fresh(Now) &&
                q.Detail.StartsWith("Sakana API",StringComparison.Ordinal) && !q.Detail.Contains("PRIVATE") &&
                !q.Detail.Contains("$")),"two plan windows");
            Check(items[0].Label=="5時間" && items[0].Remaining==89.875 &&
                items[0].ResetUtc==Now.AddHours(1).AddMinutes(43).AddSeconds(32).AddTicks(1234567) &&
                items[0].ResetUtc.Kind==DateTimeKind.Utc,"short window and offset");
            Check(items[1].Label=="週間" && items[1].Remaining==86.75 &&
                items[1].ResetUtc==Now.Date.AddDays(3),"weekly and UTC");
            Check(!status.Contains("PRIVATE") && status.Contains("$12.340001"),"local balance");
            Check(items.All(q=>q.LocalPlan==""),"null plan keeps limits");
            const string payload="{\"plan\":\"max\",\"window_usage\":{\"usage_percent\":0,\"reset_at\":null}}";
            foreach(string label in new[]{"Max","Pro","Standard"})
                Check(SakanaUsage.Parse(payload.Replace("max",label.ToLowerInvariant()),Now,out status).Single().LocalPlan==label,
                    "canonical API plan");
            foreach(string v in new[]{"null","123","\"PRIVATE\"","{\"name\":\"Pro\"}","\"Pro + $99\"","\"pro\",\"plan\":\"max\""})
                Check(SakanaUsage.Parse(payload.Replace("\"max\"",v),Now,out status).Single().LocalPlan=="",
                    "unknown plan does not discard limits");
            Check(AccountData.Local("Sakana",Activity.Period(DateTime.Now),new ReceiptCache()).Plan=="","profile cannot update main plan");
            items=SakanaUsage.Parse(@"{""window_usage"":{""usage_percent"":0,""reset_at"":null},
                ""weekly_usage"":{""usage_percent"":100}}",Now,out status);
            Check(items.Count==2 && items[0].Remaining==100 && items[1].Remaining==0 &&
                items.All(q=>q.ResetUtc==DateTime.MinValue),"limits and optional resets");
            items=SakanaUsage.Parse(@"{""window_usage"":{""usage_percent"":1e1},""weekly_usage"":null}",Now,out status);
            Check(items.Count==1 && items[0].Label=="5時間" && items[0].Remaining==90,"single window");
            items=SakanaUsage.Parse(@"{""window_seconds"":7200,""window_usage"":{""usage_percent"":10},
                ""weekly_usage"":{""usage_percent"":80}}",Now,out status);
            Check(items.Count==1 && items[0].Label=="週間","unknown window duration");
            items=SakanaUsage.Parse(@"{""window_usage"":{""usage_percent"":20,""reset_at"":""2026-11-20T09:00:00Z""},
                ""weekly_usage"":{""usage_percent"":35}}",Now,out status);
            Check(items.Count==1 && items[0].Remaining==65,"drop expired window only");
            items=SakanaUsage.Parse(@"{""billing_mode"":""payasyougo"",
                ""pay_as_you_go"":{""available_amount_micro_usd"":1250000}}",Now,out status);
            Check(items.Count==0 && status.Contains("$1.25") && SakanaUsage.BalanceOnly(status),"no percent for prepaid USD");
            items=SakanaUsage.Parse(@"{""pay_as_you_go"":{""available_amount_micro_usd"":0}}",Now,out status);
            Check(items.Count==0 && SakanaUsage.BalanceOnly(status),"confirmed zero balance");
            items=SakanaUsage.Parse(@"{""window_usage"":{""usage_percent"":0,""reset_at"":null},
                ""weekly_usage"":{""usage_percent"":0,""reset_at"":""2026-11-23T00:00:00Z""}}",Now,out status);
            Check(items.Count==2 && items[0].ResetUtc==DateTime.MinValue && items[1].ResetUtc==Now.Date.AddDays(3) &&
                items.All(q=>q.Remaining==100) && !SakanaUsage.BalanceOnly(status),"independent resets on two full meters");

            Check(items[0].SakanaAwaitingStart && !items[1].SakanaAwaitingStart &&
                TeamGrid.ResetStamp(items[0])=="初回利用で開始","idle 5h, independently scheduled week");
            var copy=new PersonalReading{Slot=2,Provider="Sakana",Kind="login",Quotas=items}.At(Now);
            Check(copy.Quotas[0].SakanaAwaitingStart,"per-account copy preserves idle window");
            foreach(var json in new[]{@"{""window_usage"":{""usage_percent"":0}}",
                @"{""window_usage"":{""usage_percent"":0.001,""reset_at"":null}}",
                @"{""weekly_usage"":{""usage_percent"":0,""reset_at"":null}}"}){
                var unknown=SakanaUsage.Parse(json,Now,out status).Single();
                Check(!unknown.SakanaAwaitingStart && TeamGrid.ResetStamp(unknown)=="未提供","do not invent an idle window");
            }
            const string active=@"{""window_seconds"":18000,
                ""window_usage"":{""usage_percent"":0.00012,""reset_at"":""2026-11-20T14:00:42Z""},
                ""weekly_usage"":{""usage_percent"":0.00005,""reset_at"":""2026-11-23T00:00:00Z""}}";
            var until=Now.AddHours(5).AddSeconds(42);
            foreach(var at in new[]{Now.AddMinutes(1),Now.AddMinutes(2),until.AddSeconds(-1)}){
                var both=SakanaUsage.Parse(active,at,out status);
                Check(both.Count==2 && both[0].ResetUtc==until && both[0].Utc==at && both[1].ResetUtc==Now.Date.AddDays(3),
                    "subsequent polls do not move either reset");
                Check(!both[0].SakanaAwaitingStart && both[0].Percent=="100%" && both[0].DisplayPercent(false)==">99.9%" && both[0].DisplayPercent(true)=="<0.1%",
                    "a small amount is not zero");
                Check(!both[0].Fresh(until) && both[1].Fresh(until),"independent expiration");
            }
            Check(SakanaUsage.Parse(active,until,out status).Single().Label=="週間","expired short window disappears");
            var idle=SakanaUsage.Parse(@"{""window_usage"":{""usage_percent"":0,""reset_at"":null}}",until,out status).Single();
            Check(idle.SakanaAwaitingStart && idle.Percent=="100%" && idle.DisplayPercent(true)=="0%","idle again");
            var again=SakanaUsage.Parse(@"{""window_usage"":{""usage_percent"":0,""reset_at"":""2026-11-20T20:10:15Z""}}",
                until.AddHours(1),out status).Single();
            Check(!again.SakanaAwaitingStart && again.ResetUtc==Now.Date.AddHours(20).AddMinutes(10).AddSeconds(15),
                "official time wins even when usage rounds to zero");

            foreach(string value in new[]{"null","-1","101","true","\"30\"","[]","{}","1e999","NaN","Infinity"})
                Reject("{\"window_usage\":{\"usage_percent\":"+value+"}}","non-percentage");
            foreach(string reset in new[]{"PRIVATE","2026-11-21","2026-11-21T00:00:00","2026-11-31T00:00:00Z","0001-01-01T00:00:00Z"})
                Reject("{\"weekly_usage\":{\"usage_percent\":1,\"reset_at\":\""+reset+"\"}}","invalid timestamp");
            foreach(string json in new[]{null,"","{}","[]","{","not json","{\"weekly_usage\":null}",
                "{\"weekly_usage\":{}}","{\"window_usage\":true}","{\"usage_percent\":30}",
                "{\"weekly_usage\":{\"usage_percent\":5,\"usage_percent\":20}}",
                "{\"weekly_usage\":{\"usage_percent\":5}} {}",
                "{\"weekly_usage\":{\"usage_percent\":5,}}",
                "{\"weekly_usage\":{\"usage_percent\":5},}",
                "{\"window_usage\":{\"usage_percent\":5},\"window_usage\":null}",
                "{\"error\":\"PRIVATE\",\"weekly_usage\":{\"usage_percent\":5}}",
                "{\"weekly_usage\":{\"usage_percent\":5},\"window_usage\":{\"usage_percent\":false}}",
                "{\"weekly_usage\":{\"usage_percent\":5},\"extra\":\""+new string('あ',11000)+"\"}",
                "{\"weekly_usage\":{\"usage_percent\":5},\"extra\":\""+new string('x',33000)+"\"}"})
                Reject(json,"invalid or missing data");
            Console.WriteLine("Sakana API quota and local balance checks passed.");
        }
    }
}
