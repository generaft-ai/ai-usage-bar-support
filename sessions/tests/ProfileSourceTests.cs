using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

namespace UsageSessions
{
    // All inputs are synthetic, in an isolated temporary folder.
    internal static class ProfileSourceTests
    {
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static readonly DateTime Now=DateTime.UtcNow.AddMinutes(-1);
        static int checks;
        static void Check(bool ok,string label){
            if(!ok)throw new Exception("Profile source: "+label);
            checks++;
        }
        static void Empty(string provider,string kind,string path,string label){
            string status;
            var items=ProfileSource.Read(provider,kind,path,out status);
            Check(items.Count==0 && !String.IsNullOrEmpty(status) && !status.Contains("PRIVATE") &&
                !status.Contains(":\\"),label);
        }
        static string CodexLine(DateTime time,string windows){
            return "{\"timestamp\":\""+time.ToString("o")+"\",\"type\":\"event_msg\",\"payload\":"+
                "{\"type\":\"token_count\",\"rate_limits\":{"+windows+"}}}";
        }
        static void Codex(string folder){
            string status;
            string day=Path.Combine(folder,"sessions",Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture).Replace('-','\\'));
            Directory.CreateDirectory(day);
            var file=Path.Combine(day,"rollout-"+Guid.NewGuid()+".jsonl");
            string two="\"primary\":{\"used_percent\":18.5,\"window_minutes\":300},"+
                "\"secondary\":{\"used_percent\":40,\"window_minutes\":10080,\"resets_at\":"+
                (long)(Now.AddDays(2)-Epoch).TotalSeconds+"}";
            string old=CodexLine(Now.AddMinutes(-1),two);
            File.WriteAllText(file,new string('x',148000)+"\n"+old+"\n"+CodexLine(Now,two).Replace("18.5","22.75")+
                "\n"+CodexLine(Now.AddHours(2),two)+"\n"+CodexLine(Now.AddSeconds(1),two).Replace("token_count","message")+
                "\n{\"type\":\"event_msg\",\"payload\":{\"type\":\"user_message\",\"message\":\"PRIVATE\"}}\n{");
            var before=File.GetLastWriteTimeUtc(file);
            var q=ProfileSource.Read("Codex","codex",folder,out status);
            Check(q.Count==2 && q.All(x=>x.Provider=="Codex" && x.Utc==Now && !x.Detail.Contains("PRIVATE")) &&
                q[0].Label=="5時間" && q[0].Remaining==77.25 && q[1].Label=="7日" && q[1].Remaining==60 &&
                q[1].ResetUtc>Now.AddHours(47),"Codex tail");
            Check(before==File.GetLastWriteTimeUtc(file),"read only");
            Empty("Grok","codex",folder,"wrong AI");
            Empty("Codex","unknown",folder,"unknown adapter");
            File.WriteAllText(file,old+"\n"+CodexLine(Now,"\"primary\":{\"used_percent\":100,\"window_minutes\":300}"));
            q=ProfileSource.Read("Codex","codex",folder,out status);
            Check(q.Count==1 && q[0].Remaining==0 && q[0].Utc==Now,"do not merge snapshots");
            File.WriteAllText(file,CodexLine(Now.AddDays(-2),two)+"\n"+CodexLine(Now,two.Replace("18.5","111")));
            Empty("Codex","codex",folder,"stale and malformed");
            File.WriteAllText(file,CodexLine(Now,two.Replace("18.5","13"))+new string('x',150000));
            Empty("Codex","codex",folder,"bounded tail");
            File.WriteAllText(file,CodexLine(Now,"\"primary\":{\"used_percent\":9,\"window_minutes\":300,\"resets_at\":2}"));
            Empty("Codex","codex",folder,"reset");
            File.WriteAllText(file,old+"\n"+CodexLine(Now,"\"primary\":{\"used_percent\":0,\"window_minutes\":300}"));
            q=ProfileSource.Read("Codex","codex",folder,out status);
            Check(q.Count==1 && q[0].Remaining==100,"zero usage");
        }
        static void Claude(string folder){
            string status;
            var file=Path.Combine(folder,"plan-usage-history.json");
            long ms=(long)(Now-Epoch).TotalMilliseconds;
            string content="{\"samples\":[{\"t\":"+(ms-6000)+",\"u\":{\"fh\":19,\"sd\":21}},"+
                "{\"t\":"+ms+",\"u\":{\"sd\":28}},{\"t\":"+(ms+86400000)+",\"u\":{\"fh\":5}}]}";
            File.WriteAllText(file,content,new UTF8Encoding(true));
            var q=ProfileSource.Read("Claude Code","claude",folder,out status);
            Check(q.Count==1 && q[0].Label=="7日" && q[0].Remaining==72 &&
                q[0].Utc==Epoch.AddMilliseconds(ms),"Claude one snapshot");
            Empty("Codex","claude",folder,"wrong Claude AI");
            File.WriteAllText(file,"{\"samples\":[{\"t\":"+(ms-1200000)+",\"u\":{\"fh\":0}}]}");
            Empty("Claude Code","claude",folder,"Claude expiration");
            File.WriteAllText(file,new string('x',1048577));
            Empty("Claude Code","claude",folder,"Claude size limit");
        }
        static void Feed(string folder){
            string status;
            var file=Path.Combine(folder,"usage.json");
            const string item="{\"label\":\"週間\",\"remaining\":37.5}";
            string good="{\"provider\":\"Kimi\",\"updatedAt\":\""+Now.ToString("o")+"\",\"quotas\":["+item+"]}";
            File.WriteAllText(file,good);
            var q=ProfileSource.Read("Kimi","json",file,out status);
            Check(q.Count==1 && q[0].Remaining==37.5 && q[0].Utc==Now && q[0].Provider=="Kimi","feed timestamp");
            Empty("Sakana","json",file,"wrong provider");
            Empty("Kimi","json",file+":stream","NTFS stream");
            Empty("Kimi","json",@"\\PRIVATE.invalid\share\usage.json","UNC");
            Empty("Kimi","json",@"\\?\"+file,"namespace path");
            Empty("Kimi","json",Path.Combine(folder,"..",Path.GetFileName(folder),"usage.json"),"parent traversal");
            Empty("Kimi","json","usage.json","relative input");
            foreach(var invalid in new[]{good.Replace("updatedAt","other"),good.Replace("37.5","101"),good.Replace("37.5","\"12\""),
                good.Replace("37.5","-1"),good.Replace(item,item+","+item),good.Replace("週間","PRIVATE\\n"),
                good.Replace(Now.ToString("o"),Now.AddMinutes(-40).ToString("o")),
                good.Replace(Now.ToString("o"),Now.AddDays(1).ToString("o")),
                good.Replace("37.5","0,\"resetAt\":\""+Now.AddMinutes(-2).ToString("o")+"\""),
                new string(' ',65536)+good,"{"}){
                File.WriteAllText(file,invalid);Empty("Kimi","json",file,"invalid feed");
            }
            var other=Path.Combine(folder,"second.json");
            File.WriteAllText(file,good);
            File.WriteAllText(other,good.Replace("37.5","80"));
            var first=ProfileSource.Read("Kimi","json",file,out status);
            var second=ProfileSource.Read("Kimi","json",other,out status);
            Check(first.Single().Remaining==37.5 && second.Single().Remaining==80,"independent sources");
            File.Delete(file);
            Empty("Kimi","json",file,"no fallback");
        }
        static void Registration(string folder){
            string home=Path.Combine(folder,"PRIVATE");
            Directory.CreateDirectory(home);
            Check(ProfileSource.LocationError("Codex","codex",home)!="","missing sessions folder");
            Directory.CreateDirectory(Path.Combine(home,"sessions"));
            Check(ProfileSource.LocationError("Codex","codex",home)=="","Codex before first use");
            Check(ProfileSource.LocationError("Kimi","codex",home)!="","reject mismatched source");
            Check(ProfileSource.LocationError("Claude Code","claude",home)!="","missing Claude history");
            string history=Path.Combine(home,"plan-usage-history.json");
            File.WriteAllText(history,"{\"samples\":[]}");
            Check(ProfileSource.LocationError("Claude Code","claude",home)=="","Claude before first use");
            File.WriteAllText(history,"{}");
            Check(ProfileSource.LocationError("Claude Code","claude",home)!="","reject malformed history");
            string file=Path.Combine(home,"quota.json");
            string json="{\"provider\":\"Kimi\",\"updatedAt\":\""+Now.AddDays(-2).ToString("o")+
                "\",\"quotas\":[{\"label\":\"週間\",\"remaining\":10}]}";
            File.WriteAllText(file,json);
            Check(ProfileSource.LocationError("Kimi","json",file)=="","register stale feed");
            Empty("Kimi","json",file,"stale feed still hidden");
            Check(ProfileSource.LocationError("Grok","json",file)!="","reject another service's feed");
            File.WriteAllText(file,"not a feed");
            Check(ProfileSource.LocationError("Kimi","json",file)!="","reject unreadable JSON");
            foreach(string path in new[]{home,@"\\PRIVATE.invalid\quota.json",file+":stream",Path.Combine(home,"absent.json")}){
                string error=ProfileSource.LocationError("Kimi","json",path);
                Check(error!="" && !error.Contains("PRIVATE") && !error.Contains(":\\"),"safe registration error");
            }
        }
        public static void Main(){
            string root=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            string dir=Path.GetFullPath(Path.Combine(root,"profile-"+Guid.NewGuid().ToString("N")));
            if(!String.Equals(Path.GetDirectoryName(dir),root,StringComparison.OrdinalIgnoreCase) ||
                Directory.Exists(dir) || File.Exists(dir))throw new IOException("Unexpected fixture location");
            Directory.CreateDirectory(dir);
            try{
                Codex(dir);Claude(dir);Feed(dir);Registration(dir);
                Console.WriteLine("Isolated profile sources: "+checks+" checks passed.");
            }finally{Directory.Delete(dir,true);}
        }
    }
}
