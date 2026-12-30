using System;
using System.Globalization;
using System.Text;

namespace UsageSessions
{
    internal static class OrgCopilotTests
    {
        static int checks;
        static readonly DateTime Now=new DateTime(2026,8,12,0,0,0,DateTimeKind.Utc);
        const string Header="Report Refresh Date,User Principal Name,Display Name,Last Activity Date,Copilot Chat Last Activity Date,Report Period,Prompts submitted for all apps,Active Usage Days for all apps,Prompts submitted for Copilot Chat (work)\r\n";
        const string Row="2026-08-10,ms@private.test,Name,2026-08-09,2026-08-08,28,13,4,9\r\n";

        static void Check(bool pass,string test)
        {
            if(!pass)throw new Exception("OrgCopilot: "+test);
            checks++;
        }

        static OrgReport Read(string body)
        {
            int gets=0;
            var result=OrgCopilot.Read(url=>{
                if(url!="https://graph.microsoft.com/v1.0/copilot/reports/getMicrosoft365CopilotUsageUserDetail(period='D28')" ||
                   ++gets!=1)throw new Exception("Unexpected destination or second request");
                return body;
            },Now);
            Check(gets==1,"one v1.0 report request");
            return result;
        }

        static void Reject(string body,string why)
        {
            try{Read(body);}
            catch(FormatException e){
                Check(!String.IsNullOrEmpty(e.Message) && !e.Message.Contains("@") &&
                    !e.Message.Contains("private") && e.InnerException==null,why);
                return;
            }
            throw new Exception("Expected failure: "+why);
        }

        static void Main()
        {
            var result=Read("\uFEFF"+Header+Row+
                "2026-08-10,Opaque2,\"Two, \"\"sample\"\"\nname\",2025-12-20,,D28,0,0,0\r\n"+
                "2026-08-10,Opaque3,Name,,,28,5,0,2");
            var s=result.Summary;
            Check(s.PeriodDays==28 && s.AsOf==new DateTime(2026,8,10) && s.AsOf.Value.Kind==DateTimeKind.Utc,"server date and period");
            Check(s.Latest==new DateTime(2026,8,9) && s.Latest.Value.Kind==DateTimeKind.Utc,"overall latest");
            Check(s.Rows==3 && s.Active==2 && s.Interactions==18,"aggregate excludes app subtotals");
            Check(result.Members.Count==3 && result.Members[0].Name=="ms@private.test" &&
                result.Members[0].Active==true && result.Members[0].Count==13,"member fields");
            Check(result.Members[1].Name=="Opaque2" && result.Members[1].Active==false &&
                result.Members[1].Latest==new DateTime(2025,12,20),"masked identifier, old date");
            Check(result.Members[2].Active==true && result.Members[2].Count==5 &&
                !result.Members[2].Latest.HasValue,"non-chat usage");
            result=Read(Header+Row+Row.Replace("ms@","other@").Replace(",13,4,",",,2,"));
            Check(result.Summary.Interactions==null && result.Summary.Active==2,"missing overall count, days available");
            result=Read(Header+Row+Row.Replace("ms@","other@").Replace(",13,4,",",,,"));
            Check(result.Summary.Interactions==null && result.Summary.Active==null && result.Members[1].Active==null,"unknowns stay unknown");
            result=Read("Report Refresh Date,User Principal Name,Display Name,Last Activity Date,Copilot Chat Last Activity Date,Report Period\n"+
                "2026-08-10,Masked,Alias,2026-08-10,,28\n2026-08-10,Other,Name,,,28\n");
            Check(result.Summary.Rows==2 && result.Summary.Latest==new DateTime(2026,8,10) &&
                result.Summary.Interactions==null && result.Summary.Active==null,"legacy schema");
            result=Read(Header.Replace("Prompts submitted for all apps","Prompts submitted (any app)").Replace("Active Usage Days for all apps","Active days")+Row);
            Check(result.Summary.Interactions==13 && result.Summary.Active==1,"alternate labels");
            result=Read(Header);
            Check(result.Members.Count==0 && result.Summary.Rows==0 && result.Summary.AsOf==null &&
                result.Summary.Active==null && result.Summary.Interactions==null,"no license rows");
            result=Read(Header+Row.Replace(",13,4,",",2147483647,28,")+Row.Replace("ms@","other@"));
            Check(result.Summary.Interactions==2147483660L,"wide total");
            Reject(null,"null");
            Reject("","empty");
            Reject("\r\n","no header");
            Reject("{\"value\":[],\"@odata.nextLink\":\"https://outside.invalid/private\"}","never follow continuation");
            Reject("<html>private</html>","not CSV");
            Reject("Report Refresh Date,User Principal Name,Last Activity Date,Report Period\n2026-08-10,private,,28","unrelated Graph report");
            Reject(Header.Replace("User Principal Name","Label")+Row,"no identifier");
            Reject(Header.Replace("Display Name","UserPrincipalName")+Row,"duplicate headers");
            Reject(Header.Replace("Display Name","Prompts submitted")+Row,"duplicate semantic headers");
            Reject(Header+Row+Row.Replace("ms@","MS@"),"duplicate identifier");
            Reject(Header+Row+Row.Replace("ms@","ｍｓ@"),"confusable duplicate");
            Reject(Header+Row.Replace("ms@private.test",""),"blank identifier");
            Reject(Header+Row.Replace("ms@","m\u202Es@"),"bidi override");
            Reject(Header+Row.Replace("ms@","m\ts@"),"control in identifier");
            Reject(Header+Row.Replace("ms@",new String('x',513)),"excessive identifier length");
            Reject(Header+Row.Replace("Name","\"Name"),"broken quoting");
            Reject(Header+Row.Replace("Name","Name,more"),"extra column");
            Reject(Header+Row.Replace(",9\r\n",""),"truncated row");
            Reject(Header+Row.Replace("08-10","09-10"),"future date");
            Reject(Header+Row.Replace("08-10","06-35"),"bad date");
            Reject(Header+Row.Replace("08-09","08-11"),"activity after refresh");
            Reject(Header+Row.Replace("2026-08-10",""),"missing refresh");
            Reject(Header+Row+Row.Replace("ms@","other@").Replace("08-10","08-11"),"mixed days");
            Reject(Header+Row.Replace(",28,",",7,"),"wrong period");
            Reject(Header+Row.Replace(",4,",",29,"),"too many active days");
            Reject(Header+Row.Replace(",13,",",-1,"),"negative prompts");
            Reject(Header+Row.Replace(",13,",",1e7,"),"noninteger format");
            Reject(Header+Row.Replace("Name","x\u0000"),"null byte");
            Reject(Header+Row.Replace("Name","x\uFFFD"),"invalid UTF-8");
            Reject(Header+Row.Replace("Name","x\uD800"),"unpaired surrogate");
            var many=new StringBuilder("User Principal Name,Report Refresh Date,Report Period,Prompts submitted for all apps\n");
            for(int i=0;i<=100000;i++)many.Append(i.ToString(CultureInfo.InvariantCulture)).Append(",2026-08-10,28,0\n");
            Reject(many.ToString(),"row limit, no partial aggregate");
            var canceled=new OperationCanceledException();
            try{OrgCopilot.Read(url=>{throw canceled;},Now);throw new Exception("swallowed cancellation");}
            catch(OperationCanceledException e){Check(Object.ReferenceEquals(e,canceled),"transport errors untouched");}
            Console.WriteLine("Org Copilot: "+checks+" offline checks passed. No network or credentials.");
        }
    }
}
