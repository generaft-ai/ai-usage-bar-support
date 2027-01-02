using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace UsageSessions
{
    // Report-only observations. An external client does not establish which
    // account paid for the conversation. Never read credentials or chat text.
    internal static class SakanaExternal
    {
        internal const string HermesPrefix="external:hermes:",OpenCodePrefix="external:opencode:";
        const string Sql="winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db,byte[] query,int bytes,out IntPtr cursor,IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_bind_double(IntPtr cursor,int index,double value);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr cursor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text16(IntPtr cursor,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern double sqlite3_column_double(IntPtr cursor,int col);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr cursor);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);

        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        const string Models=@"('fugu','fugu-max','fugu-max-v1.0','fugu-max-v2.0','fugu-ultra',
            'fugu-ultra-v1.0','fugu-ultra-v1.1','fugu-cyber','sakana-namazu')";
        // Hermes Agent's model and billing fields describe a session, not
        // individual messages. A /model switch may change these labels.
        // Follow explicit compression continuations only. Omit other children
        // and orphans. An undone turn has active=0 AND compacted=0.
        const string Hermes=@"
            WITH RECURSIVE chain(id,root,depth) AS (
                SELECT id,id,0 FROM sessions
                 WHERE parent_session_id IS NULL AND typeof(id)='text'
                   AND length(id) BETWEEN 1 AND 200 AND instr(id,char(0))=0
                   AND source NOT IN ('subagent','delegate','cron')
                UNION ALL
                SELECT child.id,chain.root,chain.depth+1
                  FROM chain JOIN sessions p ON p.id=chain.id
                  JOIN sessions child ON child.parent_session_id=p.id
                 WHERE chain.depth<64 AND p.end_reason='compression'
                   AND child.started_at>=p.ended_at AND child.source=p.source
            )
            SELECT chain.root, max(a.timestamp)
              FROM chain JOIN sessions s ON s.id=chain.id
              JOIN messages a ON a.session_id=s.id
             WHERE s.api_call_count>0 AND (lower(s.model) IN "+Models+@"
                OR s.billing_base_url COLLATE BINARY IN ('https://api.sakana.ai','https://api.sakana.ai/',
                                                         'https://api.sakana.ai/v1','https://api.sakana.ai/v1/'))
               AND a.role='assistant' AND a.finish_reason IN ('stop','end_turn')
               AND (a.active=1 OR a.compacted=1)
               AND typeof(a.timestamp) IN ('integer','real') AND a.timestamp>0 AND a.timestamp<=?1
               AND EXISTS (SELECT 1 FROM messages u WHERE u.session_id=a.session_id AND u.role='user'
                   AND (u.active=1 OR u.compacted=1) AND typeof(u.timestamp) IN ('integer','real')
                   AND u.timestamp>0 AND u.timestamp<=a.timestamp AND u.id<a.id)
             GROUP BY chain.root";

        // OpenCode message.data contains message metadata; actual message
        // parts live in a different table. Select only the session ID and
        // success timestamp, pairing each answer with its own user parent.
        const string OpenCode=@"
            WITH meta AS NOT MATERIALIZED (
                SELECT id,session_id,CASE WHEN json_valid(data) THEN data ELSE '{}' END AS info
                  FROM message
            )
            SELECT s.id,max(json_extract(a.info,'$.time.completed'))
              FROM session s JOIN meta a ON a.session_id=s.id
              JOIN meta u ON u.session_id=s.id AND u.id=json_extract(a.info,'$.parentID')
             WHERE s.parent_id IS NULL AND typeof(s.id)='text'
               AND length(s.id) BETWEEN 1 AND 200 AND instr(s.id,char(0))=0
               AND json_extract(u.info,'$.role')='user'
               AND json_type(u.info,'$.time.created')='integer'
               AND json_extract(u.info,'$.time.created')>0
               AND json_extract(a.info,'$.role')='assistant'
               AND lower(json_extract(a.info,'$.modelID')) IN "+Models+@"
               AND json_extract(a.info,'$.finish') IN ('stop','end_turn')
               AND json_extract(a.info,'$.error') IS NULL
               AND json_type(a.info,'$.time.completed')='integer'
               AND json_extract(a.info,'$.time.completed') BETWEEN json_extract(u.info,'$.time.created') AND ?1
             GROUP BY s.id";

        internal static List<Row> Scan()
        {
            if(Feeds.Root!=Feeds.UserRoot)return new List<Row>();
            return ScanAt(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"hermes"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".local","share","opencode"),
                DateTime.UtcNow);
        }
        internal static List<Row> ScanAt(string hermesHome,string openCodeHome,DateTime now)
        {
            var result=new List<Row>();
            Read(hermesHome,"state.db",Hermes,HermesPrefix,1,now,result);
            Read(openCodeHome,"opencode.db",OpenCode,OpenCodePrefix,1000,now,result);
            return result.OrderByDescending(r=>r.Utc).ToList();
        }
        static bool Regular(FileInfo file)
        {
            return file.Exists && (file.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0;
        }
        static void Read(string path,string name,string sql,string prefix,int scale,DateTime now,List<Row> result)
        {
            string dir=SakanaSessions.LocalDirectory(path);
            if(dir==null)return;
            IntPtr db=IntPtr.Zero,st=IntPtr.Zero;
            try{
                var file=new FileInfo(Path.Combine(dir,name));
                if(!Regular(file) || file.Length<100)return;
                var wal=new FileInfo(file.FullName+"-wal");
                var shm=new FileInfo(file.FullName+"-shm");
                var journal=new FileInfo(file.FullName+"-journal");
                foreach(var side in new[]{wal,shm,journal})if(side.Exists && !Regular(side))return;
                if(journal.Exists && journal.Length!=0)return;
                // Never create a sidecar. Read active WAL snapshots only when
                // the app already has both WAL files, otherwise open immutable.
                bool live=wal.Exists && wal.Length>0;
                if(live && (!shm.Exists || shm.Length==0))return;
                var uri=new Uri(file.FullName).AbsoluteUri+"?mode=ro"+(live?"":"&immutable=1");
                if(sqlite3_open_v2(Encoding.UTF8.GetBytes(uri+"\0"),out db,1|64,IntPtr.Zero)!=0)return;
                if(sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(sql+"\0"),-1,out st,IntPtr.Zero)!=0)return;
                double limit=(now.AddMinutes(2)-Epoch).TotalSeconds*scale;
                if(sqlite3_bind_double(st,1,limit)!=0)return;
                var snapshot=new List<Row>();
                using(var sha=SHA256.Create()){
                    int rc;
                    while((rc=sqlite3_step(st))==100){
                        var id=Marshal.PtrToStringUni(sqlite3_column_text16(st,0));
                        double stamp=sqlite3_column_double(st,1);
                        if(String.IsNullOrWhiteSpace(id) || id.Length>200 || !(stamp>0 && stamp<=limit))continue;
                        string digest=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-","");
                        snapshot.Add(new Row{Provider="Sakana",Id=prefix+digest,
                            Utc=Epoch.AddSeconds(stamp/scale),State="完了",Model="",
                            Title=prefix==HermesPrefix?"Hermes Agent":"OpenCode",Detail="外部アプリの応答記録"});
                    }
                    if(rc==101)result.AddRange(snapshot);
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
             catch(DllNotFoundException){}catch(EntryPointNotFoundException){}catch(UriFormatException){}
            finally{
                if(st!=IntPtr.Zero)sqlite3_finalize(st);
                if(db!=IntPtr.Zero)sqlite3_close(db);
            }
        }
    }
}
