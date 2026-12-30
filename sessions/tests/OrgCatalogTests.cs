using System;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace UsageSessions
{
    internal static class OrgCatalogTests
    {
        const string Pending="AIUsageBar.Sessions.Providers.v1\nissued=2026-12-30T16:52:07Z\nexpires=2027-12-30T16:52:07Z\nmicrosoft=pending\ngoogle=pending\nsignature=R3mjSWj8zGqbdVomoNJhmm6dw1zky+mJggX7l1n35PjYHzYJHjXW2j0KmJYyHUsxYRgjB78kh4/O46ioBFv/ti2hN23JMAT03cY797L8gbK+7sSHztivUkuCwlqzDrELkDCKODxViQiWwmcMkg++wHWhQzGm+hQ6iMn6RzROkbiWHHHIikdDtqCUKH8tND+zjsslyL+HUhIL9pYq3/VPejiD82Ev2qgpl53ATagfPPaww7LBmJSmGKJC4CCClwGnp5wVu+8PaUmIVpdCwdozFz/8jC0Qug5FthHJsXrezPwbl0y6jpLpM7dnRvxZBeG2o6Vf7i+dSjgPwOFOsLAy05LUjqe/XD5lmmhBYmV7bZawOLag54itxminhK4GEvXx4NLPsjunT2owgOAxo9qw+UE0Un+sQzmJ0BLBLF9VtcU3pdNLXbG8la10rkzREqwha/+CbFxvxCbDmAjjvIND7GSxs5QOE7uutkCoyMZB0iUak9772ls2YmONly85mz5y";
        // Enabled examples are signed only by an ephemeral, unrelated test key.
        const string Ms="aaaa1111-bbbb-2222-cccc-3333dddd4444";
        const string Go="12345-example1.apps.googleusercontent.com";
        const string Head="AIUsageBar.Sessions.Providers.v1\nissued=2026-05-01T00:00:00Z\nexpires=2026-06-01T00:00:00Z\n";
        static readonly DateTime May=new DateTime(2026,5,2,6,0,0,DateTimeKind.Utc);
        static int checks;
        static void Check(bool yes){if(!yes)throw new Exception("Provider catalog check "+(checks+1)+" failed");checks++;}
        static void Reject(Action action){
            try{action();}catch(FormatException){checks++;return;}
            throw new Exception("Provider catalog check "+(checks+1)+" accepted invalid metadata");
        }
        static byte[] Signed(RSA rsa,string body){
            var sig=rsa.SignData(Encoding.ASCII.GetBytes(body),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            return Encoding.ASCII.GetBytes(body+"\nsignature="+Convert.ToBase64String(sig)+"\n");
        }
        static int Main(){
            try{
                var when=new DateTime(2027,1,1,0,0,0,DateTimeKind.Utc);
                var data=Encoding.ASCII.GetBytes(Pending);
                Check(OrgCatalog.Read(true,data,when)==null);
                Check(OrgCatalog.Read(false,Encoding.ASCII.GetBytes(Pending.Replace("\n","\r\n")+"\r\n"),when)==null);
                Reject(()=>OrgCatalog.Read(true,data,when.AddYears(1)));
                Reject(()=>OrgCatalog.Read(true,data,when.AddYears(-1)));
                Reject(()=>OrgCatalog.Read(false,Encoding.ASCII.GetBytes(Pending.Replace("google=pending","google="+Go)),when));
                Reject(()=>OrgCatalog.Read(true,Encoding.ASCII.GetBytes(Pending.Replace("microsoft=pending","microsoft="+Ms)),when));
                Reject(()=>OrgCatalog.Read(true,Encoding.ASCII.GetBytes(Pending+"\n\n"),when));
                Reject(()=>OrgCatalog.Read(true,Encoding.ASCII.GetBytes(Pending+"\nredirect=https://example.invalid"),when));
                Reject(()=>OrgCatalog.Read(true,Encoding.ASCII.GetBytes(Pending.Replace("signature=","signature=_")),when));
                Reject(()=>OrgCatalog.Read(true,new byte[8193],when));
                Reject(()=>OrgCatalog.Read(true,new byte[]{0x80,0},when));
                Reject(()=>OrgCatalog.Read(true,null,when));
                using(var testKey=new RSACryptoServiceProvider(2048,new CspParameters(24){
                    Flags=CspProviderFlags.NoPrompt|CspProviderFlags.CreateEphemeralKey})){
                    testKey.PersistKeyInCsp=false;
                    string enabled=Head+"microsoft="+Ms+"\ngoogle="+Go;
                    var fixture=Signed(testKey,enabled);
                    Reject(()=>OrgCatalog.Read(true,fixture,May));
                    var ms=OrgCatalog.Verify(true,fixture,May,testKey);
                    var go=OrgCatalog.Verify(false,fixture,May,testKey);
                    Check(ms.Microsoft && ms.Client==Ms && ms.Secret==null && ms.Refresh==null);
                    Check(!ms.Pilot && !go.Pilot);
                    var pilot=OrgCatalog.Verify(false,Signed(testKey,enabled.Replace(Go,"pilot:"+Go)),May,testKey);
                    Check(pilot.Pilot && pilot.Client==Go && pilot.WithToken("test").Pilot);
                    Reject(()=>OrgCatalog.Verify(true,Signed(testKey,enabled.Replace(Go,"pilot:pending")),May,testKey));
                    Reject(()=>OrgCatalog.Verify(false,Signed(testKey,enabled.Replace(Go,"pilot:pilot:"+Go)),May,testKey));
                    Check(!go.Microsoft && go.Client==Go && go.Secret==null && go.Refresh==null);
                    Check(OrgCatalog.Verify(true,Signed(testKey,enabled.Replace(Ms,"disabled")),May,testKey)==null);
                    Check(OrgCatalog.Verify(false,Signed(testKey,enabled.Replace(Go,"disabled")),May,testKey)==null);
                    Check(OrgCatalog.Verify(true,Signed(testKey,enabled.Replace(Go,"pending")),May,testKey).Client==Ms);
                    Check(OrgCatalog.Verify(false,Signed(testKey,enabled.Replace(Ms,"pending")),May,testKey).Client==Go);
                    Reject(()=>OrgCatalog.Verify(true,fixture,May.Date.AddDays(30),testKey));
                    Reject(()=>OrgCatalog.Verify(true,fixture,May.Date.AddDays(-1).AddMinutes(-6),testKey));
                    Reject(()=>OrgCatalog.Verify(true,fixture,May.ToLocalTime(),testKey));
                    foreach(string invalid in new[]{enabled.Replace("2026-05-01","2025-05-01"),
                        enabled.Replace("2026-06-01","2026-04-30"),enabled.Replace("2026-06-01","2026-05-01"),
                        enabled.Replace("issued","expires"),enabled.Replace("google=","microsoft="),
                        enabled.Replace("v1","v2"),enabled.Replace("05-01T","05-01t"),enabled.Replace("Z",""),
                        enabled.Replace(Ms,Guid.Empty.ToString()),enabled.Replace(Ms,Ms+"/"+Ms),
                        enabled.Replace(Ms,"https://example.invalid"),enabled.Replace(Go,"https://example.invalid"),
                        enabled.Replace(Go,Go+".example.invalid"),enabled.Replace(Go,"other.apps.googleusercontent.com"),
                        enabled.Replace(Go,"12345-app%2Fid.apps.googleusercontent.com"),enabled+"\nsecret=test",
                        enabled.Replace("pending","disabled")+"\n",enabled+"\r"}){
                        Reject(()=>OrgCatalog.Verify(true,Signed(testKey,invalid),May,testKey));
                    }
                }
                using(var stream=new MemoryStream(new byte[8192]))Check(OrgCatalog.Bytes(stream,CancellationToken.None).Length==8192);
                using(var stream=new MemoryStream(new byte[8193])){
                    try{OrgCatalog.Bytes(stream,CancellationToken.None);throw new Exception("oversize");}
                    catch(InvalidDataException){checks++;}
                }
                var original=ServicePointManager.SecurityProtocol;
                try{
                    ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls;
                    OrgCatalog.Request().Abort();
                    Check(ServicePointManager.SecurityProtocol==SecurityProtocolType.Tls12);
                    ServicePointManager.SecurityProtocol=(SecurityProtocolType)0;
                    OrgCatalog.Request().Abort();
                    Check((int)ServicePointManager.SecurityProtocol==0);
                }finally{ServicePointManager.SecurityProtocol=original;}
                var req=OrgCatalog.Request();
                Check(req.RequestUri.AbsoluteUri=="https://generaft-ai.github.io/ai-usage-bar-support/sessions/customer/organization/providers-v1.txt");
                Check(!req.AllowAutoRedirect && req.CachePolicy.Level==RequestCacheLevel.NoCacheNoStore);
                Check(req.CookieContainer==null && !req.UseDefaultCredentials && req.Credentials==null);
                Check(req.Timeout==10000 && req.ReadWriteTimeout==10000 && req.Method=="GET");
                Check(req.Headers[HttpRequestHeader.Authorization]==null && req.UserAgent==null && req.Referer==null);
                req.Abort();
                try{OrgCatalog.Resolve(false,new CancellationToken(true));throw new Exception("not cancelled");}
                catch(OperationCanceledException){checks++;}
                Console.WriteLine("Provider catalog: "+checks+" offline checks passed. No provider requests or real accounts.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
