using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Globalization;
using Map = System.Collections.Generic.Dictionary<string,object>;
namespace UsageSessions
{
    // Optional Claude Code statusLine command. Persist only percentage and reset time.
    internal static class ClaudeLine
    {
        public static int Main()
        {
            try
            {
                Console.InputEncoding=new UTF8Encoding(false);
                var buf=new char[1048577];
                int n=Console.In.ReadBlock(buf,0,buf.Length);
                if(n>=buf.Length) return 1;
                var d=Feeds.Get(Feeds.Parse(new string(buf,0,n)),"rate_limits") as Map;
                var tags=new List<string>();
                var quotas=new List<object>();
                foreach(string key in new[]{"five_hour","seven_day","spend_limit"})
                {
                    var q=Feeds.Get(d,key) as Map;
                    if(q==null || Feeds.Get(q,"used_percentage")==null) continue;
                    double left=100-Feeds.Number(Feeds.Get(q,"used_percentage"));
                    if(left<0 || left>100) continue;
                    string label=key=="five_hour" ? "5時間" : key=="seven_day" ? "7日" : "支出枠";
                    string reset=null;
                    if(Feeds.Get(q,"resets_at")!=null)
                    {
                        var next=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(Feeds.Number(Feeds.Get(q,"resets_at")));
                        if (next<=DateTime.UtcNow) continue;
                        reset=next.ToString("o");
                    }
                    quotas.Add(new {label=label,remaining=left,resetAt=reset});
                    tags.Add((key=="five_hour"?"5h":key=="seven_day"?"7d":"spend")+" "+left.ToString("0.#",CultureInfo.InvariantCulture)+"%");
                }
                if(quotas.Count>0)
                    Feeds.Save("claude-status",new {provider="Claude Code",updatedAt=DateTime.UtcNow.ToString("o"),quotas=quotas});
                Console.WriteLine(tags.Count>0 ? "Remaining  "+String.Join("  |  ",tags) : "Claude Code");
                return 0;
            }
            catch { return 1; }
        }
    }
}
