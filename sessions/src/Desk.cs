using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace UsageSessions {
 internal sealed class Mark {
    public string Project="",Status="",Reason="";
    public long Through;
 }
 internal sealed class MeterPoint {
    public long At,Reset;
    public double Left;
    public string KimiPeriod;
    internal bool SameReset(Quota q){
        string period=Kimi.Period(q);
        return period==null && KimiPeriod==null?Reset==q.ResetUtc.Ticks:period==KimiPeriod;
    }
 }
 internal sealed class DeskConfig {
    public Dictionary<string,Mark> Marks=new Dictionary<string,Mark>();
    public Dictionary<string,List<MeterPoint>> History=new Dictionary<string,List<MeterPoint>>();
    public Dictionary<string,string> Templates=new Dictionary<string,string>();
    public Dictionary<string,string> Notes=new Dictionary<string,string>();
    public bool NotifyApproval=true,NotifyCheck=true,NotifyDone=true,NotifyLow=true,NotifyStall=true,NotifySoon=true;
    public Dictionary<string,string> Folders=new Dictionary<string,string>();
    public Dictionary<string,string> Programs=new Dictionary<string,string>();
    public bool Alerts=true,Quiet=true,Pin,MiniClick=true;
    public int QuietStart=22,QuietEnd=8,Threshold=15,Stall=15;
    // Sampling changes only history membership. Existing points and the other
    // dictionaries remain read-only, including while the next file is saved.
    internal DeskConfig ForSampling(){
        var copy=(DeskConfig)MemberwiseClone();
        copy.History=History.ToDictionary(p=>p.Key,p=>new List<MeterPoint>(p.Value));
        return copy;
    }
 }
 // One local Windows user. Keys are per provider and stable session, never a title match.
 internal static class Desk {
    static readonly object Gate=new object();
    static readonly string Store=Path.Combine(Feeds.Root,"workspace-v1.bin");
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes("AIUsageBar.Sessions.workspace.v1");
    static JavaScriptSerializer Codec(){return new JavaScriptSerializer{MaxJsonLength=4194304,RecursionLimit=15};}
    internal static byte[] Seal(string value){
        return ProtectedData.Protect(Encoding.UTF8.GetBytes(value),Purpose,DataProtectionScope.CurrentUser);
    }
    internal static string Unseal(byte[] data){
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(data,Purpose,DataProtectionScope.CurrentUser));
    }
    internal static void Write(string path,byte[] bytes){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if((File.GetAttributes(Path.GetDirectoryName(path))&FileAttributes.ReparsePoint)!=0)throw new IOException();
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) f.Write(bytes,0,bytes.Length);
            if(File.Exists(path)){
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
                File.Replace(tmp,path,null);
            }else File.Move(tmp,path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    // Writers serialize and publish complete snapshots. Grid painting, tooltips,
    // team cards and forecasts never wait for a background DPAPI/file write.
    static volatile DeskConfig config;
    static volatile bool failed;
    internal static bool Failed {get{return failed;}}
    internal static DeskConfig Load(string path){
        var f=new FileInfo(path);
        if(!f.Exists)return new DeskConfig();
        if(f.Length>4800000 || (f.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
        var d=Codec().Deserialize<DeskConfig>(Unseal(File.ReadAllBytes(path)));
        if(d==null || d.Marks==null || d.History==null || d.Templates==null || d.Folders==null || d.Programs==null || d.Notes==null)throw new FormatException();
        return d;
    }
    internal static DeskConfig Current {
        get {
            var snapshot=config;
            if(snapshot!=null)return snapshot;
            lock(Gate){
                if(config==null)try{config=Load(Store);}catch{failed=true;config=new DeskConfig{Alerts=false};}
                return config;
            }
        }
    }
    internal static void Change(Action<DeskConfig> edit){
        lock(Gate){
            var d=Current;
            if(failed)throw new IOException("作業設定を復元できません。");
            var next=Codec().Deserialize<DeskConfig>(Codec().Serialize(d));
            edit(next);
            Write(Store,Seal(Codec().Serialize(next)));
            config=next;
        }
    }
    internal static void MarkRows(DeskConfig d,IEnumerable<Row> rows,string status,string project,string reason){
        foreach(var r in rows){
            Mark m;
            if(!d.Marks.TryGetValue(r.Key,out m))d.Marks[r.Key]=m=new Mark{Project=r.WorkProject};
            if(project!=null)m.Project=Feeds.Clean(project,50);
            if(status!=null){m.Status=status;m.Through=r.Utc.Ticks;m.Reason=reason??"";}
            if(m.Status=="" && m.Project=="" && r.WorkProject=="")d.Marks.Remove(r.Key);
        }
    }
    internal static string Project(Row r){
        Mark m;
        return r==null?"":Current.Marks.TryGetValue(r.Key,out m)?m.Project:r.WorkProject;
    }
    internal static void Apply(DeskConfig c,Snapshot s){
        foreach(var r in s.WorkRows){
            Mark m;
            if(!c.Marks.TryGetValue(r.Key,out m))continue;
            if(m.Project!="")r.Detail="["+m.Project+"] "+r.Detail;
            if((m.Status=="完了" || m.Status=="中断") && r.Utc.Ticks<=m.Through && r.State!="作業中" && !s.Live.Contains(r.Key)){
                r.State=m.Status;
                r.Detail="本人指定 ・ "+m.Reason+(m.Project!=""?" ・ "+m.Project:"")+"（Sessions 内）";
            }
        }
    }
    internal static string Name(Quota q){return q.Provider+"\n"+q.Label;}
    internal static bool Usable(Quota q,DateTime now){
        return q!=null && q.Fresh(now) && q.Detail!="手動入力" && q.Detail!="JSON" && !WorkAi.Known(q.Provider) &&
          !ClaudeWeb.IsWeb(q) && !(q.Detail??"").StartsWith("Sakana AI Console") && q.Remaining>=0 && q.Remaining<=100;
    }
    internal static bool Sample(DeskConfig d,IEnumerable<Quota> limits,DateTime now){
        bool dirty=false;
        foreach(var key in d.History.Where(x=>x.Value.Count==0 || x.Value.Last().At<now.AddDays(-2).Ticks).Select(x=>x.Key).ToList()){d.History.Remove(key);dirty=true;}
        foreach(var q in limits.Where(x=>Usable(x,now)).GroupBy(Name).Select(g=>g.OrderByDescending(x=>x.Utc).First()).Take(72)){
            List<MeterPoint> h;
            if(!d.History.TryGetValue(Name(q),out h)){
                if(d.History.Count>=96)continue;
                h=d.History[Name(q)]=new List<MeterPoint>();
            }
            var last=h.LastOrDefault();
            if(last!=null){
                if(q.Utc.Ticks<=last.At)continue;
                if(q.Remaining>last.Left+.01 || !last.SameReset(q) || q.Utc.Ticks-last.At>TimeSpan.TicksPerHour*2)h.Clear();
                else if(q.Utc.Ticks-last.At<TimeSpan.TicksPerMinute*2)continue;
            }
            h.RemoveAll(p=>p.At<q.Utc.AddHours(-6).Ticks);
            h.Add(new MeterPoint{At=q.Utc.Ticks,Reset=q.ResetUtc.Ticks,Left=q.Remaining,KimiPeriod=Kimi.Period(q)});
            if(h.Count>96)h.RemoveRange(0,h.Count-96);
            dirty=true;
        }
        return dirty;
    }
    internal static void Observe(Snapshot s){
        lock(Gate){
            var d=Current;
            Apply(d,s);
            if(failed){s.Errors++;return;}
            try{
                var next=d.ForSampling();
                if(Sample(next,s.Quotas,DateTime.UtcNow)){
                    Write(Store,Seal(Codec().Serialize(next)));
                    config=next;
                }
            }catch{s.Errors++;}
        }
    }
    static bool Window(DeskConfig d,Quota q,out double dt,out double used){
        List<MeterPoint> h;
        dt=used=0;
        if(!d.History.TryGetValue(Name(q),out h) || h.Count<3)return false;
        var last=h.Last();
        long gap=q.Utc.Ticks-last.At;
        // A newer reading can arrive between the two-minute sampling intervals.
        if(gap<0 || gap>=TimeSpan.TicksPerMinute*2 || !last.SameReset(q) ||
            q.Remaining>last.Left+.01 || gap==0 && last.Left!=q.Remaining)return false;
        dt=TimeSpan.FromTicks(q.Utc.Ticks-h.First().At).TotalHours;used=h.First().Left-q.Remaining;
        return dt>=.25;
    }
    internal static double? Hours(DeskConfig d,Quota q,DateTime now){
        double dt,used;
        if(!Usable(q,now) || q.Remaining<=0 || !Window(d,q,out dt,out used) || used<.1)return null;
        double hours=q.Remaining*dt/used;
        if(q.ResetUtc!=DateTime.MinValue && (q.ResetUtc-q.Utc).TotalHours<=hours)return null;
        return hours-(now-q.Utc).TotalHours;
    }
    internal static string Estimate(DeskConfig d,Quota q,DateTime now){
        if(!Usable(q,now))return "予測対象外";
        if(q.Remaining<=0)return "残量なし";
        double dt,used;
        if(!Window(d,q,out dt,out used))return "観測中";
        if(used<.1)return "消費ほぼなし";
        var eta=Hours(d,q,now);
        if(!eta.HasValue)return "枯渇前に更新見込";
        double hours=eta.Value;
        return hours<=0?"再確認が必要":hours>=72?"約3日以上":hours<1?"あと約"+Math.Ceiling(hours*60)+"分":"あと約"+hours.ToString("0.0")+"時間";
    }
    internal static string Estimate(Quota q){return Estimate(Current,q,DateTime.UtcNow);}
    internal static bool Silent(DeskConfig d,int hour){
        return !d.Alerts || d.Quiet && (d.QuietStart==d.QuietEnd || (d.QuietStart<d.QuietEnd?hour>=d.QuietStart && hour<d.QuietEnd:hour>=d.QuietStart || hour<d.QuietEnd));
    }
 }
 internal sealed class Watch {
    sealed class Trace {
        internal DateTime Seen,Progress,Stamp;
        internal string State;
        internal Queue<DateTime> Fails=new Queue<DateTime>();
        internal bool Waiting,Stuck,Approval;
    }
    Dictionary<string,Trace> trace=new Dictionary<string,Trace>();
    HashSet<string> low=new HashSet<string>();
    HashSet<string> soon=new HashSet<string>();
    internal HashSet<string> Risks=new HashSet<string>();
    internal HashSet<string> Anomalies=new HashSet<string>();
    internal static bool NeedsInput(Row r){
        return r.State=="要確認" && !r.Id.StartsWith("feed:") && !r.Id.StartsWith("manual:") &&
            ((r.Detail??"").Contains("履歴に許可の要求") || (r.Detail??"").EndsWith("承認待ち") || (r.Detail??"").EndsWith("入力待ち"));
    }
    internal Dictionary<string,string> Problems=new Dictionary<string,string>();
    bool first=true;
    internal string Step(Snapshot s,DeskConfig d,DateTime now){
        int done=0,check=0,stale=0,limited=0,approvals=0,early=0;
        Problems.Clear();Anomalies.Clear();Risks.Clear();
        foreach(var r in s.WorkRows){
            Trace t;
            if(!trace.TryGetValue(r.Key,out t)){
                if(r.State!="作業中" && r.State!="要確認" && r.State!="中断" && !(r.State=="待機" && r.Id.StartsWith("run:")))continue;
                trace[r.Key]=t=new Trace{Progress=now};
            }
            t.Seen=now;
            bool update=t.Stamp!=r.Utc;
            if(update){t.Progress=now;t.Stuck=false;}
            if((t.State=="作業中" || t.State=="待機" && r.Id.StartsWith("run:")) && (r.State=="完了" || r.State=="待機" && r.Provider=="Claude Code" && s.Live.Contains(r.Key)) && !(r.Detail??"").StartsWith("本人指定"))done++;
            if(r.State=="作業中")t.Waiting=true;
            while(t.Fails.Count!=0 && t.Fails.Peek()<now.AddMinutes(-30))t.Fails.Dequeue();
            bool approval=NeedsInput(r);
            if(approval && !t.Approval && (t.State!=null || r.Utc>now.AddMinutes(-5)))approvals++;
            if(r.State=="中断" || r.State=="要確認"){
                if(!approval && (t.Approval || t.State!=r.State || update)){
                    int before=t.Fails.Count;
                    if(r.Utc>=now.AddMinutes(-30))t.Fails.Enqueue(now);
                    if(t.Fails.Count>3)t.Fails.Dequeue();
                    if((t.Approval || t.State!=r.State) && (t.State!=null || r.Utc>now.AddMinutes(-5)) || before==2 && t.Fails.Count==3)check++;
                }
                if(!approval && t.Fails.Count==3)Anomalies.Add(r.Key);
                Problems[r.Key]=approval?"承認・入力待ち":t.Fails.Count==3?"30分に3回以上の中断・要確認":r.State=="要確認"?"確認待ち・エラー":"中断";
            }
            t.Approval=approval;
            if(r.State!="作業中" && r.State!="不明") t.Waiting=false;
            if(t.Waiting && now-t.Progress>=TimeSpan.FromMinutes(d.Stall)){
                Problems[r.Key]=d.Stall+"分以上更新なし（推定）";
                Anomalies.Add(r.Key);
                if(!t.Stuck){t.Stuck=true;stale++;}
            }
            t.State=r.State;t.Stamp=r.Utc;
        }
        foreach(var key in trace.Where(p=>p.Value.Seen<now.AddHours(-1)).Select(p=>p.Key).ToArray())trace.Remove(key);
        var observed=new HashSet<string>();
        foreach(var q in s.Quotas.Where(x=>x.Fresh(now)).GroupBy(Desk.Name).Select(g=>g.OrderByDescending(x=>x.Utc).First())){
            var key=Desk.Name(q)+"\n"+(Kimi.Period(q)??q.ResetUtc.Ticks.ToString());
            observed.Add(key);
            bool critical=q.Remaining<=d.Threshold;
            if(critical){if(low.Add(key))limited++;}
            else low.Remove(key);
            var h=Desk.Hours(d,q,now);
            bool near=h.HasValue && h.Value>0 && h.Value<=1;
            if(near && !critical){if(soon.Add(key))early++;}
            else if(!near)soon.Remove(key);
            if(critical || near)Risks.Add(q.Provider);
        }
        low.IntersectWith(observed);soon.IntersectWith(observed);
        bool skip=first || Desk.Silent(d,now.ToLocalTime().Hour); first=false;
        if(skip)return "";
        var parts=new List<string>();
        if(approvals>0 && d.NotifyApproval)parts.Add("承認・入力待ち "+approvals+"件");
        if(check>0 && d.NotifyCheck)parts.Add("要確認・中断 "+check+"件");
        if(stale>0 && d.NotifyStall)parts.Add("更新停止の可能性 "+stale+"件");
        if(limited>0 && d.NotifyLow)parts.Add("残量 "+d.Threshold+"% 以下 "+limited+"枠");
        if(early>0 && d.NotifySoon)parts.Add("1時間以内に枯渇の見込み "+early+"枠");
        if(done>0 && d.NotifyDone)parts.Add("応答終了 "+done+"件");
        return String.Join("　",parts);
    }
 }
}
