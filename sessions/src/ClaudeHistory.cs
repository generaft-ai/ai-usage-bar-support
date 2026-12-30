using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Optional local Claude Desktop observation. Do not combine windows from distinct
    // samples: the current account can differ from a previous account or from the CLI.
    internal static class ClaudeHistory
    {
        const int MaxBytes = 1048576;
        const string History = "plan-usage-history.json";
        static readonly DateTime Epoch = new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);

        internal static List<Quota> Read()
        {
            return ReadAt(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DateTime.UtcNow);
        }

        // Reject missing files, UNC paths and redirected history entries. Only inspect
        // the fixed paths below, never a path taken from a history record.
        static bool DirectoryOK(string path)
        {
            if (String.IsNullOrEmpty(path) || !Path.IsPathRooted(path) ||
                path.StartsWith(@"\\",StringComparison.Ordinal)) return false;
            try
            {
                var dir = new DirectoryInfo(path);
                return dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint)==0;
            }
            catch (Exception) { return false; }
        }

        static string[] Subfolders(string dir,string pattern)
        {
            try { if (DirectoryOK(dir)) return Directory.GetDirectories(dir,pattern); }
            catch (Exception) { }
            return new string[0];
        }

        static IEnumerable<string> Folders(string roaming,string local)
        {
            if (DirectoryOK(roaming)) yield return Path.Combine(roaming,"Claude");
            if (!DirectoryOK(local)) yield break;
            string data=Path.Combine(local,"Claude-Data");
            foreach (var profile in Subfolders(data,"claude_*")) yield return profile;
            foreach (var package in Subfolders(Path.Combine(local,"Packages"),"Claude_*"))
            {
                if (!DirectoryOK(package)) continue;
                string cache=Path.Combine(package,"LocalCache");
                if (!DirectoryOK(cache)) continue;
                string root=Path.Combine(cache,"Roaming");
                if (DirectoryOK(root)) yield return Path.Combine(root,"Claude");
            }
        }

        static object[] Samples(string dir)
        {
            try
            {
                if (!DirectoryOK(dir)) return null;
                var file=new FileInfo(Path.Combine(dir,History));
                if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint)!=0 || file.Length>MaxBytes) return null;
                using (var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                {
                    long length=stream.Length;
                    if (length==0 || length>MaxBytes) return null;
                    byte[] bytes=new byte[(int)length];
                    int n=0;
                    while (n<bytes.Length)
                    {
                        int count=stream.Read(bytes,n,bytes.Length-n);
                        if (count<=0) return null;
                        n+=count;
                    }
                    if (stream.Length!=length) return null;
                    var json=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
                    return Feeds.Get(Feeds.Parse(json),"samples") as object[];
                }
            }
            catch (Exception) { return null; }
        }

        static void Add(List<Quota> found, Map usage,string key,string label,DateTime when)
        {
            double used;
            try { used=Feeds.Number(Feeds.Get(usage,key)); }
            catch (FormatException) { return; }
            if (used<0 || used>100) return;
            found.Add(new Quota { Provider="Claude Code",Label=label,Remaining=100-used,Utc=when,
                ResetUtc=DateTime.MinValue,Detail="Claude Desktop の利用履歴（CLI と同一アカウントかは未確認）" });
        }

        internal static List<Quota> ReadAt(string roaming,string local,DateTime now)
        {
            var latest=new List<Quota>();
            DateTime best=DateTime.MinValue;
            foreach (string dir in Folders(roaming,local))
            {
                var samples=Samples(dir);
                if (samples==null) continue;
                foreach (object value in samples)
                {
                    var sample=value as Map;
                    var usage=Feeds.Get(sample,"u") as Map;
                    object raw=Feeds.Get(sample,"t");
                    if (usage==null || !(raw is long || raw is int)) continue;
                    long ms=Convert.ToInt64(raw);
                    if (ms<=0 || ms>=253402300799999L) continue;
                    DateTime time=Epoch.AddMilliseconds(ms);
                    if (time<=best || time>now.AddMinutes(2) || time<now.AddMinutes(-16)) continue;
                    var found=new List<Quota>();
                    Add(found,usage,"fh","5時間",time);
                    Add(found,usage,"sd","7日",time);
                    if (found.Count>0) { latest=found; best=time; }
                }
            }
            return latest;
        }
    }
}
