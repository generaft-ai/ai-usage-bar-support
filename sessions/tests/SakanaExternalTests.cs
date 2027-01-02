using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    internal static class SakanaExternalTests
    {
        const string Sql="winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_exec(IntPtr db,byte[] sql,IntPtr callback,IntPtr arg,IntPtr error);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);
        static int checks;
        static void Check(bool pass,string label)
        {
            if(!pass)throw new Exception("Sakana external: "+label);
            checks++;
        }
        static void Create(string path,string query)
        {
            IntPtr db=IntPtr.Zero;
            try{
                Check(sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,6,IntPtr.Zero)==0,"fixture open");
                Check(sqlite3_exec(db,Encoding.UTF8.GetBytes(query+"\0"),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)==0,"fixture data");
            }finally{if(db!=IntPtr.Zero)sqlite3_close(db);}
        }
        const string HermesSchema=@"
            CREATE TABLE sessions(id TEXT PRIMARY KEY,source TEXT DEFAULT 'cli',model TEXT,
               parent_session_id TEXT,started_at REAL DEFAULT 5,ended_at REAL,end_reason TEXT,
               billing_base_url TEXT,api_call_count INTEGER DEFAULT 1);
            CREATE TABLE messages(id INTEGER PRIMARY KEY,session_id TEXT,role TEXT,timestamp REAL,
               finish_reason TEXT,active INTEGER DEFAULT 1,compacted INTEGER DEFAULT 0);";
        static string Turn(string id,string result="stop")
        {
            return "INSERT INTO messages(session_id,role,timestamp,finish_reason) VALUES ('"+id+
                "','user',1,NULL),('"+id+"','assistant',2,'"+result+"');";
        }
        static byte[] Bytes(string file)
        {
            using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var bytes=new MemoryStream()){
                input.CopyTo(bytes);
                return bytes.ToArray();
            }
        }
        static void LiveWal(string root,DateTime now)
        {
            var home=Directory.CreateDirectory(Path.Combine(root,"live")).FullName;
            var db=Path.Combine(home,"state.db");
            IntPtr writer=IntPtr.Zero;
            try{
                Check(sqlite3_open_v2(Encoding.UTF8.GetBytes(db+"\0"),out writer,6,IntPtr.Zero)==0,
                    "WAL writer open");
                var init="PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;"+HermesSchema+
                    "INSERT INTO sessions(id,model) VALUES('one','fugu');"+Turn("one");
                Check(sqlite3_exec(writer,Encoding.UTF8.GetBytes(init+"\0"),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)==0,
                    "WAL fixture");
                var before=Bytes(db);
                var wal=Bytes(db+"-wal");
                var rows=SakanaExternal.ScanAt(home,null,now);
                Check(wal.Length>0 && rows.Count==1 && rows[0].Id.StartsWith(SakanaExternal.HermesPrefix),
                    "committed activity visible before checkpoint");
                Check(before.SequenceEqual(Bytes(db)) && wal.SequenceEqual(Bytes(db+"-wal")),
                    "reader preserves main database and WAL");
            }finally{if(writer!=IntPtr.Zero)sqlite3_close(writer);}
        }
        static string Answer(string chat,string id,string model="fugu-max",string parent="question",
            string finish="stop",string extra="",long time=2500)
        {
            return "INSERT INTO message VALUES ('"+id+"','"+chat+"','{\"role\":\"assistant\",\"parentID\":\""+
                parent+"\",\"modelID\":\""+model+"\",\"finish\":\""+finish+"\",\"time\":{\"completed\":"+time+"}"+extra+"}');";
        }
        // All fixtures live in a fresh test-only workspace, never the default homes.
        public static int Main()
        {
            var root=Path.Combine(Environment.CurrentDirectory,"external-"+Guid.NewGuid().ToString("N"));
            try{
                var h=Path.Combine(root,"hermes");
                var o=Path.Combine(root,"open code 測定");
                var db=Path.Combine(h,"state.db");
                var app=Path.Combine(o,"opencode.db");
                var epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
                var now=epoch.AddMinutes(1);
                Func<Row[]> load=()=>SakanaExternal.ScanAt(h,o,now).ToArray();
                Check(load().Length==0 && !Directory.Exists(root),"missing sources untouched");
                Directory.CreateDirectory(h);
                Directory.CreateDirectory(o);
                Create(db,HermesSchema+@"
                    INSERT INTO sessions(id,model,billing_base_url) VALUES
                    ('PRIVATE','fugu-max-v2.0',NULL),('api','custom','https://api.sakana.ai/v1/'),
                    ('bad-model','fugu-experimental',NULL),('bad-url','custom','https://api.sakana.ai.evil/v1'),
                    ('bad-path','custom','https://api.sakana.ai/v1?secret=x'),('no-question','fugu',NULL),
                    ('future','fugu',NULL),('reversed','fugu',NULL),('failed','fugu',NULL),('tool','fugu',NULL),
                    ('undone','fugu',NULL),('no-usage','fugu',NULL),('cron','fugu',NULL);
                    INSERT INTO sessions(id,model,parent_session_id) VALUES
                    ('child','fugu','api'),('orphan','fugu','unknown'),('continued','fugu','PRIVATE');
                    UPDATE sessions SET end_reason='compression',ended_at=4 WHERE id='PRIVATE';
                    UPDATE sessions SET api_call_count=0 WHERE id='no-usage';
                    UPDATE sessions SET source='cron' WHERE id='cron';
                    INSERT INTO messages(session_id,role,timestamp,finish_reason) VALUES
                    ('no-question','assistant',10,'stop'),('reversed','assistant',2,'stop'),
                    ('reversed','user',3,NULL),('future','user',4,NULL),('future','assistant',9999,'stop');"+
                    String.Concat(new[]{"PRIVATE","api","bad-model","bad-url","bad-path","child","orphan",
                        "undone","no-usage","cron"}.Select(x=>Turn(x)))+Turn("failed","error")+Turn("tool","tool_calls")+@"
                    UPDATE messages SET active=0 WHERE session_id='undone';
                    INSERT INTO messages(session_id,role,timestamp,finish_reason) VALUES
                    ('continued','user',5,NULL),('continued','assistant',7.625,'end_turn'),
                    ('continued','assistant',9,'error'),('PRIVATE','assistant',900,'stop');");
                var original=File.ReadAllBytes(db);
                var rows=load();
                Check(rows.Length==2 && rows[0].Utc==epoch.AddMilliseconds(7625) && rows[1].Utc==epoch.AddSeconds(2),
                    "Hermes verified user plus finished response, timestamp and compression grouping");
                Check(rows.All(x=>x.Provider=="Sakana" && x.Utc.Kind==DateTimeKind.Utc &&
                    Regex.IsMatch(x.Id,@"\Aexternal:hermes:[0-9A-F]{64}\z") && !(x.Title+x.Model+x.Detail).Contains("PRIVATE")),
                    "hashed Hermes identities, no raw IDs");
                Check(rows.Select(x=>x.Id).SequenceEqual(load().Select(x=>x.Id)) && original.SequenceEqual(File.ReadAllBytes(db))
                    && Directory.GetFiles(h).Length==1,"stable, read-only, no sidecars");
                Create(app,@"CREATE TABLE session(id TEXT PRIMARY KEY,parent_id TEXT);
                    CREATE TABLE message(id TEXT PRIMARY KEY,session_id TEXT,data TEXT);
                    INSERT INTO session VALUES('PRIVATE',NULL),('child','PRIVATE'),('other',NULL);
                    INSERT INTO message VALUES
                    ('question','PRIVATE','{""role"":""user"",""time"":{""created"":1000}}'),
                    ('question2','child','{""role"":""user"",""time"":{""created"":1000}}'),
                    ('question3','other','{""role"":""user"",""time"":{""created"":1000}}'),
                    ('broken','PRIVATE','bad json');"+
                    Answer("PRIVATE","a")+Answer("PRIVATE","b","sakana-namazu",time:3750)+
                    Answer("PRIVATE","c","custom",time:9500)+Answer("PRIVATE","d",time:999999)+
                    Answer("child","e",parent:"question2")+Answer("other","f")+
                    Answer("other","g",parent:"question3",extra:",\"error\":{\"name\":\"APIError\"}")+
                    Answer("other","h",parent:"question3",finish:"tool-calls")+
                    Answer("other","i","fugu-edited",parent:"question3")+
                    Answer("other","j",parent:"question3",time:500));
                var other=File.ReadAllBytes(app);
                rows=load();
                Check(rows.Length==3 && rows.Select(x=>x.Key).Distinct().Count()==3 &&
                    rows[1].Utc==epoch.AddMilliseconds(3750) && Regex.IsMatch(rows[1].Id,@"\Aexternal:opencode:[0-9A-F]{64}\z"),
                    "OpenCode parent, error, mixed-model and timestamp checks, no cross-client collision");
                Check(other.SequenceEqual(File.ReadAllBytes(app)) && Directory.GetFiles(o).Length==1,"OpenCode read-only");
                Check(SakanaExternal.ScanAt(h+@"\..\hermes",@"\\server\share",now).Count==0,"invalid paths");
                File.WriteAllBytes(db+"-journal",new byte[]{1});
                Check(load().Length==1,"skip active rollback journal");
                File.Delete(db+"-journal");
                File.WriteAllBytes(app+"-wal",new byte[]{1});
                Check(load().Length==2 && !File.Exists(app+"-shm"),"never create missing WAL sidecar");
                File.Delete(app+"-wal");
                File.WriteAllText(app,"invalid database");
                Check(load().Length==2,"damaged external source isolated");
                LiveWal(root,now);
                Console.WriteLine("Sakana external: "+checks+" checks passed");
                return 0;
            }catch(Exception e){
                Console.Error.WriteLine("Sakana external checks: "+checks+" "+e.GetType().Name+" "+e.Message);
                return 1;
            }finally{
                if(Directory.Exists(root))Directory.Delete(root,true);
            }
        }
    }
}
