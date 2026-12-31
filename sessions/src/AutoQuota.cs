using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
namespace UsageSessions
{
    // Connection options contain flags only. Local keys and Duet use separate protected files.
    internal sealed class AutoQuota
    {
        internal sealed class Options
        {
            public bool CodexLive {get;set;}
            public bool Claude {get;set;}
            public bool ClaudeWeb {get;set;}
            public bool ClaudeDuet {get;set;}
            public bool Grok {get;set;}
            public bool Kimi {get;set;}
            public bool Antigravity {get;set;}
            public bool Sakana {get;set;}
            internal static string FileName {get{return Path.Combine(Feeds.Root,"connections.json");}}
            internal static Options Read()
            {
                try
                {
                    var f=new FileInfo(FileName);
                    if(f.Exists && f.Length<4096 && (f.Attributes & FileAttributes.ReparsePoint)==0)
                        return new JavaScriptSerializer().Deserialize<Options>(File.ReadAllText(FileName))??new Options();
                } catch{}
                return new Options();
            }
            internal void Save()
            {
                Directory.CreateDirectory(Feeds.Root);
                var f=new FileInfo(FileName);
                if(f.Exists && (f.Attributes & FileAttributes.ReparsePoint)!=0)throw new IOException();
                File.WriteAllText(FileName,new JavaScriptSerializer().Serialize(this));
            }
        }
        internal sealed class Source
        {
            internal readonly string Name;
            readonly object gate=new object();
            bool enabled,busy;
            int generation;
            DateTime next,started;
            int keyVersion;
            string status="";
            List<Quota> current=new List<Quota>();
            List<Quota> previous=new List<Quota>();
            internal Source(string name,bool active){Name=name;enabled=active;}
            List<Quota> Fetch(out string msg)
            {
                switch(Name)
                {
                    case "Codex": return CodexProfile.MainLimits(out msg);
                    case "Claude Code": return Allowance.Probe(true,out msg);
                    case "Grok": return Allowance.Probe(false,out msg);
                    case "Kimi": return Kimi.Probe(out msg);
                    case "Antigravity": return Antigravity.Probe(out msg);
                    case "Sakana": return SakanaLink.Fetch(out msg);
                    default: throw new InvalidOperationException();
                }
            }
            internal bool Enabled {get{lock(gate)return enabled;}}
            internal string Status
            {
                get
                {
                    lock(gate)
                    {
                        if(!enabled)return "自動取得はオフです";
                        if(busy)return "利用枠を確認中…";
                        if(Name=="Grok" && !Allowance.GrokConfigured())return Allowance.Executable(false)==null?"Grok CLI が見つかりません":Allowance.Login;
                        return status==""?"接続待ち":status;
                    }
                }
            }
            internal void Set(bool active)
            {
                lock(gate)
                {
                    if(active!=enabled){enabled=active;generation++;current.Clear();previous.Clear();if(Name!="Codex")PlanCache.Clear(Name);next=started=DateTime.MinValue;status="";}
                }
            }
            internal void Schedule(bool force,Action changed)
            {
                int id;
                lock(gate)
                {
                    if(Name=="Sakana" && keyVersion!=SakanaLink.Version){
                        keyVersion=SakanaLink.Version;
                        generation++;current.Clear();previous.Clear();next=started=DateTime.MinValue;status="";
                    }
                    if(!enabled || busy)return;
                    var now=DateTime.UtcNow;
                    if(Name=="Grok" && !Allowance.GrokConfigured())
                    {
                        status=Allowance.Login;next=DateTime.MinValue;current.Clear();return;
                    }
                    if(Name=="Codex" && current.Any(q=>q.ResetUtc!=DateTime.MinValue && q.ResetUtc<=now))next=DateTime.MinValue;
                    if(!force && now<next && next-now<=TimeSpan.FromMinutes(10))return;
                    if(now>=started && now-started<TimeSpan.FromSeconds(Name=="Sakana"?4:25) && status!=Allowance.Trust && status!=Allowance.Login)return;
                    started=now;busy=true;id=generation;
                }
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string msg;
                    List<Quota> items;
                    try {items=Fetch(out msg);}
                    catch {msg=Allowance.Unavailable;items=new List<Quota>();}
                    lock(gate)
                    {
                        busy=false;
                        if(generation==id && enabled)
                        {
                            if(Name=="Sakana"){
                                if(items.Count>0)previous=new List<Quota>(items);
                                else if(SakanaLink.Registered || msg.StartsWith("複数"))previous.Clear();
                            }
                            current=items;
                            status=items.Count>0 && Name!="Sakana"?"自動取得済み  "+DateTime.Now.ToString("HH:mm")+"  ・  "+items.Count+" 枠":msg;
                            next=DateTime.UtcNow.AddSeconds(Name=="Codex"?120:Name=="Sakana"?(SakanaLink.Registered?(items.Count>0?60:180):25):(msg==Allowance.Login || msg==Allowance.Trust)?60:
                                (Name=="Claude Code" && items.Count==0)?120:600);
                        }
                        else if(Name!="Codex")PlanCache.Clear(Name);
                    }
                    if(changed!=null)changed();
                });
            }
            internal List<Quota> Values()
            {
                lock(gate)
                {
                    var now=DateTime.UtcNow;
                    if(Name=="Sakana" && keyVersion!=SakanaLink.Version)return new List<Quota>();
                    if(Name=="Codex" && (!enabled || current.Any(q=>q.Utc<now.AddMinutes(-3))))return new List<Quota>();
                    return current.Where(x=>x.Utc>now.AddSeconds(Name=="Sakana"?(SakanaLink.Registered?-110:-70):-960) && x.Utc<=now.AddMinutes(1) && x.Fresh(now)).ToList();
                }
            }
            internal List<Quota> LastConsole(){
                lock(gate){
                    if(!enabled || Name!="Sakana" || keyVersion!=SakanaLink.Version || SakanaLink.Registered)
                        return new List<Quota>();
                    return SakanaLink.Recent(previous,DateTime.UtcNow);
                }
            }
        }
        internal readonly Source[] All;
        readonly Source codex;
        readonly ClaudeWeb web=new ClaudeWeb();
        readonly DuetMonitor duet=new DuetMonitor();
        bool allowBrowser,allowDesktop;
        internal Source Claude {get{return All[0];}}
        internal AutoQuota()
        {
            var opt=Options.Read();
            codex=new Source("Codex",opt.CodexLive);
            web.Set(allowBrowser=opt.Claude && opt.ClaudeWeb);
            duet.Set(allowDesktop=opt.Claude && opt.ClaudeDuet);
            All=new[]{new Source("Claude Code",opt.Claude),new Source("Grok",opt.Grok),
                new Source("Kimi",opt.Kimi),new Source("Antigravity",opt.Antigravity),new Source("Sakana",opt.Sakana)};
        }
        internal bool[] Flags(){
            return All.Select(s=>s.Enabled).Concat(new[]{allowBrowser,allowDesktop}).ToArray();
        }
        internal void Set(bool[] active,bool? codexLive=null)
        {
            if(active.Length<All.Length || active.Length>All.Length+2)throw new ArgumentException();
            bool allowWeb=active[0] && active.Length>=All.Length+1 && active[All.Length];
            bool allowDuet=active[0] && active.Length==All.Length+2 && active[All.Length+1];
            bool live=codexLive??codex.Enabled;
            new Options{CodexLive=live,Claude=active[0],ClaudeWeb=allowWeb,ClaudeDuet=allowDuet,Grok=active[1],Kimi=active[2],Antigravity=active[3],Sakana=active[4]}.Save();
            codex.Set(live);
            web.Set(allowBrowser=allowWeb);
            duet.Set(allowDesktop=allowDuet);
            for(int i=0;i<All.Length;i++)All[i].Set(active[i]);
        }
        internal void Poll(bool force,Action changed)
        {
            codex.Schedule(force,changed);
            foreach(var source in All)source.Schedule(force,changed);
        }
        // The live pair is one snapshot of the active account. Never backfill an
        // absent window with a different account's local or expired history.
        internal static void MergeCodex(Snapshot data,List<Quota> live)
        {
            if(live.Count==0)return;
            data.Quotas.RemoveAll(q=>q.Provider=="Codex" &&
                (q.DisplayLabel=="週間枠" || q.DisplayLabel=="5時間枠" || q.Label=="primary" || q.Label=="secondary"));
            data.Quotas.InsertRange(0,live.OrderBy(q=>q.Label=="5時間"?0:1));
        }
        internal void Merge(Snapshot data)
        {
            MergeCodex(data,codex.Values());
            var added=new List<Row>();
            foreach(var scan in new Func<List<Row>>[]{Kimi.Scan,Antigravity.Scan,SakanaSessions.Scan})
            {
                try{added.AddRange(scan());} catch(Exception){data.Errors++;}
            }
            try{Feeds.ApplyTitles(added);}catch(Exception){data.Errors++;}
            data.Rows.AddRange(added);
            data.Rows=data.Rows.GroupBy(x=>x.Key).Select(g=>g.OrderByDescending(x=>x.Utc).First()).ToList();
            var claude=Claude.Values();
            data.Duet=duet.Latest(out data.ShowDuet);
            if(claude.Count==0 && Claude.Enabled && !data.Quotas.Any(q=>q.Detail=="Claude statusLine"))
            {
                // Desktop can still be signed in after a separate CLI session expires.
                // Keep one source at a time. Web fallback is optional and local-only.
                claude=ClaudeHistory.Read();
                if(claude.Count==0)claude=web.Fallback();
            }
            if(claude.Count>0)data.Quotas.RemoveAll(q=>q.Detail=="Claude statusLine");
            foreach(var source in All.Skip(1))data.Quotas.InsertRange(0,source.Values());
            if(!data.Quotas.Any(q=>q.Provider=="Sakana"))data.SakanaLast=All[4].LastConsole();
            data.Quotas.InsertRange(0,claude);
        }
    }
}
