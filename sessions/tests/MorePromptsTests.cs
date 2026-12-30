using System;
using System.IO;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    internal static class MorePromptsTests
    {
        static int checks;
        static void Check(bool pass,string name)
        {
            if(!pass) throw new Exception(name);
            checks++;
        }
        static void Put(string file,params string[] lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file,lines.Select(s=>s.Replace('\'','"')),new UTF8Encoding(true));
        }
        static int Main()
        {
            string x=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture-"+Guid.NewGuid().ToString("N"));
            string cli=Path.Combine(x,"kimi"), sakana=Path.Combine(x,"s");
            try
            {
                Func<Row,PromptItem[]> read=r=>MorePrompts.ReadAt(r,x,cli,sakana).ToArray();
                var ag=new Row{Provider="Antigravity",Id=Guid.NewGuid().ToString("D")};
                var expected=new DateTime(2024,1,1,0,0,0,DateTimeKind.Utc);
                string item="{'display':'sample','workspace':'local','conversationId':'"+ag.Id+"','timestamp':1704067200000}";
                Put(Path.Combine(x,".gemini","antigravity-cli","history.jsonl"),
                    item,item.Replace("sample","/usage"),item.Replace("sample","").Replace("workspace","name"),
                    item.Replace("sample","wrong").Replace(ag.Id,Guid.NewGuid().ToString("D")),
                    item.Replace("1704067200000","1704067200"),item.Replace("timestamp","createdAt"),
                    item.Replace("display","title"),item.Replace("{","{'type':'slash_command',"),
                    item.Replace("1704067200000","4102444800000"),"{","not json");
                var result=read(ag);
                Check(result.Length==1 && result[0].Text=="sample","AG typed inputs only");
                Check(result[0].Session==ag.Id && result[0].Provider==ag.Provider && result[0].Utc==expected,"AG association and time");
                var kc=new Row{Provider="Kimi",Id="cli:session_01"};
                string dir=Path.Combine(cli,"sessions","workspace","session_01");
                string state=Path.Combine(dir,"state.json");
                Put(state,"{'lastPrompt':'exclude this','updatedAt':1704067200000}");
                string km="{'type':'turn.prompt','agentId':'main','origin':{'kind':'user'},'time':1704067200000,"+
                    "'input':[{'type':'text','text':'一'},{'type':'image','text':'image'},{'type':'text','text':'二'}]}";
                Put(Path.Combine(dir,"agents","main","wire.jsonl"),
                    km,km.Replace("'user'","'cron'"),km.Replace("'main'","'agent-0'"),
                    km.Replace("'origin'","'source'"),km.Replace("'time'","'updatedAt'"),
                    km.Replace("'turn.prompt'","'turn.reply'"),km.Replace("'text'","'thought'"));
                Put(Path.Combine(dir,"agents","agent-0","wire.jsonl"),km);
                var user=read(kc);
                Check(user.Length==1 && user[0].Text=="一\n二" && user[0].Utc==expected && user[0].Session==kc.Id,"Kimi human prompt");
                Check(!read(new Row{Provider="Kimi",Id="desktop:"+ag.Id}).Any(),"desktop metadata is not history");
                Put(state,"{'forkedFrom':'old'}");
                Check(!read(kc).Any(),"fork excluded");
                Put(state,"{'archived':true}");
                Check(!read(kc).Any(),"archive excluded");
                Put(state,"{}");
                Put(Path.Combine(cli,"sessions","second","session_01","state.json"),"{}");
                Check(!read(kc).Any(),"ambiguous workspace");
                var sa=new Row{Provider="Sakana",Id="synthetic-id"};
                string msg="{'type':'message','role':'user','ts':1704067200000,'content':'hello'}";
                Put(Path.Combine(sakana,"sessions",sa.Id+".jsonl"),
                    msg,msg.Replace("user","assistant"),msg.Replace("user","tool"),msg.Replace("ts","updated_at"),
                    msg.Replace("message","queue"),msg.Replace("message","turn_failed"),msg.Replace("content","title"),
                    msg.Replace("{","{'author':'subagent',"),msg.Replace("{","{'is_cmd':true,"),
                    msg.Replace("{","{'tool_call_id':'tool1',"),msg.Replace("hello",new String('a',2200000)),
                    msg.Replace("hello","hello2"));
                var direct=read(sa);
                Check(direct.Length==2 && direct[0].Utc==expected && direct[1].Text=="hello2","Sakana transcript and long line");
                Check(!read(new Row{Provider="Sakana",Id="../traversal"}).Any(),"traversal");
                Check(!read(new Row{Provider="Sakana",Id="A:alternate"}).Any(),"streams");
                Check(!read(new Row{Provider="Kimi",Id="cli:..\\other"}).Any(),"invalid Kimi id");
                Check(!read(new Row{Provider="Codex",Id=ag.Id}).Any(),"unrelated provider");
                Console.WriteLine("MorePrompts synthetic checks passed: "+checks);
                return 0;
            }
            catch(Exception e) {Console.WriteLine("Failure after "+checks+" checks: "+e.GetType().Name); return 1;}
            finally
            {
                if(Directory.Exists(x) && Path.GetDirectoryName(Path.GetFullPath(x))==AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'))
                    Directory.Delete(x,true);
            }
        }
    }
}
