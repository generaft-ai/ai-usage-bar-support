using System;
using System.Linq;
namespace UsageSessions
{
    internal static class SakanaTests
    {
        static void Check(bool ok) { if(!ok)throw new Exception("Sakana check failed"); }
        static void Main(string[] args)
        {
            Check(Sakana.Billing(Sakana.Page));
            foreach(var url in new[]{"https://console.sakana.ai.example/billing","http://console.sakana.ai/billing","https://console.sakana.ai/overview","https://console.sakana.ai/api-keys","https://console.sakana.ai@invalid.test/billing","https://console.sakana.ai:8080/billing"})
                Check(!Sakana.Billing(url));
            var now=DateTime.UtcNow;
            var q=Sakana.Parse(new[]{"週間: 100% 使用中","5時間: 0% 使用中"},now);
            Check(q.Count==2 && q[0].Label=="5時間" && q[0].Remaining==100 && q[1].Remaining==0);
            Check(Sakana.Parse(new[]{"Weekly: 30% used","5 hours: 99.2% used"},now).Last().Remaining==70);
            foreach(var v in new[]{"週間: 0% 使用中","5時間: 101% 使用中","5時間: 10% 残り","5時間: 90%","5時間: -1% 使用中","購入 5時間: 10% 使用中"})
                Check(Sakana.Parse(new[]{v,"週間: 10% 使用中"},now).Count==0);
            Console.WriteLine("Sakana origin, identity and quota checks passed.");
            if(args.Contains("--live"))
            {
                string status;
                var results=Sakana.Probe(out status);
                Console.WriteLine(status);
                foreach(var item in results)Console.WriteLine(item.Label+" "+item.Percent);
            }
        }
    }
}
