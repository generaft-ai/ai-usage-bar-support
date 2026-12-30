using System;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions {
    // Offline tests. The live-model path is not required by the build.
    internal static class GuideLocalAITests {
        static int count;
        static void Check(bool ok){if(!ok)throw new Exception("Guide local AI check "+(count+1));count++;}
        static Map Reply(string content){
            return new Map{{"done",true},{"model","qwen3.5:4b"},{"done_reason","stop"},
                {"message",new Map{{"role","assistant"},{"content",content}}}};
        }
        static int Main(){
            Check(GuideLocalAI.Suggest("画面を小さくしたい",()=>true)=="");
            Check(GuideLocalAI.Suggest(null,null)=="");
            Check(GuideLocalAI.AllowedInput("残りはどのぐらい使えるのかな？"));
            foreach(var bad in new[]{"",new string('a',161),"例@example.invalid","ＡＰＩ ＫＥＹ","連携しないで","作業を削除","改行\nしない","通知したくない","番号 １２３４５６７８","みて https://example.invalid"})
                Check(!GuideLocalAI.AllowedInput(bad));
            var show=new Map{{"details",new Map{{"format","gguf"},{"family","qwen35"}}},
                {"model_info",new Map{{"general.architecture","qwen35"}}},{"modelfile","FROM local-sha256-"+new string('a',64)+"\n"}};
            Check(!GuideLocalAI.LocalModel(null));
            Check(GuideLocalAI.LocalModel(show));
            foreach(var k in new[]{"remote_host","remote_model","error"}){
                show[k]="invalid";Check(!GuideLocalAI.LocalModel(show));show.Remove(k);
            }
            show["modelfile"]="FROM other";Check(!GuideLocalAI.LocalModel(show));
            var request=(Map)new JavaScriptSerializer().DeserializeObject(GuideLocalAI.RequestBody("テスト"));
            Check(!request.ContainsKey("tools") && (string)request["model"]=="qwen3.5:4b");
            Check(!(bool)request["think"] && !(bool)request["stream"] && ((object[])request["messages"]).Length==2);
            Check(GuideLocalAI.ActionFrom(null)=="");
            Check(GuideLocalAI.ActionFrom(Reply(" { \"action\" : \"link-kimi\" }\n"))=="link-kimi");
            foreach(var bad in new[]{null,"","none","low","{\"action\":\"none\"}","{\"action\":\"run\"}",
                "{\"action\":\"low\",\"action\":\"quiet\"}","{\"action\":\"low\",\"args\":[]}",
                "{\"action\":\"hide\"} then something","{\"action\":\"QUIET\"}","[]",new string('a',97)})
                Check(GuideLocalAI.ActionFrom(Reply(bad))=="");
            var reply=Reply("{\"action\":\"active\"}");
            Check(GuideLocalAI.ActionFrom(reply)=="active");
            reply["done"]=false;Check(GuideLocalAI.ActionFrom(reply)=="");reply["done"]=true;
            reply["done_reason"]="length";Check(GuideLocalAI.ActionFrom(reply)=="");reply["done_reason"]="stop";
            var msg=(Map)reply["message"];
            msg["tool_calls"]=new object[0];Check(GuideLocalAI.ActionFrom(reply)=="");msg.Remove("tool_calls");
            msg["role"]="user";Check(GuideLocalAI.ActionFrom(reply)=="");msg["role"]="assistant";
            reply["model"]="other";Check(GuideLocalAI.ActionFrom(reply)=="");
            Console.WriteLine("Guide local AI: "+count+" offline checks passed.");
            return 0;
        }
    }
}
