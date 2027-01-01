using System;
using System.IO;
using System.Text;

namespace UsageSessions
{
    internal static class CodexPlanTests
    {
        static readonly DateTime Now=new DateTime(2026,12,28,10,0,0,DateTimeKind.Utc);
        static string Example(string plan,DateTime time)
        {
            return "{\"timestamp\":\""+time.ToString("o")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":{\"plan_type\":\""+plan+"\"}}}";
        }
        static void Expect(string name,string label,DateTime stamp,params string[] lines)
        {
            using (var stream=new MemoryStream(Encoding.UTF8.GetBytes(String.Join("\n",lines))))
            {
                DateTime observed;
                string result=CodexPlan.Select(CodexPlan.Tail(stream),Now,out observed);
                if (result!=label || stamp!=observed) throw new Exception("Failed: "+name);
            }
        }
        public static void Main()
        {
            string sample=Example("plus",Now);
            DateTime missing=DateTime.MinValue;
            Expect("empty","",missing);
            Expect("date boundary","Plus",Now.AddDays(-7),Example("plus",Now.AddDays(-7)));
            Expect("future","",missing,Example("plus",Now.AddSeconds(1)));
            Expect("expired","",missing,Example("plus",Now.AddDays(-7).AddTicks(-1)));
            Expect("unknown","",missing,Example("other",Now));
            Expect("protocol unknown","",missing,Example("unknown",Now));
            Expect("invalid suffix","",missing,Example("pro extra",Now));
            Expect("closed protocol set","Pro Lite",Now,Example("prolite",Now));
            Expect("usage screen name","ChatGPT Pro 500",Now,Example("promax",Now));
            Expect("distinct tiers","",missing,Example("pro",Now),Example("promax",Now.AddSeconds(-1)));
            Expect("opaque code","ent26",Now,Example("ent26",Now));
            Expect("conflicting values","",missing,sample,Example("pro",Now.AddHours(-1)));
            Expect("unknown alongside known","",missing,Example("other",Now),sample);
            Expect("no pricing inferred","Free",Now,Example("free",Now));
            Expect("most recent","Plus",Now,sample,Example("PLUS",Now.AddHours(-2)),Example("pro",Now.AddDays(-8)));
            Expect("offset","Plus",Now,sample.Replace(Now.ToString("o"),"2026-12-28T19:00:00+09:00"));
            Expect("wrong shape","",missing,sample.Replace("event_msg","response_item"),
                sample.Replace("token_count","other"),sample.Replace("rate_limits","other"),
                "{\"type\":\"other\",\"payload\":"+sample+"}",sample.Replace(Now.ToString("o"),"invalid"));
            Expect("incomplete end record","Plus",Now,sample,sample.Substring(0,sample.Length-4));
            Expect("bounded read","Plus",Now,Example("team",Now),new string('x',65536),sample);
            Console.WriteLine("Codex plan fixtures passed");
        }
    }
}
