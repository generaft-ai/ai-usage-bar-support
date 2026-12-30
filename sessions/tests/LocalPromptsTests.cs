using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal static class LocalPromptsTests
    {
        static string J(object value) { return new JavaScriptSerializer().Serialize(value); }
        static void Put(string path,params string[] lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path,lines,new UTF8Encoding(false));
        }
        static void Check(bool pass,string label) { if (!pass) throw new Exception(label); }
        const string Early="2025-02-01T02:03:04.100Z", Late="2025-02-01T02:03:05.123456789Z";
        static string Codex(string id,string client,string body,string stamp)
        {
            return J(new { type="event_msg",timestamp=stamp,payload=new { type="item_completed",thread_id=id,
                item=new { type="UserMessage",client_id=client,content=new object[] {
                    new { type="text", text=body },new { type="local_image",path="skip" } } } } });
        }
        static string Claude(string id,string prompt,object body,string origin,bool meta)
        {
            return J(new { type="user",sessionId=id,promptId=prompt,timestamp=Early,isMeta=meta,turnOrigin=origin,
                message=new { role="user",content=body } });
        }
        static string Grok(string id,string text,bool shell)
        {
            return J(new { timestamp=Early,session_id=id,prompt=text,is_bash=shell });
        }
        static string Update(string id,string text)
        {
            return J(new { method="session/update",@params=new { sessionId=id,update=new {
                sessionUpdate="user_message_chunk",content=new { type="text",text=text } } } });
        }
        public static void Main(string[] args)
        {
            // Optional local check: provider and ID pairs from stdin. Never print text or IDs.
            if (args.Contains("--counts"))
            {
                string provider;
                while ((provider=Console.ReadLine())!=null)
                {
                    var row=new Row { Provider=provider,Id=Console.ReadLine() };
                    var list=LocalPrompts.Read(row).ToArray();
                    Console.WriteLine("count={0}, valid={1}",list.Length,list.All(i=>i.Provider==row.Provider &&
                        i.Session==row.Id && i.Utc.Kind==DateTimeKind.Utc && !String.IsNullOrWhiteSpace(i.Text)));
                }
                return;
            }
            string root=Path.Combine(Environment.CurrentDirectory,"fixture-"+Guid.NewGuid().ToString("N"));
            string id=Guid.NewGuid().ToString(),other=Guid.NewGuid().ToString();
            try
            {
                var row=new Row { Provider="Codex", Id=id };
                string path=Path.Combine(root,"sessions","2025","02","01","rollout-2025-02-01T02-03-04-"+id+"_"+other+".jsonl");
                string meta=J(new { type="session_meta",payload=new {id=id,source="vscode",thread_source="user"} });
                Put(path,meta,new string('x',1050000),"{",
                    Codex(id,"later","# Files mentioned by the user:\nattachment\n## My request:\nsecond",Late),
                    Codex(id,"first","first",Early),Codex(id,"first","first",Early),
                    Codex(id,null,"auto",Early),Codex(id,"uncertain","unknown","not a time"),
                    Codex(other,"wrong","foreign",Early),Codex(id,"env","<environment_context>ignored",Early),
                    J(new { type="response_item",timestamp=Early,payload=new { role="user", content="not a send" } }));
                var codex=LocalPrompts.ReadAt(row,root).ToArray();
                Check(codex.Length==2 && codex[0].Text=="first" && codex[1].Text=="second","Codex explicit sends and order");
                Check(!LocalPrompts.ReadAt(new Row{Provider="Codex",Id=other},root).Any(),"secondary UUID");
                Put(path,J(new { type="session_meta",payload=new { id=id,source="cli",parent_thread_id=other } }),Codex(id,"child","task",Early));
                Check(!LocalPrompts.ReadAt(row,root).Any(),"child agent");
                Put(path,meta,J(new { type="event_msg",timestamp=Early,payload=new {type="user_message",message="legacy"} }));
                Check(LocalPrompts.ReadAt(row,root).Single().Text=="legacy","legacy event");
                row.Provider="Claude Code";
                Put(Path.Combine(root,"projects","sample",id+".jsonl"),
                    Claude(id,"a","<command-name>ignore","human",false),
                    Claude(id,"b",new[]{new{type="tool_result",text="ignore"}},"human",false),
                    Claude(id,"c","meta","human",true),Claude(id,"d","auto","sdk",false),
                    Claude(other,"e","foreign","human",false),Claude(id,"f","real","human",false));
                Check(LocalPrompts.ReadAt(row,root).Single().Text=="real","Claude direct turns");
                row.Provider="Grok";
                string project=Path.Combine(root,"sessions","demo");
                string summary=Path.Combine(project,id,"summary.json");
                Put(summary,J(new {info=new {id=id},session_kind="worktree"}));
                Put(Path.Combine(project,id,"updates.jsonl"),Update(id,"direct"),Update(id,"shell"),Update(other,"other"));
                Put(Path.Combine(project,"prompt_history.jsonl"),Grok(id,"draft",false),Grok(id,"shell",true),
                    Grok(id,"direct",false),Grok(id,"direct",false),Grok(id,"other",false));
                Check(LocalPrompts.ReadAt(row,root).Single().Text=="direct","Grok outgoing match");
                Put(summary,J(new {info=new {id=id},session_kind="headless"}));
                Check(!LocalPrompts.ReadAt(row,root).Any(),"headless");
                row.Id="..\file";
                Check(!LocalPrompts.ReadAt(row,root).Any(),"id validation");
                row.Id=id; row.Provider="Other";
                Check(!LocalPrompts.ReadAt(row,root).Any(),"provider validation");
                Console.WriteLine("Local prompt fixtures passed");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
