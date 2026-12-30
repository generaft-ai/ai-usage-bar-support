using System;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // Synthetic redirects over IPv4 loopback only. No real browser, credentials or provider requests.
    internal static class OrgOAuthTests
    {
        const string App="99999999-8888-4444-aaaa-777777777777";
        const string Tenant="88888888-9999-4444-bbbb-777777777777";
        const string Client="1234-abcdef.apps.googleusercontent.com";
        const string Secret="test-secret+&a=b";
        const string Code="test-code+&%/!@";
        const string Scope="https://www.googleapis.com/auth/admin.reports.audit.readonly https://www.googleapis.com/auth/admin.directory.user.readonly";
        static int count;
        static void Check(bool ok,string label){if(!ok)throw new Exception(label);Interlocked.Increment(ref count);}
        static void Fail(Action action,bool needSignIn=false){
            try{action();}
            catch(FormatException e){
                Check((e is OrgSignInRequiredException)==needSignIn,"wrong failure type");
                Check(!e.Message.Contains(Secret) && !e.Message.Contains(Code) && e.InnerException==null,"sensitive response");
                return;
            }
            throw new Exception("expected safe rejection");
        }
        static void Canceled(Action action){
            try{action();}catch(OperationCanceledException){Check(true,"canceled");return;}
            throw new Exception("expected cancellation");
        }
        static string Json(object data){return new JavaScriptSerializer().Serialize(data);}
        static string Request(string host,string query){
            return "GET /?"+query+" HTTP/1.1\r\nHost: "+host+"\r\nConnection: close\r\n\r\n";
        }
        static void Redirect(Uri redirect,string query,bool ok){
            using(var client=new TcpClient()){
                client.ReceiveTimeout=client.SendTimeout=3000;
                client.Connect(IPAddress.Loopback,redirect.Port);
                using(var net=client.GetStream())
                using(var reader=new StreamReader(net)){
                    byte[] bytes=Encoding.ASCII.GetBytes(Request(redirect.Authority,query));
                    net.Write(bytes,0,bytes.Length);
                    string response=reader.ReadToEnd();
                    Check(response.StartsWith(ok?"HTTP/1.1 200":"HTTP/1.1 400"),"redirect status");
                    Check(response.Contains("Cache-Control: no-store") && !response.Contains("test-code"),"no echo");
                }
            }
        }
        static void Browser(bool ms,bool decline,bool publicGoogle=false){
            Task browser=null;
            var id=ms?Tenant+"/"+App:Client;
            NameValueCollection args=null;
            using(var timeout=new CancellationTokenSource(10000)){
                Action<string> start=url=>{
                    var uri=new Uri(url);
                    args=HttpUtility.ParseQueryString(uri.Query);
                    var redirect=new Uri(args["redirect_uri"]);
                    Check(redirect.Host==(ms?"localhost":"127.0.0.1") && redirect.Port>0 && redirect.AbsolutePath=="/","loopback");
                    Check(uri.Scheme=="https" && uri.Host==(ms?"login.microsoftonline.com":"accounts.google.com"),"host");
                    Check(uri.AbsolutePath==(ms?"/"+Tenant+"/oauth2/v2.0/authorize":"/o/oauth2/v2/auth"),"path");
                    Check(args["response_type"]=="code" && args["client_id"]==(ms?App:Client),"flow");
                    Check(args["scope"]==(ms?"https://graph.microsoft.com/Reports.Read.All offline_access":Scope),"scope");
                    Check(ms || args["access_type"]=="offline","offline");
                    Check(args["code_challenge_method"]=="S256" && args["code_challenge"].Length==43,"S256");
                    Check(args["state"].Length==43 && args["state"]!=args["code_challenge"],"opaque state");
                    Check(!url.Contains("test-secret") && args["code_verifier"]==null,"no secrets in authorization");
                    browser=Task.Factory.StartNew(delegate{
                        Redirect(redirect,"code=foreign&state=wrong",false);
                        Redirect(redirect,"state="+args["state"]+(decline?"&error=access_denied":"&code="+Uri.EscapeDataString(Code)),true);
                    });
                };
                Func<OrgGrant> run=()=>OrgOAuth.Authorize(ms,id,ms || publicGoogle?null:Secret,timeout.Token,start,
                    (service,client,body,previous,ct)=>{
                        Check(!decline && service==ms && client==id && previous==null,"exchange");
                        var form=HttpUtility.ParseQueryString(body);
                        Check(form["grant_type"]=="authorization_code" && form["code"]==Code,"code");
                        Check(form["client_id"]==(ms?App:Client) && form["client_secret"]==(ms || publicGoogle?null:Secret),"client");
                        Check(form["redirect_uri"]==args["redirect_uri"],"same redirect");
                        Check(form["code_verifier"].Length==43 && OrgOAuth.Challenge(form["code_verifier"])==args["code_challenge"],"verifier");
                        return new OrgGrant{AccessToken="example",RefreshToken="example-refresh"};
                    });
                if(decline)Fail(()=>run());
                else Check(run().AccessToken=="example","grant");
                browser.Wait();
            }
        }
        static void Main(){
            OrgOAuth.Validate(true,App,null);
            OrgOAuth.Validate(false,Client,null);
            Fail(()=>OrgOAuth.Validate(true,App,Secret));
            Fail(()=>OrgOAuth.Validate(true,App+"/../../private",null));
            Fail(()=>OrgOAuth.Validate(true,"https://example.org/"+App,null));
            Fail(()=>OrgOAuth.Validate(true,Guid.Empty.ToString(),null));
            Fail(()=>OrgOAuth.Validate(false,"evil.apps.googleusercontent.com.example",Secret));
            Fail(()=>OrgOAuth.Validate(false,Client,Secret+"\r\n"));
            Fail(()=>OrgOAuth.Refresh(false,Client,null,"bad\nvalue",CancellationToken.None),true);
            Canceled(()=>OrgOAuth.Refresh(true,App,null,"example",new CancellationToken(true)));
            Canceled(()=>OrgOAuth.Login(false,Client,Secret,new CancellationToken(true)));

            Check(OrgOAuth.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")=="E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM","RFC 7636");
            const string host="localhost:12345",state="expected";
            foreach(string query in new[]{"code=no","code=a&state=x","state=expected","state=expected&code=a&code=b",
                "state=expected&state=expected&code=a","state=expected&code=a%0D%0A"}){
                Check(OrgOAuth.Callback(Request(host,query),host,state)==null,"invalid callback");
            }
            var good=Request(host,"code=ok&state=expected");
            Check(OrgOAuth.Callback(good,host,state)=="ok","good callback");
            Check(OrgOAuth.Callback(good,"localhost:54321",state)==null,"wrong port");
            Check(OrgOAuth.Callback(good.Replace("GET /","GET /bad"),host,state)==null,"wrong path");
            Check(OrgOAuth.Callback(good.Replace("GET ","POST "),host,state)==null,"method");
            Check(OrgOAuth.Callback(good.Replace("Host:","Host: bad\r\nHost:"),host,state)==null,"duplicate host");
            Check(OrgOAuth.Callback(good.Replace("code=ok","error=denied"),host,state)=="","denied");

            Browser(false,false,true);
            foreach(bool ms in new[]{true,false}){
                var req=OrgOAuth.Request(ms,ms?App:Client);
                Check(req.Address.AbsoluteUri==(ms?"https://login.microsoftonline.com/organizations/oauth2/v2.0/token":"https://oauth2.googleapis.com/token"),"token endpoint");
                Check(req.Method=="POST" && req.Timeout==30000 && !req.AllowAutoRedirect && !req.UseDefaultCredentials,"request");
                Check(req.CachePolicy.Level==RequestCacheLevel.NoCacheNoStore,"cache");
                Browser(ms,false);
                Browser(ms,true);
                string response=Json(new{token_type="Bearer",access_token="a",scope=ms?"Reports.Read.All":Scope});
                Check(OrgOAuth.Parse(ms,200,response,"previous").RefreshToken=="previous","keep previous");
                Fail(()=>OrgOAuth.Parse(ms,200,response,null),true);
                string rotate=Json(new{token_type="bearer",access_token="a",refresh_token="b"});
                Check(OrgOAuth.Parse(ms,200,rotate,"previous").RefreshToken=="b","rotate refresh");
                Fail(()=>OrgOAuth.Parse(ms,200,rotate.Replace("bearer","basic"),null));
                Fail(()=>OrgOAuth.Parse(ms,200,response.Replace(ms?"Reports.Read.All":Scope,"openid"),"previous"),true);
                Fail(()=>OrgOAuth.Parse(ms,200,Json(new{token_type="Bearer",access_token="bad\r\n",refresh_token="b"}),null));
                Fail(()=>OrgOAuth.Parse(ms,400,Json(new{error="invalid_grant",error_description=Secret}),null),true);
                Fail(()=>OrgOAuth.Parse(ms,401,Json(new{error="invalid_client",error_description=Code}),null));
                try{
                    OrgOAuth.Parse(ms,400,Json(new{error="invalid_request",error_description=Secret}),null);
                    throw new Exception("expected invalid_request rejection");
                }catch(FormatException e){
                    Check(!(e is OrgSignInRequiredException) && e.Message.Contains("接続設定") &&
                          !e.Message.Contains(Secret) && e.InnerException==null,"configuration error without response details");
                }
                Fail(()=>OrgOAuth.Parse(ms,500,Json(new{error="temporarily_unavailable",error_description=Secret}),null));
                Fail(()=>OrgOAuth.Parse(ms,200,"{"+Secret,null));
            }
            Check(OrgOAuth.Request(true,Tenant+"/"+App).Address.AbsolutePath=="/"+Tenant+"/oauth2/v2.0/token","tenant");
            Console.WriteLine("Org OAuth: "+count+" checks passed. Only synthetic loopback redirects.");
        }
    }
}
