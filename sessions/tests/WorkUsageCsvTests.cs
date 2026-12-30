using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal static class WorkUsageCsvTests
    {
        static int tests;
        const string Gemini="Email,Overall usage,Active days,Days at limit,Gemini app,Gmail\r\n";
        const string Copilot="User name,Prompts submitted (any app),Copilot Chat (work) prompts submitted,Active Days,Last activity date (UTC)\r\n";
        static void Check(bool condition,string detail)
        {
            tests++;
            if(!condition)throw new Exception("Work usage CSV: "+detail);
        }
        static void Reject(Action action,string why)
        {
            try{action();}
            catch(FormatException e){
                Check(e.Message.Length>0 && !e.Message.Contains("private") && !e.Message.Contains("@"),why+" redacted");
                return;
            }
            throw new Exception("Expected invalid CSV: "+why);
        }
        static void Bad(string contents,bool copilot,string why){Reject(()=>WorkUsageCsv.Parse(contents,copilot),why);}
        static void Main()
        {
            var ms=WorkUsageCsv.Parse("\ufeff"+Copilot+"a@private.test,12,3,0,2025-01-07\r\nb@private.test,0,0,0,2023-01-02\r\n",true);
            Check(ms.Rows==2 && ms.Interactions==12 && ms.Active==1,"all app total is not added to app subtotals");
            Check(ms.Latest==new DateTime(2025,1,7) && ms.AsOf==null && ms.PeriodDays==null,"no guessed period");
            string graph="Report Refresh Date,User Principal Name,Display Name,Last Activity Date,Copilot Chat Last Activity Date,Report Period\n";
            ms=WorkUsageCsv.Parse(graph+"2025-01-28,opaque1,\"Private, \"\"Alex\"\"\nteam\",2024-03-13,2024-01-10,7\n2025-01-28,opaque2,Nobody,,,7",true);
            Check(ms.Rows==2 && ms.Active==null && ms.Interactions==null,"old Graph schema does not imply period activity");
            Check(ms.Latest==new DateTime(2024,3,13) && ms.PeriodDays==7 && ms.AsOf==new DateTime(2025,1,28),"ISO dates and report window");
            var codec=new JavaScriptSerializer();
            var saved=codec.Deserialize<WorkUsageSummary>(codec.Serialize(ms));
            Check(saved.Latest==ms.Latest && saved.AsOf==ms.AsOf && saved.AsOf.Value.Kind==DateTimeKind.Utc,
                "calendar days retained after saving and loading");
            ms=WorkUsageCsv.Parse("User Principal Name,Prompts submitted for all apps,Active usage days for all apps,Report Period\nid1,100,4,D28\nid2,7,2,D28",true);
            Check(ms.Rows==2 && ms.Active==2 && ms.Interactions==107 && ms.PeriodDays==28,"Graph v1 all app columns");
            ms=WorkUsageCsv.Parse("ユーザー名,送信されたプロンプト（任意のアプリ）,アクティブな日数,レポート更新日,レポート期間\n私,8,2,2025/1/2,7日",true);
            Check(ms.Active==1 && ms.Interactions==8 && ms.AsOf==new DateTime(2025,1,2),"Japanese Microsoft report");
            ms=WorkUsageCsv.Parse("Username,送信されたプロンプト,最後のアクティビティ日 (UTC)\nA,0,2025-01-02",true);
            Check(ms.Active==0 && ms.Interactions==0 && ms.Latest.HasValue,"zero period prompts despite last activity");
            ms=WorkUsageCsv.Parse("Username,Prompts submitted,Active days\nA,,2\nB,0,0",true);
            Check(ms.Active==1 && ms.Interactions==null,"active days available without prompt total");
            ms=WorkUsageCsv.Parse("Username,Prompts submitted,Active days\nA,5,1\nB,,",true);
            Check(ms.Active==null && ms.Interactions==null && ms.Rows==2,"incomplete totals remain unknown");
            ms=WorkUsageCsv.Parse("Username,Prompts submitted\nA,2147483647\nB,2147483647",true);
            Check(ms.Interactions==4294967294L,"64-bit total");
            var g=WorkUsageCsv.Parse(Gemini+"first@private.test,High,20,0,Low,None\r\nsecond@private.test,No usage,0,0,No usage,None",false);
            Check(g.Rows==2 && g.Active==1 && g.Interactions==null && !g.PeriodDays.HasValue,"no guessing counts from tiers or apps");
            g=WorkUsageCsv.Parse("メールアドレス,全体的な使用状況,アクティブな日数,Gemini アプリ\n1,高,1,低\n2,中,1,中\n3,低,1,低\n4,使用なし,0,使用なし",false);
            Check(g.Rows==4 && g.Active==3 && g.Interactions==null,"Japanese Google report");
            g=WorkUsageCsv.Parse("User,Email address,Active days,Gemini app\nAlex,a,1,High\nAlex,b,0,No usage",false);
            Check(g.Active==1 && g.Rows==2,"distinct email despite same display name");
            g=WorkUsageCsv.Parse("Email,Total Gemini interactions,Gmail,Gemini app\n\"=private()\",7,4,3\nb@private.test,2,0,2",false);
            Check(g.Active==2 && g.Interactions==9,"overall counts only");
            string json=new JavaScriptSerializer().Serialize(g);
            Check(!json.Contains("private") && !json.Contains("Gmail") && !json.Contains("@"),"no text, identity or formula in aggregate");
            Check(typeof(WorkUsageSummary).GetProperties().All(p=>p.PropertyType.IsValueType),"output values only");
            Bad(Gemini+"a,High,1,1,High,Low",true,"wrong provider");
            Bad(Copilot+"a,1,1,1,2025-01-02",false,"wrong provider");
            Bad("Email,Active days\na,1",false,"ambiguous non-Gemini CSV");
            Bad("Email,Total interactions\na,1",false,"unattributed interaction count");
            Bad("User Principal Name,Last Activity Date\na,2025-01-01",true,"unrelated Microsoft 365 report");
            Bad("Display Name,Prompts submitted\nN,1",true,"no stable identifier");
            Bad("Username,Prompts submitted\n,0",true,"blank identity");
            Bad("Username,Prompts submitted\n-,-",true,"missing identity");
            Bad("Username,Prompts submitted\n A ,5\na,5",true,"duplicate Microsoft rows");
            Bad("Email,Overall usage\nａ,High\na,Low",false,"duplicate normalized Google rows");
            Bad("Email,Overall usage\nprivate@example.test,private",false,"unknown tier");
            Bad("Email,Overall usage,Active days\na,High,0",false,"conflicting active days");
            Bad("Email,Overall usage,Total Gemini interactions\na,None,1",false,"conflicting totals");
            Bad("Email,Overall usage,Active Days,Report Period\na,High,8,D7",false,"active days exceed window");
            Bad("Username,Prompts submitted,Report Period\na,1,7\nb,2,28",true,"mixed report periods");
            Bad("Username,Prompts submitted,Report Refresh Date\na,1,2024-01-01\nb,2,2024-02-01",true,"mixed refresh dates");
            Bad("Username,Prompts submitted,Report Period\na,1,7\nb,2,",true,"missing period on one row");
            Bad("Username,Prompts submitted,Last activity date (UTC)\na,0,01/02/03",true,"ambiguous date");
            foreach(string value in new[]{"-1","1.1","private","=SUM()","1e3","2147483648","1　2"})
                Bad("Username,Prompts submitted\na,"+value,true,"invalid count");
            foreach(string value in new[]{"","\ufeff","\n","\0","Username,Prompts submitted\n","Username,Active days,Active Days\nA,1,1",
                "Username,Prompts submitted,Prompts submitted (any app)\na,1,1","Username,Prompts submitted\na,1,2",
                "Username,Prompts submitted\na","Username,Prompts submitted\n\"a,3","Username,Prompts submitted\na\"b,3",
                "Username,Prompts submitted\n\"a\"b,3",new string('x',1048577),new string('あ',350000)})
                Bad(value,true,"invalid CSV");
            Reject(()=>WorkUsageCsv.Read(@"\\server\private\usage.csv",true),"network path");
            Reject(()=>WorkUsageCsv.Read(@"C:\private.csv:hidden.csv",true),"alternate stream");
            Reject(()=>WorkUsageCsv.Read(@"C:\private.xls",true),"wrong extension");
            string path=Path.Combine(Path.GetTempPath(),"private-"+Guid.NewGuid().ToString("N")+".csv");
            try{
                File.WriteAllText(path,"User name,Prompts submitted\nprivate,12",new UTF8Encoding(true));
                var before=File.ReadAllBytes(path);
                Check(WorkUsageCsv.Read(path,true).Interactions==12,"local UTF-8 BOM file");
                Check(File.ReadAllBytes(path).SequenceEqual(before),"source unchanged");
                using(var locked=File.Open(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite))
                    Reject(()=>WorkUsageCsv.Read(path,true),"concurrent writer");
                File.WriteAllBytes(path,new byte[]{0xff,0xfe,0x61,0x00});
                Reject(()=>WorkUsageCsv.Read(path,true),"invalid UTF-8");
                File.WriteAllBytes(path,new byte[1048577]);
                Reject(()=>WorkUsageCsv.Read(path,true),"oversize");
            }finally{if(File.Exists(path))File.Delete(path);}
            Console.WriteLine("Work usage CSV: "+tests+" offline checks passed.");
        }
    }
}
