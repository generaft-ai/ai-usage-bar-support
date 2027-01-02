using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal static class SakanaActivityTests
    {
        const string Library="winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_exec(IntPtr db,byte[] query,IntPtr callback,IntPtr arg,IntPtr error);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);

        static int checks;
        const string A="1800000000000-aabbccdd",B="1800000000011-a01bbccd";
        const long Ms=1800000000000L;
        static readonly DateTime Now=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(Ms+9999);
        static void Check(bool valid,string label)
        {
            if(!valid)throw new Exception("Sakana activity: "+label);
            checks++;
        }
        static void Index(string path,string query)
        {
            IntPtr db=IntPtr.Zero;
            try{
                Check(sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,6,IntPtr.Zero)==0,"fixture open");
                Check(sqlite3_exec(db,Encoding.UTF8.GetBytes(query+"\0"),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)==0,"fixture schema");
            }finally{if(db!=IntPtr.Zero)sqlite3_close(db);}
        }
        static void NativeIndex(string root,string project,Row[] discovered)
        {
            // SakanaAI/SakanaCode core/src/session/store.rs, schema after V2.
            var home=Directory.CreateDirectory(Path.Combine(root,"native")).FullName;
            var db=Path.Combine(home,"sessions.db");
            Index(db,"CREATE TABLE sessions(id TEXT PRIMARY KEY,project TEXT NOT NULL,ui_kind TEXT,"+
                "title TEXT NOT NULL DEFAULT '',name TEXT,model TEXT NOT NULL DEFAULT '',"+
                "reasoning_effort TEXT NOT NULL DEFAULT '',turns INTEGER NOT NULL DEFAULT 0,"+
                "created_at INTEGER NOT NULL,updated_at INTEGER NOT NULL,name_is_manual INTEGER NOT NULL DEFAULT 0);"+
                "INSERT INTO sessions(id,project,ui_kind,title,model,turns,created_at,updated_at) VALUES('"+
                A+"','"+project.Replace("'","''")+"','cli','PRIVATE_TITLE','fugu-max',2,"+Ms+","+(Ms+7)+"),"+
                "('1800000000011-fbcff001','unused','cli','','fugu',0,"+Ms+","+Ms+");");
            var original=new Snapshot{Rows=SakanaSessions.ScanAt(home,Now)};
            var view=UsageReport.WithLocalHistory(original,discovered);
            var latest=Activity.Latest(view,Now).ToList();
            Check(original.Rows.Count==1 && !original.Rows.Single().Title.Contains("PRIVATE") &&
                latest.Count==2 && latest.Single(x=>x.Id==A).Utc==Now.AddMilliseconds(125-9999),
                "current native schema, empty chats ignored and latest wins only in the report");
        }
        static string Line(string role,int offset=0,string extra="")
        {
            return "{\"type\":\"message\",\"ts\":"+(Ms+offset)+",\"role\":\""+role+"\",\"content\":\"PRIVATE_TEXT\""+extra+"}\n";
        }
        static string Store(string root)
        {
            return Directory.CreateDirectory(Path.Combine(root,".sakana","sessions")).FullName;
        }
        // Synthetic fixtures only. Never call the user's Scan() from this suite.
        public static int Main()
        {
            var root=Path.Combine(Environment.CurrentDirectory,"sakana-activity-"+Guid.NewGuid().ToString("N"));
            try{
                var codex=Directory.CreateDirectory(Path.Combine(root,"codex")).FullName;
                var claude=Path.Combine(root,"claude");
                var settings=Path.Combine(root,"settings");
                var p=Path.Combine(root,"PRIVATE_'作業"); var q=Path.Combine(root,"project2");
                var first=Path.Combine(Store(p),A+".jsonl");
                var second=Path.Combine(Store(q),B+".jsonl");
                Func<Row[]> load=()=>SakanaActivity.ScanAt(codex,claude,new string[0],settings,Now).ToArray();
                File.WriteAllText(first,Line("user")+Line("assistant",5)+Line("user",6)+Line("assistant",7));
                File.WriteAllText(second,Line("user",11,",\"author\":null")+Line("assistant",12));
                Check(load().Length==0 && !Directory.Exists(settings),"no recursive discovery or writes");
                var db=Path.Combine(codex,"state_5.sqlite");
                string project=@"\\?\"+p.Replace("'","''");
                Index(db,"CREATE TABLE threads(cwd TEXT,updated_at INTEGER);"+
                    "INSERT INTO threads VALUES('"+project+"',1),('"+project+"',2);");
                var before=File.ReadAllBytes(db);
                var item=load().Single();
                Check(item.Id==A && item.Provider=="Sakana" && item.Utc==Now.AddMilliseconds(7-9999) &&
                    item.Utc.Kind==DateTimeKind.Utc,"one conversation across multiple turns and duplicate roots");
                Check(!(item.Id+item.Title+item.Detail+item.Model).Contains("PRIVATE") &&
                    before.SequenceEqual(File.ReadAllBytes(db)),"privacy and read-only metadata");
                var meta=Directory.CreateDirectory(Path.Combine(claude,"sessions")).FullName;
                var session=Path.Combine(meta,"42.json");
                File.WriteAllText(session,new JavaScriptSerializer().Serialize(new{cwd=q,sessionId="test",nested=new{cwd=p}}));
                Check(load().Length==2 && load()[0].Id==B,"Claude workspace and explicit null author");
                var logs=Store(q);
                File.WriteAllText(Path.Combine(logs,A+".jsonl"),Line("user",3)+Line("assistant",125));
                File.WriteAllText(Path.Combine(logs,A+".events.jsonl"),Line("user",190));
                File.WriteAllText(Path.Combine(logs,"1800000000044-a0000022.jsonl"),Line("user",10,",\"author\":\"sub-agent\"")+Line("assistant",99));
                File.WriteAllText(Path.Combine(logs,"1800000000044-a0000023.jsonl"),Line("tool",30)+Line("assistant",31)+
                    "{\"type\":\"token_usage\",\"ts\":"+Ms+"}\n");
                File.WriteAllText(Path.Combine(logs,"1800000000044-a0000024.jsonl"),
                    "{\"type\":\"queue\",\"ts\":"+Ms+",\"message\":{\"type\":\"message\",\"role\":\"user\"}}\n"+Line("user",300000));
                File.WriteAllText(Path.Combine(logs,"1800000000044-a0000025.jsonl"),
                    Line("user",30,",\"author\":false")+Line("user",35,",\"role\":\"user\"")+
                    "{\"type\":\"message\",\"ts\":"+Ms+",\"role\":\"user\"");
                File.WriteAllText(Path.Combine(logs,"custom.jsonl"),Line("user"));
                var rows=load();
                Check(rows.Length==2 && rows.First().Id==A && rows.First().Utc==Now.AddMilliseconds(125-9999),
                    "dedupe and reject side logs, subagents, requests, malformed input and custom auto IDs");
                NativeIndex(root,p,rows);
                File.WriteAllText(second,Line("user",11)+new string('x',700000)+"\n"+Line("assistant",215)+"{");
                Check(load().First().Id==B && load().First().Utc==Now.AddMilliseconds(215-9999),"large transcript head and tail");
                File.WriteAllText(second,Line("user",11).Replace("PRIVATE_TEXT",new string('z',10000))+Line("assistant",216));
                Check(load().First().Id==B,"skip long message content");
                File.Delete(session);
                Check(load().Length==1 && load()[0].Id==A,"removed workspaces drop from cache");
                SakanaSessions.SetExtraFolderIn(settings,q);
                Check(load().Length==3 && load().Any(r=>r.Id=="custom"),"selected folder with confirmed user input");
                SakanaSessions.SetExtraFolderIn(settings,"");
                Check(load().Length==1 && File.Exists(second),"disconnect keeps original data");
                File.Delete(db);
                Check(SakanaActivity.ScanAt(codex,claude,new[]{root+@"\project2\..\project2", @"\\server\share"},
                    settings,Now).Count==0,"traversal and nonlocal paths ignored");
                Console.WriteLine("Sakana activity: "+checks+" checks passed");
                return 0;
            }catch(Exception e){
                Console.Error.WriteLine("Sakana activity checks: "+checks+" "+e.GetType().Name+" "+e.Message);
                return 1;
            }finally{
                if(Directory.Exists(root))Directory.Delete(root,true);
            }
        }
    }
}
