using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;

namespace UsageSessions
{
    // Synthetic projects only. Never call Scan() against the user's home.
    internal static class SakanaSessionTests
    {
        const string Sql="winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_exec(IntPtr db,byte[] sql,IntPtr callback,IntPtr arg,IntPtr error);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);
        static int checks;
        static void Check(bool pass,string name)
        {
            if (!pass) throw new Exception("Sakana: "+name);
            checks++;
        }
        static void Index(string path,string sql)
        {
            IntPtr db=IntPtr.Zero;
            try
            {
                Check(sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,6,IntPtr.Zero)==0,"fixture open");
                Check(sqlite3_exec(db,Encoding.UTF8.GetBytes(sql+"\0"),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)==0,"fixture data");
            }
            finally { if (db!=IntPtr.Zero) sqlite3_close(db); }
        }
        const long Time=1800000000000L;
        static string Item(string fields,long delta=0)
        {
            return "{\"ts\":"+(Time+delta)+","+fields+"}\n";
        }
        static string Message(string role,long delta=0)
        {
            return Item("\"type\":\"message\",\"role\":\""+role+"\",\"content\":\"PRIVATE_TEXT\"",delta);
        }
        static string Event(string type){
            return "{\"id\":\"PRIVATE_ID\",\"sender_id\":\"PRIVATE_AGENT\",\"msg\":{\"type\":\""+type+
                "\",\"message\":\"PRIVATE_ERROR\"}}\n";
        }
        public static int Main()
        {
            try { Test(); return 0; }
            catch (Exception error)
            {
                Console.Error.WriteLine("Sakana checks passed before failure: "+checks);
                Console.Error.WriteLine(error.GetType().FullName+" "+error.Message);
                return 1;
            }
        }
        // New local history, independent of the user's profile and of the preview.
        static void FirstReport(string root)
        {
            string home=Path.Combine(root,"first-use");
            Directory.CreateDirectory(home);
            string db=Path.Combine(home,"sessions.db");
            var now=DateTime.UtcNow.AddMinutes(-2);
            long ms=(long)(now-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds;
            Func<UsageReport> load=()=>{
                var snap=new Snapshot{Rows=SakanaSessions.ScanAt(home,now),Loaded=now.ToLocalTime()};
                return UsageReport.Build(snap,now.ToLocalTime(),false,null,false);
            };
            Index(db,"CREATE TABLE sessions(id TEXT PRIMARY KEY,project TEXT,model TEXT,turns INTEGER,updated_at INTEGER,title TEXT);");
            Check(load().Current.Count==0,"empty database starts at zero");
            Check(UsageReport.Demo().Current.Count>0 && load().Current.Count==0,"sample stays separate");
            var project=home.Replace("'","''");
            Index(db,"INSERT INTO sessions VALUES('first','"+project+"','fugu',1,"+ms+",'PRIVATE_TITLE');");
            var before=File.ReadAllBytes(db);
            var first=load();
            Check(!first.Sample && !first.Team && !first.Partial && first.Current.Count==1 &&
                first.Providers.Single().Name=="Sakana","first record appears in personal report");
            Check(load().Current.Count==1 && before.SequenceEqual(File.ReadAllBytes(db)),"repeat reads do not change or double count data");
            Index(db,"UPDATE sessions SET turns=2; INSERT INTO sessions VALUES('second','"+project+"','fugu',1,"+ms+",'PRIVATE_TITLE');");
            Check(load().Current.Count==2,"two conversations, not three turns");
        }
        static void Test()
        {
            var now=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(Time);
            string root=Path.Combine(Environment.CurrentDirectory,"sakana-test-"+Guid.NewGuid().ToString("N"));
            string home=Path.Combine(root,".sakana");
            string logs=Path.Combine(home,"sessions"), db=Path.Combine(home,"sessions.db");
            string project=Path.Combine(root,"PRIVATE_PROJECT_作業");
            string sub=Path.Combine(project,".sakana","sessions");
            string id="1800000000000-abcdef12";
            try
            {
                FirstReport(root);
                Check(SakanaSessions.ScanAt(home,now).Count==0 && !Directory.Exists(home),"no local data");
                Check(SakanaSessions.ScanAt(@"\\server\not-a-drive",now).Count==0,"UNC rejected");
                Directory.CreateDirectory(logs);
                Directory.CreateDirectory(sub);
                File.WriteAllText(Path.Combine(logs,"skip.events.jsonl"),Message("user"));
                File.WriteAllText(Path.Combine(logs,"setup.jsonl"),Message("system"));
                File.WriteAllText(Path.Combine(sub,"unlisted.jsonl"),Message("user"));
                File.WriteAllText(Path.Combine(logs,"future.jsonl"),Message("user",120001));
                File.WriteAllText(Path.Combine(logs,"bad.jsonl"),"{\"type\":\"message\",\"ts\":\"private\"}");
                Check(SakanaSessions.ScanAt(home,now).Count==0,"skip side logs, unrelated projects and malformed timestamps");
                File.Delete(Path.Combine(logs,"future.jsonl"));
                string work=Path.Combine(logs,id+".jsonl");
                File.WriteAllText(work,Message("user"),new UTF8Encoding(true));
                var a=SakanaSessions.ScanAt(home,now).Single();
                Check(a.Provider=="Sakana" && a.Id==id && a.State=="作業中" && a.Utc==now,"user signal, BOM and ms");
                Check(SakanaSessions.ScanAt(home,now.AddMinutes(6)).Single().State=="不明","cached activity expires");
                File.AppendAllText(work,Item("\"type\":\"message\",\"role\":\"assistant\",\"tool_calls\":[{\"arguments\":\"PRIVATE_DATA\"}]"));
                Check(SakanaSessions.ScanAt(home,now).Single().State=="作業中","pending tool");
                File.AppendAllText(work,Message("assistant")+"\n{");
                Check(SakanaSessions.ScanAt(home,now).Single().State=="待機","reply and partial final line");
                File.AppendAllText(work,"\n"+Item("\"type\":\"token_usage\",\"context_tokens\":95,\"context_window\":100"));
                a=SakanaSessions.ScanAt(home,now).Single();
                Check(a.State=="待機" && !a.Detail.Contains("95"),"token counts are not account usage");
                File.AppendAllText(work,Item("\"type\":\"turn_failed\",\"message\":\"PRIVATE_ERROR\""));
                Check(SakanaSessions.ScanAt(home,now).Single().State=="要確認","failure");
                string side=Path.ChangeExtension(work,"events.jsonl");
                File.WriteAllText(work,Message("user"));
                File.SetLastWriteTimeUtc(work,now);
                File.WriteAllText(Path.Combine(logs,"orphan.events.jsonl"),Event("turn_complete"));
                File.WriteAllText(side,Event("turn_complete"));
                File.SetLastWriteTimeUtc(side,now.AddSeconds(-5));
                Check(SakanaSessions.ScanAt(home,now).Single().State=="作業中","old side log and orphan ignored");
                File.WriteAllText(work,Item("\"type\":\"token_usage\""));
                File.SetLastWriteTimeUtc(work,now);
                Check(SakanaSessions.ScanAt(home,now).Single().State=="待機","usage alone is not a success event");
                int offset=0;
                foreach(var pair in new[]{"turn_started 作業中","agent_message_delta 作業中","turn_complete 完了",
                    "turn_aborted 中断","error 要確認","turn_started 作業中"}){
                    var parts=pair.Split(' ');
                    File.AppendAllText(side,Event(parts[0]));
                    var seen=now.AddSeconds(++offset);
                    File.SetLastWriteTimeUtc(side,seen);
                    var item=SakanaSessions.ScanAt(home,now).Single();
                    Check(item.State==parts[1] && item.Utc==seen && !(item.Title+item.Detail+item.Model).Contains("PRIVATE"),
                        "native event "+parts[0]);
                }
                Check(SakanaSessions.ScanAt(home,now.AddMinutes(7)).Single().State=="不明","event activity expires");
                File.WriteAllText(side,"{\"msg\":{\"type\":\"turn_complete\"}}\n");
                File.SetLastWriteTimeUtc(side,now.AddSeconds(8));
                Check(SakanaSessions.ScanAt(home,now).Single().State=="待機","unverified event shape");
                File.Delete(side);
                File.WriteAllText(Path.Combine(sub,id+".jsonl"),new string('x',150000)+"\n"+Message("user",100));
                File.WriteAllText(Path.Combine(sub,"active.jsonl"),Message("tool",50));
                File.WriteAllText(db,"not a database");
                Check(SakanaSessions.ScanAt(home,now).Single().Id==id,"corrupt DB fallback");
                File.Delete(db);
                string p=project.Replace("'","''");
                Index(db,"CREATE TABLE sessions(id TEXT PRIMARY KEY,project TEXT,model TEXT,turns INTEGER,updated_at INTEGER,title TEXT);"+
                    "INSERT INTO sessions VALUES('"+id+"','"+p+"','fugu-max',2,"+Time+",'PRIVATE_TITLE');"+
                    "INSERT INTO sessions VALUES('missing','"+p+"','PRIVATE_MODEL',1,"+Time+",'PRIVATE_TITLE');"+
                    "INSERT INTO sessions VALUES('empty','"+p+"','fugu',0,"+Time+",'PRIVATE_TITLE');"+
                    "INSERT INTO sessions VALUES('active','"+p+"','fugu-ultra[1m]',1,"+Time+",'PRIVATE_TITLE');"+
                    "INSERT INTO sessions VALUES('../escape','"+p+"','fugu',1,"+Time+",'PRIVATE_TITLE');"+
                    "INSERT INTO sessions VALUES('traversal','"+p+@"\..\PRIVATE_PROJECT_作業','fugu',1,"+Time+",'PRIVATE_TITLE');");
                File.WriteAllText(Path.Combine(sub,"traversal.jsonl"),Message("user"));
                byte[] before=File.ReadAllBytes(db);
                var rows=SakanaSessions.ScanAt(home,now);
                Check(rows.Count==4 && rows.Select(x=>x.Id).Distinct().Count()==4,"dedupe and ignore empty or unsafe IDs");
                Check(rows[0].Id==id && rows[0].State=="作業中" && rows[0].Model=="fugu-max" && rows[0].Utc==now.AddMilliseconds(100),"newest project log wins");
                Check(rows.Single(x=>x.Id=="active").Model=="fugu-ultra[1m]","model suffix");
                Check(rows.Single(x=>x.Id=="missing").State=="不明","index-only fallback");
                Check(rows.Single(x=>x.Id=="traversal").State=="不明","untrusted path ignored");
                Check(rows.All(x=>!(x.Title+x.Model+x.Detail).Contains("PRIVATE")),"private contents never shown");
                Check(before.SequenceEqual(File.ReadAllBytes(db)),"read-only index");
                Check(rows.All(x=>x.Effort==""),"legacy sessions have no effort");
                Index(db,"ALTER TABLE sessions ADD COLUMN reasoning_effort TEXT DEFAULT '';"+
                    "UPDATE sessions SET reasoning_effort='high' WHERE id='active';"+
                    "UPDATE sessions SET reasoning_effort='PRIVATE_EFFORT' WHERE id='missing';");
                var levels=SakanaSessions.ScanAt(home,now);
                var high=levels.Single(x=>x.Id=="active");
                Check(high.Effort=="high" && high.Model=="fugu-ultra[1m]" && Row.FromSetting(high.EffortSource),"model and saved effort");
                Check(levels.Single(x=>x.Id=="missing").Effort=="","reject unknown value");
                string settings=Path.Combine(root,"local-settings");
                Func<Row[]> extra=()=>SakanaSessions.ScanExtraIn(settings,now).ToArray();
                Check(extra().Length==0,"no optional source on first use");
                foreach(string choice in new[]{project,Path.Combine(project,".sakana"),sub}){
                    SakanaSessions.SetExtraFolderIn(settings,choice);
                    var projectRows=extra();
                    Check(projectRows.Length==4 && projectRows.Any(x=>x.Id=="unlisted") &&
                        projectRows.All(x=>x.Provider=="Sakana" && !x.Title.Contains("PRIVATE")),"opt-in project only");
                }
                string setting=Directory.GetFiles(settings).Single();
                Check(!Encoding.UTF8.GetString(File.ReadAllBytes(setting)).Contains("PRIVATE") &&
                    Desk.Unseal(File.ReadAllBytes(setting)).EndsWith(sub,StringComparison.OrdinalIgnoreCase),"DPAPI path only");
                SakanaSessions.SetExtraFolderIn(settings,home);
                Check(extra().Length==1 && extra()[0].Id==id && extra()[0].Utc==now,"ignore unrelated projects in optional index");
                foreach(string invalid in new[]{@"\\server\not-local",root+@"\..\not-a-folder",settings,
                    Path.Combine(root,"missing"),Path.Combine(sub,"active.jsonl")}){
                    bool rejected=false;
                    try{SakanaSessions.SetExtraFolderIn(settings,invalid);}catch(ArgumentException){rejected=true;}
                    Check(rejected && extra().Length==1,"invalid folder leaves previous selection intact");
                }
                var moved=Path.Combine(home,"moved");
                Directory.Move(logs,moved);
                Check(extra().Length==0,"missing directory");
                Directory.Move(moved,logs);
                Check(extra().Length==1,"directory returned");
                File.WriteAllBytes(setting,Desk.Seal("unrelated\n"+logs));
                Check(extra().Length==0,"unrelated sealed data");
                File.WriteAllText(setting,"damaged");
                Check(extra().Length==0,"corrupt setting");
                SakanaSessions.SetExtraFolderIn(settings,"");
                Check(!File.Exists(setting) && extra().Length==0 && File.Exists(work),"disconnect without deleting history");
                Console.WriteLine("Sakana Code: "+checks+" fixture checks passed");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
