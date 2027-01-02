using System;
using System.IO;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    internal static class ClaudeGrokEffortTests
    {
        static int checks;
        static void Check(bool ok,string name)
        {
            if (!ok) throw new Exception(name);
            checks++;
        }
        static void Save(string file,string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file,text,new UTF8Encoding(false));
        }
        static void Main()
        {
            string root=Path.Combine(Path.GetTempPath(),"usage-models-"+Guid.NewGuid().ToString("N"));
            string c=Path.Combine(root,"claude"), g=Path.Combine(root,"grok");
            string id=Guid.NewGuid().ToString();
            string project=Path.Combine(c,"projects","demo");
            string main=Path.Combine(project,id+".jsonl"), child=Path.Combine(project,id,"subagents","agent-a.jsonl");
            string work=Path.Combine(g,"sessions","sample"), history=Path.Combine(work,"chat_history.jsonl");
            Func<string,Row> find=key=>Collectors.ScanRoots(root,c,g).Single(r=>r.Id==key);
            try
            {
                Save(main,"{\"type\":\"assistant\",\"effort\":\"max\",\"message\":{\"model\":\"claude-opus-test\"}}\n"+
                    "{\"type\":\"assistant\",\"effort\":\"medium\",\"perTurnEffort\":\"high\",\"requestedModel\":\"alias\","+
                    "\"message\":{\"model\":\"claude-fable-test\",\"stop_reason\":\"end_turn\"}}\n"+
                    "{\"type\":\"user\",\"effort\":\"low\",\"message\":{\"model\":\"grok-example\"}}\n");
                Save(child,"{\"type\":\"assistant\",\"perTurnEffort\":\"high\",\"message\":{\"model\":\"claude-haiku-test\","+
                    "\"content\":\""+new string('a',35000)+"\",\"stop_reason\":\"end_turn\"}}\n");
                Row r=find(id);
                Check(r.Model=="claude-fable-test" && r.Effort=="medium" && r.State=="完了","Claude observed reply");
                Check(!Row.FromSetting(r.ModelSource) && !Row.FromSetting(r.EffortSource),"observed source");
                r=find("agent-a");
                Check(r.Model=="claude-haiku-test" && r.Effort=="high" && Row.FromSetting(r.EffortSource),"large child answer");
                File.AppendAllText(main,"{\"type\":\"assistant\",\"thinkingDurationMs\":100,\"message\":{\"model\":\"claude-opus-test\","+
                    "\"content\":[{\"type\":\"thinking\",\"effort\":\"max\"}]}}\n");
                r=find(id);
                Check(r.Model=="claude-opus-test" && r.Effort=="","no inherited or inferred effort");
                File.AppendAllText(main,"{\"type\":\"assistant\",\"isApiErrorMessage\":true,\"requestedModel\":\"claude-alias\","+
                    "\"perTurnEffort\":\"max\",\"message\":{\"model\":\"<synthetic>\"}}\n");
                r=find(id);
                Check(r.Model=="claude-alias" && r.Effort=="max" && Row.FromSetting(r.ModelSource)
                    && Row.FromSetting(r.EffortSource),"request selection only");
                File.AppendAllText(main,"{\"type\":\"assistant\",\"effort\":\"not metadata\",\"message\":{\"model\":\"<synthetic>\"}}\n");
                r=find(id);
                Check(r.Model=="" && r.Effort=="","no old response or arbitrary text");

                Save(Path.Combine(work,"summary.json"),"{\"info\":{\"id\":\"build\"},\"current_model_id\":\"grok-alias\",\"reasoning_effort\":\"low\"}");
                Save(Path.Combine(work,"events.jsonl"),"{\"type\":\"turn_ended\",\"outcome\":\"completed\"}\n");
                r=find("build");
                Check(r.Model=="grok-alias" && r.Effort=="low" && Row.FromSetting(r.ModelSource)
                    && Row.FromSetting(r.EffortSource),"saved Grok selection");
                Save(history,"{\"type\":\"assistant\",\"model_id\":\"grok-test-build\",\"reasoning_effort\":\"high\"}\n"+
                    "{\"type\":\"reasoning\",\"model_id\":\"unused\",\"reasoning_effort\":\"max\"}\n"+
                    "{\"type\":\"user\",\"content\":\"assistant\",\"model_id\":\"not-a-reply\"}\n");
                r=find("build");
                Check(r.Model=="grok-test-build" && r.Effort=="high" && r.State=="完了","Grok actual model and effort");
                Check(!Row.FromSetting(r.ModelSource) && !Row.FromSetting(r.EffortSource),"Grok response sources");
                r.Effort="low";
                Check(find("build").Effort=="high","cache remains private");
                File.AppendAllText(history,"{\"type\":\"assistant\",\"model_id\":\"grok-next-build\"}\n");
                r=find("build");
                Check(r.Model=="grok-next-build" && r.Effort=="","new reply independent of events and summary");
                File.AppendAllText(history,"{\"type\":\"assistant\",\"model_id\":\"invalid data\",\"reasoning_effort\":\"private text\"}\n");
                r=find("build");
                Check(r.Model=="" && r.Effort=="","reject free text");
                Save(history,"{\"type\":\"user\",\"model_id\":\"grok-other\",\"reasoning_effort\":\"max\"}\n");
                Check(find("build").Effort=="low" && Row.FromSetting(find("build").ModelSource),"no response");
                Console.WriteLine("Claude and Grok reply metadata: "+checks+" offline checks passed.");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
