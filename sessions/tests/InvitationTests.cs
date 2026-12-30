using System;
using System.Web;
using System.Linq;
using System.Collections.Generic;
namespace UsageSessions
{
    internal static class InvitationTests
    {
        static void Check(bool value){if(!value)throw new Exception("Invite check failed");}
        static void Main()
        {
            var code=Guid.NewGuid().ToString("N");
            var url=new Uri(Invitation.Gmail("sample+abc@example.org",code));
            Check(url.AbsoluteUri.Length<2000);
            Check(url.Scheme=="https" && url.Host=="mail.google.com" && url.AbsolutePath=="/mail/" && url.Fragment=="");
            var query=HttpUtility.ParseQueryString(url.Query);
            Check(query["view"]=="cm" && query["fs"]=="1" && query["to"]=="sample+abc@example.org");
            Check(query["body"]==Invitation.Body(code) && query["body"].Contains(Invitation.Release));
            Check(query["body"].Contains(code) && !query["body"].Contains("example.org") && query.Count==5);
            foreach(var to in new[]{"","test", "a@example.org\r\nbcc:b@example.org","x@y.z;z@y.z","x@y.z,xx@y.z"})
            {
                bool caught=false;try{Invitation.Gmail(to,code);}catch(FormatException){caught=true;}Check(caught);
            }
            foreach(var token in new[]{"","abcd","aa&cc=invalid","http://example.org","a\nb"})
            {
                bool caught=false;try{Invitation.Gmail("sample@example.org",token);}catch(FormatException){caught=true;}Check(caught);
            }
            Console.WriteLine("Invitation compose URL, consent text and injection checks passed. No mail sent.");
        }
    }
}
