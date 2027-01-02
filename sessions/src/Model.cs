using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal class Row
    {
        public string Provider, Id, Title, Model, State, Detail;
        // Local display metadata. Only literal settings, never reasoning text,
        // a current global default or an estimate inferred from token usage.
        internal string ModelSource="", EffortSource="";
        string effort="";
        internal string Effort {get{return effort;}set{effort=NormalizeEffort(value);}}
        internal static string NormalizeEffort(string value){
            if(String.IsNullOrEmpty(value) || value.Length>32)return "";
            string s=value.Trim().ToLowerInvariant();
            switch(s){
                case "minimal":case "low":case "medium":case "high":case "xhigh":case "max":
                case "ultra":case "auto":case "adaptive":case "standard":case "extended":
                case "on":case "off":case "none":case "default":case "normal":case "deep":
                case "xlow":case "balanced":case "fast":case "extra_high":return s;
                case "enabled":case "true":return "on";
                case "disabled":case "false":return "off";
                case "extra-high":case "extra high":return "extra_high";
                default:return "";
            }
        }
        internal static bool FromSetting(string source){
            return !String.IsNullOrEmpty(source) && (source.Contains("設定") || source.Contains("選択"));
        }
        internal string EffortName {
            get {
                switch(Effort){
                    case "":return "—";
                    case "on":return "オン";
                    case "off":return "オフ";
                    case "none":return "なし";
                    case "auto":return "自動";
                    case "default":return "既定";
                    case "xhigh":return "XHigh";
                    case "xlow":return "XLow";
                    case "extra_high":return "Extra High";
                    default:return Char.ToUpperInvariant(Effort[0])+Effort.Substring(1);
                }
            }
        }
        // The official Claude Code and Codex launchers can both use Fugu.
        // Keep the native provider and key for history, sharing and billing.
        // Only a known model on a native session changes its work-list and local report label.
        internal string WorkProvider {
            get {
                if((Provider!="Claude Code" && Provider!="Codex") || String.IsNullOrEmpty(Model) ||
                    String.IsNullOrEmpty(Id) ||
                    Id.IndexOf(':')>=0)return Provider;
                switch(Model.ToLowerInvariant()){
                    case "fugu":case "fugu-max":case "fugu-ultra":case "fugu-ultra-v1.0":
                    case "fugu-ultra-v1.1":case "fugu-cyber":case "fugu-max-v1.0":case "fugu-max-v2.0":
                    case "fugu[1m]":case "fugu-max[1m]":case "fugu-ultra[1m]":
                    case "sakana-namazu":return "Sakana";
                    default:return Provider;
                }
            }
        }
        internal string WorkProject="";
        public DateTime Utc;
        // Sorting, filtering and painting read the same key repeatedly. Keep
        // the key and both inputs together when a row is shared with a worker.
        sealed class Identity
        {
            internal readonly string Provider,Id,Key;
            internal Identity(string provider,string id)
            {
                Provider=provider;Id=id;Key=provider+"\n"+id;
            }
        }
        volatile Identity identity;
        public string Key
        {
            get
            {
                var cached=identity;
                string provider=Provider,id=Id;
                if(cached==null || !Object.ReferenceEquals(cached.Provider,provider) || !Object.ReferenceEquals(cached.Id,id))
                    identity=cached=new Identity(provider,id);
                return cached.Key;
            }
        }
    }
    internal class Quota
    {
        public string Provider, Label, Detail;
        // Only the official Codex account response can confirm weekly-only coverage.
        // Never infer it from a missing or expired short window in local logs.
        internal bool WeeklyOnly;
        // Muse may show a local calendar date with no clock time. Keep it
        // separate from ResetUtc to avoid inventing an exact reset instant.
        internal DateTime MuseResetDate;
        internal string MuseTokens="";
        // A Grok dashboard clock without a zone is for display only. Never
        // schedule a refresh, share an instant or calculate a countdown from it.
        internal string GrokResetClock="";
        public double Remaining;
        public DateTime ResetUtc, Utc;
        public bool Fresh(DateTime now)
        {
            if(Provider=="Muse" && MuseResetDate!=DateTime.MinValue &&
                now.ToLocalTime().Date>MuseResetDate.Date)return false;
            return Utc <= now.AddMinutes(2) && Utc > now.AddDays(-1) &&
                (ResetUtc == DateTime.MinValue ? Utc > now.AddMinutes(-30) : ResetUtc > now);
        }
        // An idle subscription window has no start instant yet. Only an
        // explicit null with zero usage from the official 5h meter sets this.
        internal bool SakanaAwaitingStart;
        internal string LocalPlan=String.Empty;
        internal bool SakanaApi {get{return Provider=="Sakana" && Detail=="Sakana API ・ プラン共通の利用枠";}}
        internal string ResetLocal {get{return ResetUtc.ToLocalTime().ToString(
            SakanaApi && Label=="5時間"?"M/d HH:mm:ss":"M/d HH:mm",CultureInfo.InvariantCulture);}}
        internal string DisplayPercent(bool used){
            double n=used?100-Remaining:Remaining;
            if(SakanaApi){
                // A short request can start the window while still rounding to 0.0%.
                if(n>0 && n<0.1)return "<0.1%";
                if(n>99.9 && n<100)return ">99.9%";
            }
            return n.ToString("0.#")+"%";
        }
        // The shared quota format is numeric. Keep comparison signs local to the UI.
        public string Percent { get { return Remaining.ToString("0.#") + "%"; } }
        // A pre-existing custom feed may have the same name as the local meter.
        // It must not make the new app reading available to the share dialog.
        internal bool LocalMeter { get { return Provider=="Muse" && Detail!="JSON" && Detail!="手動入力"; } }
        // Display only. Keep the original label for history, deduplication and sharing.
        public string DisplayLabel {
            get {
                string raw=Label??"";
                if(Provider!="Codex")return raw;
                string suffix=raw.EndsWith(" (2)",StringComparison.Ordinal)?" (2)":"";
                string window=raw.Substring(0,raw.Length-suffix.Length);
                int start=window.LastIndexOf(' ')+1;
                string period=window.Substring(start);
                if(period=="7日" || period=="週間" || period=="7日間" || period=="週")period="週間枠";
                else if(period=="5時間" || period=="5h")period="5時間枠";
                else return raw;
                return window.Substring(0,start)+period+suffix;
            }
        }
        public string Info { get { return DisplayLabel + "   残り " + DisplayPercent(false) + "   " + (WeeklyOnly?"5時間枠は対象外です。 ":"") + Detail + "   " + Utc.ToLocalTime().ToString("M/d HH:mm") + " 観測" +
            (ResetUtc == DateTime.MinValue ? (SakanaAwaitingStart?"   初回利用で5時間枠が始まります":"") :
            "   " + ResetLocal + (Provider=="Codex" || Provider=="Muse" || SakanaApi?" リセット予定":" 更新予定")); } }
    }

    // Each file is a snapshot. Never resolve a path, command, or URL from a feed.
    internal static class Feeds
    {
        // Sources also gates sharing, sign-in, task dispatch and billing. Keep
        // local usage-only providers out of those workflows.
        internal static readonly string[] Sources = {"Codex","Claude Code","Grok","Kimi","Antigravity","Sakana"};
        internal static readonly string[] QuotaSources = Sources.Concat(new[]{"Muse"}).ToArray();
        internal static readonly string[] States = {"作業中","要確認","待機","中断","完了","不明"};
        internal static readonly string UserRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AIUsageBar","Sessions");
        internal static readonly string Root = UserRoot;
        internal static readonly string Folder = Path.Combine(Root,"feeds");
        internal static string Clean(string s,int max)
        {
            s = Regex.Replace(s ?? "", @"[\p{C}\s]+"," ").Trim();
            return s.Length <= max ? s : s.Substring(0,max-1)+"…";
        }
        internal static Map Parse(string data)
        {
            if (data.Length > 1048576) throw new FormatException();
            return new JavaScriptSerializer {MaxJsonLength=1048576, RecursionLimit=12}.DeserializeObject(data) as Map;
        }
        internal static object Get(Map m,string k) { object o; return m!=null && m.TryGetValue(k,out o) ? o : null; }
        static string Str(Map m,string k,int max) { return Clean(Get(m,k) as string,max); }
        static object[] Items(Map d,string k)
        {
            object v=Get(d,k);
            return v == null ? new object[0] : (object[])v;
        }
        static DateTime Stamp(Map m,string k,DateTime fallback)
        {
            var s=Str(m,k,48);
            if(Get(m,k)==null) return fallback;
            DateTimeOffset value;
            if(!Regex.IsMatch(s,@"(Z|[+-]\d\d:\d\d)$") || !DateTimeOffset.TryParse(s,CultureInfo.InvariantCulture, DateTimeStyles.None,out value))
                throw new FormatException();
            return value.UtcDateTime;
        }
        public static double Number(object input)
        {
            if (!(input is int || input is long || input is decimal || input is double)) throw new FormatException();
            double n=Convert.ToDouble(input,CultureInfo.InvariantCulture);
            if (Double.IsNaN(n) || Double.IsInfinity(n)) throw new FormatException();
            return n;
        }
        public static string Read(string text,DateTime fileTime,List<Row> rows,List<Quota> quotas,string source)
        {
            var d=Parse(text);
            string provider=Str(d,"provider",32);
            if(provider=="" || provider.Length>30) throw new FormatException();
            provider=Sources.FirstOrDefault(x=>String.Equals(x,provider,StringComparison.OrdinalIgnoreCase)) ?? provider;
            var stamp=Stamp(d,"updatedAt",fileTime);
            var now=DateTime.UtcNow;
            if(stamp>now.AddMinutes(2)) throw new FormatException();
            var tmp=new List<Row>();
            var tmpQ=new List<Quota>();
            foreach(Map m in Items(d,"sessions"))
            {
                var id=Str(m,"id",100);
                var title=Str(m,"title",160);
                if(id=="" || title=="") throw new FormatException();
                var state=Str(m,"state",10);
                var when=Stamp(m,"updatedAt",stamp);
                if(!States.Contains(state) || when>now.AddMinutes(2)) throw new FormatException();
                if ((state=="作業中" || state=="要確認") && when<now.AddMinutes(-5)) state="不明";
                tmp.Add(new Row { Provider=provider, Id=source=="手動入力"?"manual:task":"feed:"+id, Title=title, Model=Str(m,"model",48), State=state, Utc=when, Detail=source+"  "+Str(m,"detail",140) });
            }
            foreach(Map m in Items(d,"quotas"))
            {
                var value=Number(Get(m,"remaining"));
                string label=Str(m,"label",24);
                if(value<0 || value>100 || label=="") throw new FormatException();
                var q=new Quota {Provider=provider,Label=label,Remaining=value,ResetUtc=Stamp(m,"resetAt",DateTime.MinValue),Utc=stamp,Detail=source};
                if(q.Fresh(now)) tmpQ.Add(q);
            }
            rows.AddRange(tmp); quotas.AddRange(tmpQ);
            return provider;
        }
        internal static void Save(string name,object data)
        {
            Directory.CreateDirectory(Folder);
            var file=Path.Combine(Folder,name+".json");
            var temp=file+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,new JavaScriptSerializer().Serialize(data),new UTF8Encoding(false));
                if(File.Exists(file)) File.Replace(temp,file,null);
                else File.Move(temp,file);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        internal static void ApplyTitles(List<Row> rows)
        {
            var file=new FileInfo(Path.Combine(Root,"overrides.json"));
            if(!file.Exists || file.Length>1048576 || (file.Attributes & FileAttributes.ReparsePoint)!=0) return;
            var index=rows.ToDictionary(x=>x.Key);
            var list=new JavaScriptSerializer{RecursionLimit=8,MaxJsonLength=1048576}.DeserializeObject(File.ReadAllText(file.FullName)) as object[];
            foreach(Map m in list)
            {
                Row row;
                if(!index.TryGetValue(Str(m,"provider",30)+"\n"+Str(m,"id",100),out row)) continue;
                var title=Str(m,"title",160);
                if(title!="" && row.Utc!=DateTime.MinValue && row.Utc<=Stamp(m,"until",DateTime.MaxValue)) row.Title=title;
            }
        }
        internal static string ManualName(string provider)
        {
            return "manual-"+BitConverter.ToString(Encoding.UTF8.GetBytes(provider)).Replace("-","");
        }
        internal static void SaveManual(string provider,string task,string state,string model,string label,decimal? remaining,DateTime reset)
        {
            var values=new List<object>();
            if(remaining.HasValue)
                values.Add(new {label=label,remaining=remaining.Value,resetAt=reset==DateTime.MinValue ? null : reset.ToUniversalTime().ToString("o")});
            var rows=new List<object>();
            if(task!="") rows.Add(new {id="manual",title=task,state=state,model=model});
            Save(ManualName(provider),new {provider=provider,updatedAt=DateTime.UtcNow.ToString("o"),sessions=rows,quotas=values});
        }
    }
    internal partial class Snapshot
    {
        internal List<Row> Rows = new List<Row>();
        internal List<Quota> Quotas = new List<Quota>();
        internal List<string> Providers = new List<string>(Feeds.Sources);
        internal IEnumerable<string> QuotaProviders { get { return Feeds.QuotaSources.Concat(Providers).Distinct(); } }
        internal HashSet<string> Children = new HashSet<string>();
        internal HashSet<string> Live = new HashSet<string>();
        internal int Errors;
        internal DateTime Loaded;
        internal static Snapshot Load()
        {
            var s=new Snapshot();
            try {
                s.Rows=Collectors.Scan();
                s.Quotas=Collectors.Quotas();
                s.Children=new HashSet<string>(s.Rows.Where(x=>Collectors.IsChild(x.Provider,x.Id)).Select(x=>x.Key));
                s.Live=new HashSet<string>(s.Rows.Where(x=>Collectors.IsLive(x.Provider,x.Id)).Select(x=>x.Key));
            } catch { s.Errors++; }
            try
            {
                Directory.CreateDirectory(Feeds.Folder);
                foreach(var path in Directory.EnumerateFiles(Feeds.Folder,"*.json"))
                {
                    try
                    {
                        var info=new FileInfo(path);
                        if(info.Length>1048576 || (info.Attributes & FileAttributes.ReparsePoint)!=0) throw new FormatException();
                        string src=info.Name.StartsWith("manual-") ? "手動入力" : info.Name=="claude-status.json" ? "Claude statusLine" : "JSON";
                        var provider=Feeds.Read(File.ReadAllText(path),info.LastWriteTimeUtc,s.Rows,s.Quotas,src);
                        if(!s.Providers.Contains(provider)) s.Providers.Add(provider);
                    }
                    catch { s.Errors++; }
                }
            } catch { s.Errors++; }
            s.Quotas=s.Quotas.Where(q=>q.Fresh(DateTime.UtcNow)).GroupBy(x=>x.Provider+"\n"+x.Label+"\n"+x.Detail)
                .Select(g=>g.OrderByDescending(x=>x.Utc).First()).OrderBy(x=>x.ResetUtc).ToList();
            s.Rows=s.Rows.GroupBy(x=>x.Key).Select(g=>g.OrderByDescending(x=>x.Utc).First()).ToList();
            try { Feeds.ApplyTitles(s.Rows); } catch { s.Errors++; }
            s.Loaded=DateTime.Now;
            return s;
        }
    }
}
