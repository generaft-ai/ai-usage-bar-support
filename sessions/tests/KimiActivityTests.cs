using System;
using System.IO;
using System.Linq;

namespace UsageSessions
{
    internal static class KimiActivityTests
    {
        static void Check(bool pass,string label) { if (!pass) throw new Exception(label); }
        static string Trace(string key,string stamp)
        {
            return "{\"conversationKey\":\""+key+"\",\"createdAt\":\""+stamp+"\",\"traceId\":\"sensitive\"}";
        }
        public static void Main(string[] args)
        {
            if (args.Contains("--local-counts"))
            {
                string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"kimi-desktop");
                var rows=Kimi.ScanAt(path,null);
                Console.WriteLine("Desktop={0} turnDates={1} unknown={2}",rows.Count,
                    rows.Count(x=>x.Detail.Contains("最終ターン")),rows.Count(x=>x.Utc==DateTime.MinValue));
                return;
            }
            string root=Path.Combine(Path.GetTempPath(),"kimi-activity-"+Guid.NewGuid().ToString("N"));
            try
            {
                string meta=Path.Combine(root,"kimi-agent");
                string dir=Path.Combine(root,"daimon-share","daimon","agents","main","sessions","hosted-logical");
                Directory.CreateDirectory(meta);
                Directory.CreateDirectory(dir);
                string file=Path.Combine(dir,"turn-traces.v1.json");
                string id=Guid.NewGuid().ToString();
                string a="private:workspace:"+id, b="private:workspace:"+Guid.NewGuid();
                File.WriteAllText(Path.Combine(meta,"conversation-statuses.json"),"{\""+a+"\":\"completed\",\""+b+"\":\"idle\"}");
                File.WriteAllText(Path.Combine(meta,"conversation-context-usage.json"),"{\""+b+"\":{\"updatedAt\":\"2024-06-01T03:00:00Z\"}}");
                Func<Row> one=()=>Kimi.ScanAt(root,null).Single(x=>x.Id=="desktop:"+id);
                Check(one().Utc==DateTime.MinValue,"an undated conversation remains visible");
                string data="{\"version\":1,\"traces\":["+
                    Trace(a,"2024-06-02T01:00:00.329+09:00")+","+Trace(a,"2024-06-01T14:00:00.100Z")+","+
                    Trace(b,"2024-06-03T01:00:00.000Z")+","+Trace("other:workspace:"+id,"2024-06-05T15:00:00Z")+","+
                    Trace("other:workspace:"+Guid.NewGuid(),"2024-06-06T00:00:00Z")+","+
                    Trace(a,"2999-06-03T10:00:00Z")+","+Trace(a,"2024-06-07T04:00:00")+","+Trace(a,"13:00")+ ",null]}";
                File.WriteAllText(file,data);
                var list=Kimi.ScanAt(root,null);
                Check(list.Count==2,"traces cannot create additional sessions");
                var row=list.Single(x=>x.Id=="desktop:"+id);
                Check(row.Utc==new DateTime(2024,6,1,16,0,0,329,DateTimeKind.Utc) && row.Utc.Kind==DateTimeKind.Utc &&
                    row.State=="完了" && row.Detail.Contains("最終ターン"),"latest valid turn across an offset and day boundary");
                string display=row.Title+row.Detail+row.Id;
                Check(!display.Contains("sensitive") && !display.Contains("private"),"only the timestamp is used");
                Check(list.Single(x=>x.Id!=row.Id).Utc==new DateTime(2024,6,1,3,0,0,DateTimeKind.Utc),"context time has priority");
                foreach (var invalid in new[]{data.Replace(a,"other:workspace:"+id),data.Replace("\"version\":1","\"version\":2"),
                        "{\"version\":1,\"traces\":{}}","{",data+new string(' ',1048576)})
                {
                    File.WriteAllText(file,invalid);
                    Check(one().Utc==DateTime.MinValue,"no timestamp from unrelated, unsupported, partial or oversized files");
                }
                Console.WriteLine("Kimi activity fixtures passed");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
