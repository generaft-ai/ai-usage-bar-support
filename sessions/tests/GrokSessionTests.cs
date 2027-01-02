using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace UsageSessions
{
    internal static class GrokSessionTests
    {
        static int checks;
        static void Check(bool ok){
            if(!ok)throw new Exception("Grok Bot session check "+(checks+1));
            checks++;
        }
        static void Main(){
            var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"grok-activity-"+Guid.NewGuid().ToString("N")));
            string file=Path.Combine(dir.FullName,"local-cua-chat-times.json");
            string other=Path.Combine(dir.FullName,"local-exec-supervisor.json");
            var now=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(1800000000000L);
            const string id="74a5ab92-2b0c-4f22-a1be-00ba309a052e";
            const string pair="[\""+id+"\",1799999999000]";
            Func<List<Row>> scan=()=>GrokSessions.ScanAt(dir.FullName,now,()=>true);
            try{
                File.WriteAllText(other,"{}");
                Check(scan().Count==0);
                File.WriteAllText(file,"["+pair+",[\""+id.ToUpperInvariant()+"\",1799999899999]]");
                var r=scan().Single();
                Check(GrokSessions.IsLocal(r) && r.Provider=="Grok" && r.Title.StartsWith("Grok Bot PC操作"));
                Check(!r.Id.Contains(id) && !r.Title.Contains(id) && !r.Detail.Contains(id));
                Check(r.State=="作業中" && r.Detail.Contains("推定") && r.Utc==now.AddSeconds(-1));
                var closed=GrokSessions.ScanAt(dir.FullName,now,()=>false).Single();
                Check(closed.State=="不明" && r.Id==closed.Id);
                var stale=GrokSessions.ScanAt(dir.FullName,now.AddMinutes(2),()=>{throw new Exception();}).Single();
                Check(stale.State=="不明" && stale.Detail.Contains("未確認") && stale.Id==r.Id);
                Check(!GrokSessions.IsLocal(new Row{Provider="Grok",Id=id}) &&
                      !GrokSessions.IsLocal(new Row{Provider="Codex",Id=r.Id}) && !GrokSessions.IsLocal(null));
                File.WriteAllText(file,"["+pair+",[\"af5c565e-de6d-488e-83c7-d1e1d24c5362\",1799999721000],"+
                    "[\"extra\",1799999999000],[\""+id+"\",1799999999000,\"ignored\"]]");
                var rows=scan();
                Check(rows.Count==2 && rows[0].Id==r.Id && rows[1].Id!=r.Id && rows[1].State=="不明");
                foreach(var s in new[]{"[]","[","{}","["+pair,pair,"[[\"x\",1799999999000]]",
                    "[[\""+id+"\",1800000000001]]","[[\""+id+"\",1234]]","[[\""+id+"\",\"1799999999000\"]]",
                    "[[\""+Guid.Empty+"\",1799999999000]]",new string(' ',262144)+"["+pair+"]"}){
                    File.WriteAllText(file,s);Check(scan().Count==0);
                }
                File.WriteAllBytes(file,new byte[]{91,255,93});
                Check(scan().Count==0);
                Console.WriteLine("Grok Bot activity: "+checks+" checks passed.");
            }finally{
                File.Delete(file);
                File.Delete(other);
                dir.Delete();
            }
        }
    }
}
