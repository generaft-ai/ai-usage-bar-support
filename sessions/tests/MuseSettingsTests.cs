using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace UsageSessions {
    // Isolated connection settings only. No installed Muse app or user profile needed.
    internal static class MuseSettingsTests {
        static int count;
        static void Check(bool ok,string name){
            if(!ok)throw new Exception("Muse settings: "+name);
            count++;
        }
        static void Main(){
            string path=Path.Combine(Path.GetTempPath(),"UsageSessions-muse-"+Guid.NewGuid().ToString("N"));
            const BindingFlags binding=BindingFlags.Static|BindingFlags.NonPublic;
            typeof(Feeds).GetField("Root",binding).SetValue(null,path);
            typeof(Feeds).GetField("Folder",binding).SetValue(null,Path.Combine(path,"feeds"));
            string file=Path.Combine(path,"connections.json");
            Check(!Directory.Exists(path) && AutoQuota.Options.FileName==file && Feeds.Root==path,"isolation");
            try{
                Directory.CreateDirectory(path);
                Check(!AutoQuota.Options.Read().Muse,"fresh install");
                File.WriteAllText(file,"{\"Claude\":true,\"ClaudeWeb\":true,\"ClaudeDuet\":true,\"CodexLive\":true,\"Sakana\":true}");
                var links=new AutoQuota();
                var legacy=new[]{true,false,false,false,true,true,true};
                Check(!links.MuseSource.Enabled && links.Flags().SequenceEqual(legacy),"old settings");
                Check(GuideIntent.Resolve("ミューズをつないで")=="link-muse" &&
                      GuideIntent.Resolve("Museの残量を自動取得して")=="link-muse","guide");
                var connect=GuideChange.Create("link-muse",links,null);
                Check(!connect.Same && !AutoQuota.Options.Read().Muse,"preview only");
                connect.Commit(false);
                Check(links.MuseSource.Enabled && new AutoQuota().MuseSource.Enabled &&
                      links.Flags().SequenceEqual(legacy) && AutoQuota.Options.Read().CodexLive,"enable independently");
                var other=GuideChange.Create("link-kimi",links,null);
                other.Commit(false);
                Check(AutoQuota.Options.Read().Muse && links.All[2].Enabled,"other changes preserve Muse");
                other.Commit(true);
                connect.Commit(true);
                Check(!AutoQuota.Options.Read().Muse && links.Flags().SequenceEqual(legacy),"undo");
                links.Set(legacy,false,true);
                links.Set(legacy,true);
                Check(AutoQuota.Options.Read().Muse && AutoQuota.Options.Read().CodexLive,"independent Codex switch");
                links.Set(legacy,true,false);
                links.MuseSource.Schedule(true,()=>{throw new InvalidOperationException();});
                Check(!links.MuseSource.Enabled && links.MuseSource.Values().Count==0,"disabled");
                CheckCache();
            }finally{
                if(File.Exists(file))File.Delete(file);
                if(Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path);
            }
            Console.WriteLine("Muse settings and previous readings: "+count+" offline checks passed.");
        }
        static void CheckCache(){
            var t=DateTime.UtcNow;
            var snapshot=new List<Quota>{
                new Quota{Provider="Muse",Label="短期",Remaining=17,Utc=t,ResetUtc=t.AddMinutes(3),Detail="表示"},
                new Quota{Provider="Muse",Label="週間",Remaining=42,Utc=t,MuseResetDate=t.ToLocalTime().Date.AddDays(2),MuseTokens="234",Detail="表示"},
                new Quota{Provider="Muse",Label="不正",Remaining=90,Utc=t.AddHours(1)},
                new Quota{Provider="Muse",Label="別の入力",Remaining=9,Utc=t,Detail="JSON"},
                new Quota{Provider="Codex",Label="週間",Remaining=9,Utc=t}
            };
            var cached=AutoQuota.Source.MusePrevious(snapshot,"画面が閉じています",t.AddMinutes(1));
            Check(cached.Count==2 && cached[0].Detail=="前回 表示" && snapshot[0].Detail=="表示","mark old without mutating");
            var weekly=AutoQuota.Source.MusePrevious(cached,"",t.AddMinutes(3)).Single();
            Check(weekly.Label=="週間" && weekly.Utc==t && weekly.Remaining==42 &&
                  weekly.MuseResetDate==snapshot[1].MuseResetDate && weekly.MuseTokens=="234" &&
                  weekly.ResetUtc==DateTime.MinValue && weekly.Detail=="前回 表示","single window reset");
            Check(!AutoQuota.Source.MusePrevious(cached,"",t.AddMinutes(30)).Any(),"30 minute cutoff");
            Check(!AutoQuota.Source.MusePrevious(cached,Allowance.Login,t.AddMinutes(2)).Any(),"login clears cache");
            var data=new Snapshot{Quotas=new List<Quota>{snapshot[3],snapshot[4]}};
            data.Quotas.Add(new Quota{Provider="Muse",Label="手動",Remaining=75,Utc=t,Detail="手動入力"});
            AutoQuota.MergeMuse(data,cached);
            AutoQuota.MergeMuse(data,cached);
            Check(data.Quotas.Count==5 && data.Quotas.Count(q=>q.LocalMeter)==2,"no duplicated observations");
            AutoQuota.MergeMuse(data,new List<Quota>());
            Check(data.Quotas.Count==3 && data.Quotas[0]==snapshot[3] && data.Quotas[1]==snapshot[4] &&
                  data.Quotas[2].Detail=="手動入力","preserve existing feeds");
        }
    }
}
