using System;
using System.IO;
using System.Text;

namespace UsageSessions
{
    // Compile with Model.cs, Collectors.cs and ClaudeHistory.cs. No user history is required.
    internal static class ClaudeHistoryTests
    {
        static void Check(bool ok,string name)
        {
            if (!ok) throw new Exception("Failed: "+name);
        }
        static string Sample(long ms,string fields)
        {
            return "{\"t\":"+ms+",\"u\":{"+fields+"}}";
        }
        static void Put(string dir,params string[] entries)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"plan-usage-history.json"),
                "{\"samples\":["+String.Join(",",entries)+"]}",new UTF8Encoding(true));
        }
        public static void Main()
        {
            string root=Path.Combine(Environment.CurrentDirectory,"history-fixture-"+Guid.NewGuid().ToString("N"));
            string a=Path.Combine(root,"Roaming"), b=Path.Combine(root,"Local");
            string classic=Path.Combine(a,"Claude");
            string msix=Path.Combine(b,"Packages","Claude_demo","LocalCache","Roaming","Claude");
            string desktop=Path.Combine(b,"Claude-Data","claude_demo");
            DateTime now=new DateTime(2026,12,28,13,0,0,DateTimeKind.Utc);
            long stamp=(long)(now-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds;
            try
            {
                Check(ClaudeHistory.ReadAt(a,b,now).Count==0,"empty");
                Put(classic,Sample(stamp-960001,"\"fh\":10"),Sample(stamp+120001,"\"sd\":50"),
                    Sample(stamp,"\"fh\":-1,\"sd\":100.5"),Sample(stamp,"\"fh\":\"25\""),"null");
                Check(ClaudeHistory.ReadAt(a,b,now).Count==0,"stale, future or corrupt");
                Put(classic,Sample(stamp-960000,"\"fh\":20.5,\"sd\":0"));
                var q=ClaudeHistory.ReadAt(a,b,now);
                Check(q.Count==2 && q[0].Remaining==79.5 && q[1].Remaining==100 && q[0].Utc==now.AddMinutes(-16),"classic");
                Put(msix,Sample(stamp-1000,"\"sd\":100"),Sample(stamp-5000,"\"fh\":1"));
                q=ClaudeHistory.ReadAt(a,b,now);
                Check(q.Count==1 && q[0].Label=="7日" && q[0].Remaining==0,"Store newest only");
                Put(desktop,Sample(stamp,"\"fh\":50,\"sd\":false"),Sample(stamp-1000,"\"sd\":15"));
                q=ClaudeHistory.ReadAt(a,b,now);
                Check(q.Count==1 && q[0].Label=="5時間" && q[0].Remaining==50 && q[0].Utc==now &&
                    q[0].ResetUtc==DateTime.MinValue && q[0].Provider=="Claude Code","Claude-Data");
                Check(ClaudeHistory.ReadAt(a,b,now.AddMinutes(17)).Count==0,"expired");
                File.WriteAllText(Path.Combine(desktop,"plan-usage-history.json"),"{");
                File.WriteAllText(Path.Combine(msix,"plan-usage-history.json"),new string('x',1048577));
                Check(ClaudeHistory.ReadAt(a,b,now).Count==2,"skip oversized and invalid");
                Console.WriteLine("Claude Desktop history fixtures passed");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
