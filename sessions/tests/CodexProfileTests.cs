using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    static class CodexProfileTests
    {
        static int checks;
        const string Auth="https://auth.openai.com/oauth/authorize?redirect_uri=http%3A%2F%2Flocalhost%3A1455%2Fauth%2Fcallback&state=example";
        static void Check(bool b,string title){if(!b)throw new Exception(title);checks++;}
        static void Flow(bool login,string test){
            var messages=new Queue<string>();
            var calls=new List<string>();
            var write=new JavaScriptSerializer();
            int accounts=0,opened=0,identified=0;
            var session=new CodexProfile.Session(line=>{
                var rpc=Feeds.Parse(line);int id=Convert.ToInt32(Feeds.Get(rpc,"id"));
                string method=rpc["method"] as string;calls.Add(method);
                object result;
                switch(method){
                    case "initialize":result=new{codexHome=test=="home"?@"D:\Other":@"D:\Isolated"};break;
                    case "initialized":return;
                    case "config/read":result=new{config=new{cli_auth_credentials_store=test=="store"?"keyring":"file"}};break;
                    case "account/read":
                        bool signedIn=(accounts++>0 || !login || test=="already") && test!="signedout";
                        result=new{account=signedIn?new{type=test=="api"?"apiKey":"chatgpt"}:null,userId=signedIn?"fixture":null};
                        break;
                    case "account/login/start":
                        Check(login && line.Contains("\"type\":\"chatgpt\""),"browser login only on request");
                        result=new{type="chatgpt",authUrl=test=="url"?"https://example.invalid/":Auth,loginId="abc"};break;
                    case "account/rateLimits/read":
                        result=new{rateLimits=new{primary=new{usedPercent=37,windowDurationMins=300}}};break;
                    default:throw new Exception("unapproved RPC");
                }
                messages.Enqueue(write.Serialize(new{method="account/rateLimits/updated",@params=new{}}));
                messages.Enqueue(write.Serialize(new{id=id,result=result}));
                if(method=="account/login/start"){
                    messages.Enqueue(write.Serialize(new{method="account/login/completed",@params=new{loginId="other",success=true}}));
                    messages.Enqueue(write.Serialize(new{method="account/login/completed",@params=new{loginId="abc",success=test!="failed"}}));
                }
            },ms=>messages.Dequeue());
            string status;
            var q=session.Query(@"D:\Isolated",login,url=>{Check(url==Auth,"login address");opened++;},
                value=>{Check(value=="fixture","account identity");identified++;},out status);
            if(test=="ok"){
                Check(q.Count==1 && q[0].Provider=="Codex" && q[0].Remaining==63 && q[0].Label=="5時間","read quota");
                Check(opened==(login?1:0) && accounts==(login?2:1) && identified==1,"sign-in vs unattended refresh");
            }else{
                Check(q.Count==0 && identified==0 && !calls.Contains("account/rateLimits/read"),"no stale data "+test);
                Check(opened==(test=="failed" || test=="api" && login?1:0),"no browser before isolation "+test);
            }
            if(!login || test=="home" || test=="store" || test=="already")Check(!calls.Contains("account/login/start"),"never replace credentials");
        }
        static List<Quota> MainQuery(string test){
            var replies=new Queue<string>();
            var calls=new List<string>();
            var writer=new JavaScriptSerializer();
            var session=new CodexProfile.Session(line=>{
                var rpc=Feeds.Parse(line);
                int id=Convert.ToInt32(Feeds.Get(rpc,"id"));
                string method=rpc["method"] as string;
                calls.Add(method);
                object result;
                switch(method){
                    case "initialize":result=new{codexHome=test=="other"?@"C:\Other":@"C:\Main"};break;
                    case "initialized":return;
                    case "account/read":
                        Check(line.Contains("\"refreshToken\":false"),"read-only account check");
                        result=new{account=test=="signedout"?null:new{type=test=="api"?"apiKey":"chatgpt"}};
                        break;
                    case "account/rateLimits/read":
                        var week=new{usedPercent=73,windowDurationMins=10080,resetsAt=4102444800L};
                        var shortLimit=new{usedPercent=11,windowDurationMins=300,resetsAt=4102358400L};
                        result=new{rateLimits=new{primary=shortLimit},rateLimitsByLimitId=new{
                            codex=new{planType=test=="plus"?"plus":"promax",primary=week,
                                secondary=test=="dual"?(object)shortLimit:test=="expired"?new{usedPercent=1,windowDurationMins=300,resetsAt=1}:null},
                            custom=new{primary=shortLimit}
                        }};
                        break;
                    default:throw new Exception("unexpected main account RPC");
                }
                replies.Enqueue(writer.Serialize(new{id=id,result=result}));
            },ms=>replies.Dequeue());
            string status;
            var q=session.ReadMain(@"C:\Main",out status);
            Check(calls.Contains("account/rateLimits/read")==!(test=="other" || test=="api" || test=="signedout"),"only signed-in main profile");
            return q;
        }
        static void MainCases(){
            foreach(string test in new[]{"other","api","signedout"})Check(MainQuery(test).Count==0,"no login or stale quota");
            var dual=MainQuery("dual");
            var pair=TeamGrid.CodexWindows(dual);
            Check(dual.Count==2 && pair[0].Remaining==89 && pair[1].Remaining==27 && !pair[1].WeeklyOnly,"durations, not bucket order");
            var epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
            Check(pair[0].ResetUtc==epoch.AddSeconds(4102358400L) && pair[1].ResetUtc==epoch.AddSeconds(4102444800L),"separate timestamps");
            var weekly=MainQuery("single");
            Check(weekly.Single().WeeklyOnly && weekly.Single().Label=="7日","single confirmed plan keeps historical key");
            Check(!MainQuery("plus").Single().WeeklyOnly && !MainQuery("expired").Single().WeeklyOnly,"do not infer from missing or expired window");
            var s=new Snapshot();var other=new Quota{Provider="Kimi",Label="7日"};
            s.Quotas.AddRange(new[]{other,new Quota{Provider="Codex",Label="週間"},new Quota{Provider="Codex",Label="5時間"}});
            AutoQuota.MergeCodex(s,new List<Quota>());
            Check(s.Quotas.Count==3,"history fallback");
            AutoQuota.MergeCodex(s,weekly);
            Check(s.Quotas.Count==2 && s.Quotas.Contains(other) && s.Quotas.Contains(weekly.Single()),"no stale cross-profile short window");
            AutoQuota.MergeCodex(s,dual);AutoQuota.MergeCodex(s,dual);
            Check(s.Quotas.Count==3 && s.Quotas[0]==pair[0] && s.Quotas[1]==pair[1],"both without duplicate history");
            var disabled=new AutoQuota.Source("Codex",false);
            disabled.Schedule(true,()=>{throw new Exception("disabled source started");});
            Check(!disabled.Enabled && disabled.Values().Count==0 && !new AutoQuota.Options().CodexLive,"opt in");
        }
        static void Main(){
            MainCases();
            Flow(true,"ok");Flow(false,"ok");Flow(true,"home");Flow(true,"store");Flow(true,"already");
            Flow(true,"url");Flow(true,"failed");Flow(true,"api");Flow(false,"api");Flow(false,"signedout");
            Check(CodexProfile.LoginAddress(Auth.Replace("auth.openai.com","chatgpt.com")),"official alternate");
            foreach(string invalid in new[]{Auth.Replace("localhost","example.invalid"),Auth.Replace("https:","http:"),
                Auth.Replace("openai.com","openai.com.invalid"),Auth.Replace("openai.com","openai.com@chatgpt.com"),
                Auth.Replace("callback","other"),Auth.Replace("auth.openai.com","auth.openai.com:4040"),
                Auth+"&redirect_uri=http%3A%2F%2Flocalhost%3A1455%2Fauth%2Fcallback",Auth+"#fragment",
                "https://auth.openai.com",null})Check(!CodexProfile.LoginAddress(invalid),"invalid redirect");
            DateTime now=new DateTime(2030,1,1,0,0,0,DateTimeKind.Utc);
            string valid="{\"primary\":{\"usedPercent\":100,\"windowDurationMins\":300,\"resetsAt\":1893542400},\"secondary\":{\"usedPercent\":0,\"windowDurationMins\":10080}}";
            var q=CodexProfile.Parse(Feeds.Parse("{\"rateLimits\":"+valid+",\"rateLimitsByLimitId\":{\"codex\":"+valid+",\"other\":{\"primary\":{\"usedPercent\":32.5,\"windowDurationMins\":30}}}}"),now);
            Check(q.Count==3 && q[0].Remaining==0 && q[0].ResetUtc==now.AddDays(1) && q[1].Remaining==100 &&
                q[1].Label=="週間" && q[2].Label=="other 30分" && q[2].Remaining==67.5,"multiple buckets without duplicates");
            foreach(string sample in new[]{"{}","{\"usedPercent\":null}","{\"usedPercent\":-1}","{\"usedPercent\":101}",
                    "{\"usedPercent\":40,\"windowDurationMins\":-1}","{\"usedPercent\":50,\"resetsAt\":1893456000}",
                    "{\"usedPercent\":\"20\"}","{\"usedPercent\":60,\"resetsAt\":1893456000000}"})
                Check(!CodexProfile.Parse(Feeds.Parse("{\"rateLimits\":{\"primary\":"+sample+"}}"),now).Any(),"malformed limit");
            Console.WriteLine("Codex profiles: {0} offline checks passed.",checks);
        }
    }
}
