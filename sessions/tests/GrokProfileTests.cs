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
            Check(GrokProfile.Parse(sample.Replace("T00:00:00Z","T09:00:00+09:00"),now,out status).Single().ResetUtc==now.AddDays(1),"offset converted to UTC");
            Check(GrokProfile.Parse(sample.Replace("T00:00:00Z","T00:00:00.999999999-03:30"),now,out status).Single().ResetUtc==
                now.AddDays(1).AddMinutes(210).AddTicks(9999999),"negative offset, preserve time to framework precision");
            for(int cycle=0;cycle<2;cycle++)for(int slot=1;slot<=10;slot++){
                int used=slot+cycle*10;
                DateTime when=now.AddHours(9+slot).AddMinutes(cycle);
                string data=sample.Replace("weekly","daily").Replace("42.5",used.ToString())
                    .Replace("2030-01-02T00:00:00Z",when.ToString("yyyy-MM-dd'T'HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture)+"+09:00");
                var row=GrokProfile.Parse(data,now,out status).Single();
                Check(row.Label=="日間" && row.ResetUtc==when.AddHours(-9) && row.Remaining==100-used,"per-slot refresh");
            }
            q=GrokProfile.Parse("{\"status\":\"ok\",\"period\":null,\"usedPercent\":0,\"resetsAt\":null}",now,out status).Single();
            Check(q.Label=="契約枠" && q.Remaining==100 && q.ResetUtc==DateTime.MinValue,"never assume weekly");
            foreach(var code in new[]{"managedByTeam","apiKey","noBillingData","selfMetered","modelEndpoint","error"})
                Check(!GrokProfile.Parse(sample.Replace("\"ok\"","\""+code+"\""),now,out status).Any(),code);
            foreach(var bad in new[]{"{}","garbage","{\"session\":{\"costUsdTicks\":100}}",
                sample.Replace("weekly","unknown"),sample.Replace("T00:00:00Z",""),sample.Replace("Z\"","\""),
                sample.Replace("Z\"","+48:00\""),sample.Replace("Z\"",".1111111111Z\""),sample.Replace("Z\"","+09\""),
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
