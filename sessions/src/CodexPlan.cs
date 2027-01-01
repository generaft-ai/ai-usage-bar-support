using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // A recent local observation, not proof of the currently active account or a paid invoice.
    // The dialog calls this on demand. No settings, credentials or raw log lines are persisted.
    internal static class CodexPlan
    {
        const int TailBytes=49152, FilesPerDay=12;
        const string Id=@"[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}";
        static readonly Regex Rollout=new Regex(@"\Arollout-\d{4}-\d{2}-\d{2}T\d{2}-\d{2}-\d{2}-"+
            Id+@"(?:[_-]"+Id+@")?\.jsonl\z",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        // PlanType from the official CLI 0.180.0-alpha.5.1 schema (app-server generate-ts).
        // promax is labelled ChatGPT Pro 500 on the ChatGPT usage page.
        // This is a subscription name only. Never infer a billed amount.
        static readonly Dictionary<string,string> Labels=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            {"free","Free"},{"go","Go"},{"plus","Plus"},{"pro","Pro"},{"prolite","Pro Lite"},{"promax","ChatGPT Pro 500"},
            {"team","Team"},{"business","Business"},{"business_premium","Business Premium"},{"enterprise","Enterprise"},{"edu","Edu"},
            {"edu_plus","Edu Plus"},{"edu_pro","Edu Pro"},
            {"self_serve_business_prolite","self_serve_business_prolite"},
            {"self_serve_business_usage_based","self_serve_business_usage_based"},
            {"enterprise_cbp_automation","enterprise_cbp_automation"},
            {"enterprise_cbp_usage_based","enterprise_cbp_usage_based"},
            {"ent26","ent26"},{"hc_consumption","hc_consumption"},{"law","law"},{"finserv","finserv"},
            {"sci","sci"},{"sci_plus","sci_plus"}
        };
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

        internal static string Label(object code)
        {
            string label;
            return code is string && Labels.TryGetValue((string)code,out label)?label:"";
        }

        internal static string Recent(out DateTime observedUtc)
        {
            observedUtc=DateTime.MinValue;
            try
            {
                string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string configured=Environment.GetEnvironmentVariable("CODEX_HOME");
                if (String.IsNullOrEmpty(home) || !Regex.IsMatch(home,@"^[A-Za-z]:[\\/]")) return "";
                string path=String.IsNullOrWhiteSpace(configured)?Path.Combine(home,".codex"):configured;
                if (!Regex.IsMatch(path,@"^[A-Za-z]:[\\/]")) return "";
                var root=new DirectoryInfo(Path.GetFullPath(path));
                if (!root.FullName.StartsWith(Path.GetFullPath(home).TrimEnd('\\','/')+"\\",StringComparison.OrdinalIgnoreCase))
                    return "";
                var drive=new DriveInfo(root.Root.FullName);
                if (drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable) return "";
                for (var dir=root;dir!=null;dir=dir.Parent) if (!Plain(dir)) return "";
                var sessions=new DirectoryInfo(Path.Combine(root.FullName,"sessions"));
                if (!Plain(sessions)) return "";
                DateTime now=DateTime.UtcNow;
                return Select(Records(sessions,now),now,out observedUtc);
            }
            catch (Exception) { observedUtc=DateTime.MinValue; return ""; }
        }

        static bool Plain(FileSystemInfo entry)
        {
            return entry.Exists && (entry.Attributes & FileAttributes.ReparsePoint)==0;
        }
        static IEnumerable<string> Records(DirectoryInfo sessions,DateTime now)
        {
            // Day folders can be in a different time zone. Filter event time independently.
            // At most ten dated folders and 120 tails (under 6 MiB total).
            for (int offset=1;offset>=-8;offset--)
            {
                var dir=sessions;
                foreach (string part in now.AddDays(offset).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture).Split('-'))
                {
                    dir=new DirectoryInfo(Path.Combine(dir.FullName,part));
                    if (!Plain(dir)) { dir=null; break; }
                }
                if (dir==null) continue;
                var recent=dir.EnumerateFiles("rollout-*.jsonl").Take(4096)
                    .Where(f=>Rollout.IsMatch(f.Name) && Plain(f) && f.LastWriteTimeUtc>=now.AddDays(-7))
                    .OrderByDescending(f=>f.LastWriteTimeUtc).Take(FilesPerDay);
                foreach (var file in recent)
                {
                    using (var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,
                        FileShare.ReadWrite|FileShare.Delete))
                        foreach (var record in Tail(stream)) yield return record;
                }
            }
        }
        internal static IEnumerable<string> Tail(Stream stream)
        {
            long length=stream.Length;
            var data=new byte[(int)Math.Min(length,TailBytes)];
            stream.Position=length-data.Length;
            int n=0;
            while (n<data.Length)
            {
                int count=stream.Read(data,n,data.Length-n);
                if (count==0) break;
                n+=count;
            }
            int start=length>TailBytes ? Array.IndexOf(data,(byte)'\n',0,n)+1 : 0;
            if (start==0 && length>TailBytes) yield break;
            while (start<n)
            {
                int end=Array.IndexOf(data,(byte)'\n',start,n-start);
                if (end<0) end=n;
                if (end>start && end-start<=16384)
                {
                    string line=Utf8.GetString(data,start,end-start).TrimStart('\uFEFF');
                    if (line.Contains("\"plan_type\"") && line.Contains("\"rate_limits\"") &&
                        line.Contains("\"token_count\"") && line.Contains("\"event_msg\"")) yield return line;
                }
                start=end+1;
            }
        }
        static object Get(Map d,string key)
        {
            object value;
            return d!=null && d.TryGetValue(key,out value)?value:null;
        }
        internal static string Select(IEnumerable<string> lines,DateTime now,out DateTime observedUtc)
        {
            observedUtc=DateTime.MinValue;
            DateTime latest=DateTime.MinValue;
            string result="";
            var parser=new JavaScriptSerializer { MaxJsonLength=16384, RecursionLimit=16 };
            foreach (string raw in lines)
            {
                Map d;
                try { d=parser.DeserializeObject(raw) as Map; }
                catch (Exception) { continue; }
                if (Get(d,"type") as string!="event_msg") continue;
                var payload=Get(d,"payload") as Map;
                if (Get(payload,"type") as string!="token_count") continue;
                var limits=Get(payload,"rate_limits") as Map;
                if (limits==null || !limits.ContainsKey("plan_type")) continue;
                string stamp=Get(d,"timestamp") as string;
                DateTimeOffset when;
                if (stamp==null || !Regex.IsMatch(stamp,@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?(?:Z|[+-]\d\d:\d\d)$") ||
                    !DateTimeOffset.TryParse(stamp,CultureInfo.InvariantCulture,DateTimeStyles.None,out when)) continue;
                DateTime utc=when.UtcDateTime;
                if (utc>now || utc<now.AddDays(-7)) continue;
                string label=Label(Get(limits,"plan_type"));
                if (label=="" || (result!="" && label!=result)) return "";
                result=label;
                if (utc>latest) latest=utc;
            }
            observedUtc=latest;
            return result;
        }
    }
}
