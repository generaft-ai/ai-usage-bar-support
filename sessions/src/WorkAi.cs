using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Globalization;

namespace UsageSessions
{
    // Only record confirmed requests. No chat bodies, API keys, browser data or individual report rows.
    internal sealed class WorkEvent
    {
        public string Id,Service;
        public long Utc;
        public bool Api;
        public int? Tokens;
    }
    internal sealed class WorkImport
    {
        public WorkUsageSummary Summary;
        public long ReadUtc;
        public string File;
    }
    internal sealed class WorkPrefs
    {
        public string Default="";
        public WorkImport Microsoft,Google;
        public List<WorkEvent> Entries=new List<WorkEvent>();
        internal WorkImport Get(bool ms){return ms?Microsoft:Google;}
        internal void Set(bool ms,WorkImport record){if(ms)Microsoft=record;else Google=record;}
        internal void Check(){
            if(Default!="" && !WorkAi.Known(Default) || Entries==null || Entries.Count>20000)throw new FormatException();
            foreach(var e in Entries){
                Guid id;
                if(e==null || !Guid.TryParseExact(e.Id,"N",out id) || !WorkAi.Known(e.Service) ||
                    e.Utc<new DateTime(1970,1,1).Ticks || e.Utc>DateTime.MaxValue.Ticks ||
                    (e.Api && e.Service!=WorkAi.Gemini) || (!e.Api && e.Tokens!=null) || e.Tokens<0)throw new FormatException();
            }
            if(Entries.Select(e=>e.Id).Distinct().Count()!=Entries.Count)throw new FormatException();
            foreach(var item in new[]{Microsoft,Google})if(item!=null &&
                (item.Summary==null || item.ReadUtc<1 || item.ReadUtc>DateTime.MaxValue.Ticks))throw new FormatException();
        }
        internal void Merge(Snapshot data){
            foreach(var item in Entries){
                if(!data.Providers.Contains(item.Service))data.Providers.Add(item.Service);
                data.Rows.Add(new Row{Provider=item.Service,Id="work-ai:"+item.Id,
                    Utc=new DateTime(item.Utc,DateTimeKind.Utc),Model=item.Api?"Gemini API":"公式サイト",
                    State=item.Api?"完了":"不明",Title=item.Api?"API の回答を受信":"公式サイトで送信（本人確認）",
                    Detail=item.Api?(item.Tokens.HasValue?"今回の合計 "+item.Tokens+" トークン":"トークン数未取得"):
                        "送信操作を本人が記録。回答の完了・残量は未確認"});
            }
        }
    }
    internal static class WorkAi
    {
        internal const string Copilot="Microsoft 365 Copilot",Gemini="Gemini";
        internal static bool Known(string name){return name==Copilot || name==Gemini;}
        // Sharing these two opt-in summaries must not enable desktop task dispatch,
        // profile logins, receipts, or access to an organisation's reports.
        internal static readonly string[] ShareSources=Feeds.Sources.Concat(new[]{Copilot,Gemini}).ToArray();
        internal static bool Recorded(Row row){
            Guid id;
            return row.Id!=null && row.Id.StartsWith("work-ai:",StringComparison.Ordinal) &&
                Guid.TryParseExact(row.Id.Substring(8),"N",out id);
        }
        internal static bool ShareItem(PromptItem item){
            if(!Known(item.Provider))return Feeds.Sources.Contains(item.Provider);
            // Sharing.Check also validates the canonical monthly activity payload.
            return item.Kind=="activity" || item.Kind=="quota" &&
                System.Text.RegularExpressions.Regex.IsMatch(item.Text??"",
                    @"\A(?:5時間|週間|月間|契約枠)   残り (?:100|(?:0|[1-9][0-9]?)(?:\.[0-9])?)%\z");
        }
        internal static string Site(bool ms){return ms?"https://m365.cloud.microsoft/chat":"https://gemini.google.com/app";}
        internal static string Admin(bool ms){return ms?"https://admin.microsoft.com/":"https://admin.google.com/";}
        internal static bool Open(bool ms,bool admin=false){
            try{using(Process.Start(new ProcessStartInfo(admin?Admin(ms):Site(ms)){UseShellExecute=true})){}return true;}
            catch{return false;}
        }
        internal static string Guard(string value){
            if(String.IsNullOrWhiteSpace(value))return "質問を書いてください。";
            if(value.Length>8000)return "8,000 文字以内で入力してください。";
            if(System.Text.RegularExpressions.Regex.IsMatch(value,@"(?i)(?:AIza[\w-]{30,}|AQ\.[\w-]{20,}|ya29\.[\w-]{20,})"))
                return "API キーや認証情報の可能性があります。除いてください。";
            return Route.Guard(value);
        }
        static readonly object gate=new object();
        static readonly string Store=Path.Combine(Feeds.Root,"work-ai-v1.bin");
        static JavaScriptSerializer Codec(){return new JavaScriptSerializer{MaxJsonLength=5000000,RecursionLimit=12};}
        static volatile WorkPrefs current;
        internal static bool Failed{get;private set;}
        internal static WorkPrefs Current{
            get{
                if(current!=null)return current;
                lock(gate){
                    if(current!=null)return current;
                    try{current=Read(Store);}
                    catch{Failed=true;current=new WorkPrefs();}
                    return current;
                }
            }
        }
        internal static WorkPrefs Read(string path){
            var f=new FileInfo(path);
            if(!f.Exists)return new WorkPrefs();
            if(f.Length>5600000 || (f.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            var d=Codec().Deserialize<WorkPrefs>(Desk.Unseal(File.ReadAllBytes(path)));
            if(d==null)throw new FormatException();
            d.Check();return d;
        }
        internal static WorkPrefs Next(WorkPrefs d,Action<WorkPrefs> change){
            var next=new WorkPrefs{Default=d.Default,Microsoft=d.Microsoft,Google=d.Google,Entries=d.Entries.ToList()};
            change(next);next.Check();return next;
        }
        internal static void Update(Action<WorkPrefs> change){
            lock(gate){
                var old=Current;
                if(Failed)throw new IOException();
                var next=Next(old,change);
                Desk.Write(Store,Desk.Seal(Codec().Serialize(next)));
                current=next;
            }
        }
        internal static void Record(bool ms,bool api,int? tokens){
            Update(d=>d.Entries.Add(new WorkEvent{Id=Guid.NewGuid().ToString("N"),Service=ms?Copilot:Gemini,
                Utc=DateTime.UtcNow.Ticks,Api=api,Tokens=tokens}));
        }
        internal static string AdminCsv(bool ms,WorkImport record){
            var a=record.Summary;
            Func<object,string> n=x=>x==null?"":Convert.ToString(x,CultureInfo.InvariantCulture);
            return "サービス,対象アカウント数,利用アカウント数,"+(ms?"プロンプト数":"利用回数")+
                ",最終利用日（対象期間外を含む）,レポート更新日,集計日数,読込日時（UTC）,注記\r\n"+
                String.Join(",",ms?Copilot:Gemini,n(a.Rows),n(a.Active),n(a.Interactions),
                    a.Latest.HasValue?a.Latest.Value.ToString("yyyy-MM-dd",Activity.Iso):"",
                    a.AsOf.HasValue?a.AsOf.Value.ToString("yyyy-MM-dd",Activity.Iso):"",
                    n(a.PeriodDays),new DateTime(record.ReadUtc,DateTimeKind.Utc).ToString("u",Activity.Iso),
                    "管理者CSVの集計。空欄は未確認。個人の記録と合算しないでください。")+"\r\n";
        }
    }
}
