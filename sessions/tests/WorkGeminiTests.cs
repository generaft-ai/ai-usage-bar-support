using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // No network. Inspect request metadata and synthetic responses only.
    internal static class WorkGeminiTests
    {
        static int passed;
        const string Key="not-a-credential";
        const string Model="gemini-3.8-flash";
        static void Check(bool ok,string test){if(!ok)throw new Exception(test);passed++;}
        static void Reject(Action test)
        {
            try{test();}
            catch(WorkGeminiException e){
                Check(!e.Message.Contains(Key) && !e.Message.Contains("private-content") && e.InnerException==null,"no sensitive error");
                return;
            }
            throw new Exception("expected rejection");
        }
        static void Canceled(Action test)
        {
            try{test();}catch(OperationCanceledException){passed++;return;}
            throw new Exception("expected cancellation");
        }
        static string Serialize(object value){return new JavaScriptSerializer().Serialize(value);}
        static object Entry(string name){return new{name="models/"+name,supportedGenerationMethods=new[]{"generateContent"}};}
        static string Candidate(string finish,string text,object tokens)
        {
            return Serialize(new{candidates=new[]{new{finishReason=finish,content=new{parts=new object[]{
                new{thought=true,text="private-content"},new{functionCall=new{name="ignore"}},new{text=text},new{thought=false,text="完了"}
            }}}},usageMetadata=new{totalTokenCount=tokens}});
        }
        static void Main()
        {
            var none=CancellationToken.None;
            var cancelled=new CancellationToken(true);
            int before=(int)ServicePointManager.SecurityProtocol;
            var post=WorkGemini.Request(Key,Model,null);
            Check((int)ServicePointManager.SecurityProtocol==(before!=0 && (before&~1023)==0?(int)SecurityProtocolType.Tls12:before),"preserve current or OS TLS and upgrade legacy defaults");
            Check(post.Method=="POST" && post.RequestUri.AbsoluteUri=="https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent","generation URL");
            var get=WorkGemini.Request(Key,null,"bad?origin=/&key=test");
            Check(get.Method=="GET" && get.RequestUri.AbsoluteUri=="https://generativelanguage.googleapis.com/v1beta/models?pageSize=250&pageToken=bad%3Forigin%3D%2F%26key%3Dtest","escaped page token");
            foreach(var req in new[]{get,post}){
                Check(req.Headers["x-goog-api-key"]==Key && !req.RequestUri.AbsoluteUri.Contains(Key),"key only in header");
                Check(!req.AllowAutoRedirect && !req.UseDefaultCredentials && req.CookieContainer==null,"no ambient auth or redirect");
                Check(req.Timeout>0 && req.Timeout<=120000 && req.ReadWriteTimeout==req.Timeout,"bounded time");
                Check(req.CachePolicy.Level==RequestCacheLevel.NoCacheNoStore,"no cache");
            }
            foreach(string bad in new[]{null,"","short",new string('k',513),Key+"\nprivate-content",Key+" ",Key+"\t",Key+"日"})
                Reject(()=>WorkGemini.Request(bad,Model,null));
            foreach(string bad in new[]{"","../"+Model,Model+"/other",Model+"?query",Model+"\n","models/"+Model,
                "gemini-flash-latest","gemini-4-live","gemini-2.5-flash-preview","gemini-2.5-flash-image",
                "gemini-3.8-flash-tts","gemini-2.0-pro-exp","gemini-embedding-001","gemini-live-1"})
                Reject(()=>WorkGemini.Request(Key,bad,null));

            string prompt="質問\n\"会社の利用状況\"を確認";
            string json=Encoding.UTF8.GetString(WorkGemini.Body(prompt));
            var body=new JavaScriptSerializer().DeserializeObject(json) as System.Collections.Generic.Dictionary<string,object>;
            Check(body.Count==2 && body.ContainsKey("contents") && body.ContainsKey("generationConfig"),"text only");
            Check(json.Contains("4096") && json.Contains("\\n") && !json.Contains(Key),"bound output and escape prompt");
            foreach(string p in new[]{null,""," ",new string('a',8001)})Reject(()=>WorkGemini.Body(p));
            Check(WorkGemini.Body(new string('a',8000)).Length>=8000,"maximum input");
            Canceled(()=>WorkGemini.ListModels(Key,cancelled));
            Canceled(()=>WorkGemini.Ask(Key,Model,prompt,cancelled));

            int calls=0;
            var ids=WorkGemini.ReadModels(page=>{
                calls++;
                if(calls==1){
                    Check(page==null,"no initial cursor");
                    return Serialize(new{models=new object[]{Entry(Model),Entry("gemini-4-carbon"),Entry("gemini-4-live"),
                        new{name="models/gemini-4-neon",modelStage="PREVIEW",supportedGenerationMethods=new[]{"generateContent"}},
                        new{name="models/gemini-4-pro",supportedGenerationMethods=new[]{"countTokens"}},
                        new{name="other/gemini-2.0-flash",supportedGenerationMethods=new[]{"generateContent"}},null},nextPageToken="second"});
                }
                Check(page=="second","resume cursor");
                return Serialize(new{models=new[]{Entry(Model),Entry("gemini-helium"),Entry("gemini-2.5-flash-lite-001")}});
            },none);
            Check(calls==2 && ids.SequenceEqual(new[]{Model,"gemini-4-carbon","gemini-helium","gemini-2.5-flash-lite-001"}),"only stable text and no repeats");
            Reject(()=>WorkGemini.ReadModels(token=>"{\"models\":[]}",none));
            Reject(()=>WorkGemini.ReadModels(token=>"{\"nextPageToken\":\"loop\"}",none));
            Reject(()=>WorkGemini.ReadModels(token=>Serialize(new{nextPageToken=new string('x',2049)}),none));

            var full=WorkGemini.Answer(Candidate("STOP","正常",39));
            Check(full.Text=="正常完了" && full.Tokens==39 && !full.Truncated,"text and total usage");
            var partial=WorkGemini.Answer(Candidate("MAX_TOKENS","一部",null));
            Check(partial.Truncated && !partial.Tokens.HasValue,"partial generation");
            foreach(object n in new object[]{-1,2147483648L,"78",4.5})
                Check(!WorkGemini.Answer(Candidate("STOP","text",n)).Tokens.HasValue,"unknown usage");
            foreach(string bad in new[]{"SAFETY","OTHER","RECITATION",null})Reject(()=>WorkGemini.Answer(Candidate(bad,"private-content",1)));
            foreach(var malformed in new[]{"private-content","{","[]","null","{}","{\"error\":{\"message\":\"private-content\"}}",
                "{\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}",
                "{\"candidates\":[{\"finishReason\":\"MAX_TOKENS\",\"content\":{\"parts\":[{\"thought\":true,\"text\":\"private-content\"}]}}]}"})
                Reject(()=>WorkGemini.Answer(malformed));
            Reject(()=>WorkGemini.ReadBody(new MemoryStream(new byte[2097153]),none));
            Check(WorkGemini.ReadBody(new MemoryStream(Encoding.UTF8.GetBytes(prompt)),none)==prompt,"UTF-8");
            Canceled(()=>WorkGemini.ReadBody(new MemoryStream(new byte[3]),cancelled));
            Console.WriteLine("Gemini API: {0} offline checks passed. No requests sent.",passed);
        }
    }
}
