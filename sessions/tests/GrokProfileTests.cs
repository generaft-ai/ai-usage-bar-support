using System;
using System.Linq;
namespace UsageSessions
{
    static class GrokProfileTests
    {
        static int count;
        static void Check(bool ok,string label){if(!ok)throw new Exception(label);count++;}
        static void Main(){
            var now=new DateTime(2030,1,1,0,0,0,DateTimeKind.Utc);
            const string sample="{\"status\":\"ok\",\"period\":\"weekly\",\"usedPercent\":42.5,\"resetsAt\":\"2030-01-02T00:00:00Z\",\"partialFailure\":null}";
            string status;
            var q=GrokProfile.Parse(sample,now,out status).Single();
            Check(q.Provider=="Grok" && q.Label=="週間" && q.Remaining==57.5 && q.Utc==now && q.ResetUtc==now.AddDays(1),"weekly");
            q=GrokProfile.Parse(sample.Replace("weekly","monthly").Replace("42.5","100").Replace("00Z","00.500+00:00"),now,out status).Single();
            Check(q.Label=="月間" && q.Remaining==0 && q.ResetUtc==now.AddDays(1).AddMilliseconds(500),"monthly and exhausted");
            q=GrokProfile.Parse("{\"status\":\"ok\",\"period\":null,\"usedPercent\":0,\"resetsAt\":null}",now,out status).Single();
            Check(q.Label=="契約枠" && q.Remaining==100 && q.ResetUtc==DateTime.MinValue,"never assume weekly");
            foreach(var code in new[]{"managedByTeam","apiKey","noBillingData","selfMetered","modelEndpoint","error"})
                Check(!GrokProfile.Parse(sample.Replace("\"ok\"","\""+code+"\""),now,out status).Any(),code);
            foreach(var bad in new[]{"{}","garbage","{\"session\":{\"costUsdTicks\":100}}",
                sample.Replace("weekly","unknown"),sample.Replace("T00:00:00Z",""),sample.Replace("Z\"","\""),
                sample.Replace("2030-01-02","2030-01-01"),sample.Replace("null","\"payment\""),
                sample.Replace("42.5","null"),sample.Replace("42.5","101"),sample.Replace("42.5","-2"),sample.Replace("42.5","\"32\""),
                sample.Replace("usedPercent","remainingPercent"),sample.Replace("\"weekly\"","15")})
                Check(!GrokProfile.Parse(bad,now,out status).Any(),"reject partial or invalid output");
            const string report="{\"grok_home\":\"D:\\\\Profile 2\\\\.grok\"}";
            Check(GrokProfile.HomeMatches(report,@"d:\profile 2\.grok"),"separate Grok home");
            Check(!GrokProfile.HomeMatches(report,@"d:\profile 1\.grok"),"wrong home");
            Check(!GrokProfile.HomeMatches("{}",@"d:\profile 2\.grok"),"missing home");
            Check(!GrokProfile.HomeMatches(report,@"d:\profile 2\.grok2"),"similar path");
            Console.WriteLine("Grok profiles: {0} offline checks passed.",count);
        }
    }
}
