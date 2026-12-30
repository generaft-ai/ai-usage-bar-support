using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Net;
using System.Text;
using System.Xml;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal sealed class Renewal
    {
        public string AI="", Day="", Deadline="";
        public bool Ignore,Average;
        public int Every; // 0 = one date, 1 = monthly, 12 = annual
        internal static DateTime? Parse(string s)
        {
            if(s=="")return null;
            DateTime d=DateTime.ParseExact(s,"yyyy-MM-dd",Activity.Iso);
            if(d.Year<1970 || d.Year>9997)throw new FormatException();
            return d;
        }
        internal static string Format(DateTime? d){return d.HasValue?d.Value.ToString("yyyy-MM-dd",Activity.Iso):"";}
        internal DateTime? Next(DateTime from)
        {
            var date=Parse(Day);
            if(!date.HasValue || date.Value>=from.Date)return date;
            if(Every==0)return null;
            DateTime first=date.Value;
            int gap=(from.Year-first.Year)*12+from.Month-first.Month;
            int n=(gap/Every)*Every;
            DateTime next=first.AddMonths(n);
            return next>=from.Date?next:first.AddMonths(n+Every);
        }
    }

    // The only network operation in this feature is a user-initiated public ECB download.
    internal sealed class DollarRate
    {
        public decimal Value;
        public string Day="";
        public bool ECB;
        internal string Source {get{return ECB?"ECB 参考値（JPY/EUR ÷ USD/EUR）":"本人入力";}}
        internal string Label {get{return Day+"   "+Source+"   1 USD = "+MonthlyRow.Number(Value)+" 円";}}
        internal void Validate()
        {
            if(!Renewal.Parse(Day).HasValue || Renewal.Parse(Day)>DateTime.Today.AddDays(1) || Value<=0 || Value>10000m || Decimal.Round(Value,6)!=Value)throw new FormatException();
        }
        internal static DollarRate Read(Stream input,DateTime today)
        {
            var rate=new DollarRate{ECB=true};
            var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536,CheckCharacters=true};
            decimal yen=0,dollar=0;int level=-1;
            using(var xml=XmlReader.Create(input,settings)){
                while(xml.Read()){
                    if(xml.LocalName!="Cube" || xml.NamespaceURI!="http://www.ecb.int/vocabulary/2002-08-01/eurofxref")continue;
                    if(xml.NodeType==XmlNodeType.EndElement && xml.Depth==level){level=-1;continue;}
                    if(xml.NodeType!=XmlNodeType.Element)continue;
                    string day=xml.GetAttribute("time");
                    if(day!=null){
                        if(rate.Day!="" || day=="" || xml.IsEmptyElement)throw new FormatException();
                        rate.Day=day;level=xml.Depth;continue;
                    }
                    string currency=xml.GetAttribute("currency");
                    if(currency!="JPY" && currency!="USD")continue;
                    if(level<0 || xml.Depth!=level+1)throw new FormatException();
                    decimal value=decimal.Parse(xml.GetAttribute("rate"),NumberStyles.AllowDecimalPoint,Activity.Iso);
                    if(value<=0m || value>100000m || (currency=="JPY"?yen:dollar)!=0)throw new FormatException();
                    if(currency=="JPY")yen=value;else dollar=value;
                }
            }
            DateTime? when=Renewal.Parse(rate.Day);
            if(!when.HasValue || when<today.Date.AddDays(-10) || when>today.Date.AddDays(1) || yen<=0 || dollar<=0)throw new FormatException();
            rate.Value=Decimal.Round(yen/dollar,6);
            if(rate.Value<=0 || rate.Value>10000m)throw new FormatException();
            return rate;
        }
        internal static DollarRate Fetch()
        {
            // Older projects targeting .NET 4 may default to SSL3/TLS1.0.
            // Leave OS defaults and newer protocol policies untouched.
            int protocols=(int)ServicePointManager.SecurityProtocol;
            if(protocols!=0 && (protocols & ~1023)==0)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var req=(HttpWebRequest)WebRequest.Create("https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml");
            req.Method="GET";req.AllowAutoRedirect=false;req.UseDefaultCredentials=false;
            req.Timeout=9000;req.ReadWriteTimeout=7000;req.KeepAlive=false;
            using(var response=(HttpWebResponse)req.GetResponse()){
                if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>65536)throw new IOException();
                using(var input=response.GetResponseStream())return Read(input,DateTime.Today);
            }
        }
    }

    internal sealed class FinanceSettings
    {
        public List<Renewal> Dates=new List<Renewal>();
        public DollarRate Rate;
        static readonly byte[] Salt=Encoding.ASCII.GetBytes("Sessions.Finance.1");
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=200000,RecursionLimit=8};}
        static string Target(string root){return Path.Combine(root,"finance-v1.json");}
        internal void Validate()
        {
            if(Rate!=null)Rate.Validate();
            if(Dates==null || Dates.Count>256)throw new FormatException();
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var r in Dates){
                if(r==null || string.IsNullOrWhiteSpace(r.AI) || Feeds.Clean(r.AI,64)!=r.AI || !keys.Add(r.AI) ||
                    (r.Every!=0 && r.Every!=1 && r.Every!=12))throw new FormatException();
                Renewal.Parse(r.Day);Renewal.Parse(r.Deadline);
            }
        }
        internal FinanceSettings Copy(){return new FinanceSettings{Dates=Dates.ToList(),Rate=Rate};}
        internal static FinanceSettings Load(string root)
        {
            var path=Target(root);
            if(!File.Exists(path))return new FinanceSettings();
            var record=Feeds.Parse(Sharing.ReadPrivate(path));
            var bytes=Convert.FromBase64String((string)Feeds.Get(record,"protected"));
            var x=Json().Deserialize<FinanceSettings>(Utf8.GetString(ProtectedData.Unprotect(bytes,Salt,DataProtectionScope.CurrentUser)));
            x.Validate();return x;
        }
        internal void Save(string root)
        {
            Validate();
            string data=Convert.ToBase64String(ProtectedData.Protect(Utf8.GetBytes(Json().Serialize(this)),Salt,DataProtectionScope.CurrentUser));
            Sharing.WritePrivate(Target(root),new Dictionary<string,string>{{"protected",data}});
        }
    }

    internal sealed class SpendLine
    {
        internal MonthlyRow Entry;
        internal decimal? Yen,Dollar,NextYen,NextDollar,PreviousYen,PreviousDollar;
        internal DateTime? RenewalDay,CancelDay;
        internal string Reason="",Upcoming="",Plan="",PlanSource="";
        internal bool Duplicate,Low,Unknown,Issue,MultiplePlans;
        internal int? Done;
        internal int Count;
        internal static string Money(decimal? y,decimal? d)
        {
            return !y.HasValue && !d.HasValue?"—":(y.HasValue?"¥"+MonthlyRow.Number(y):"")+(y.HasValue && d.HasValue?" / ":"")+(d.HasValue?"$"+MonthlyRow.Number(d):"");
        }
        internal static string Unit(decimal? yen,decimal? usd,int? n)
        {
            return !(n>0)?"—":Money(yen.HasValue?(decimal?)decimal.Round(yen.Value/n.Value,2):null,usd.HasValue?(decimal?)decimal.Round(usd.Value/n.Value,2):null);
        }
        internal string Paid {get{return Money(Yen,Dollar);}}
        internal string Forecast {get{return Money(NextYen,NextDollar);}}
        internal string Previous {get{return Money(PreviousYen,PreviousDollar);}}
        internal string Tags {get{return string.Join("・",new[]{Issue?"要確認":"",Duplicate?"同額複数":"",MultiplePlans?"複数プラン":"",Low?"低利用候補":"",Unknown?"会話不明":""}.Where(x=>x!=""));}}
        internal decimal? PerDay(decimal? amount)
        {
            return amount.HasValue && Entry.Activity!=null && Entry.Activity.Days>0?
                (decimal?)decimal.Round(amount.Value/Entry.Activity.Days,2):null;
        }
        internal string Daily {get{return Money(PerDay(Yen),PerDay(Dollar));}}
        internal string Who {get{return Entry.Mine?"自分":"共有 / "+Entry.Person;}}
        internal static string Sum(List<SpendLine> group,bool forecast)
        {
            var y=group.Select(x=>forecast?x.NextYen:x.Yen).Where(x=>x.HasValue).ToList();
            var d=group.Select(x=>forecast?x.NextDollar:x.Dollar).Where(x=>x.HasValue).ToList();
            return Money(y.Count==0?(decimal?)null:y.Sum(),d.Count==0?(decimal?)null:d.Sum());
        }
        internal static string SumYen(List<SpendLine> group,bool forecast,DollarRate rate)
        {
            if(rate==null)return "—";
            decimal? total=null;
            foreach(var x in group){
                var y=forecast?x.NextYen:x.Yen;var d=forecast?x.NextDollar:x.Dollar;
                if(y.HasValue || d.HasValue)total=(total??0)+(y??0)+(d??0)*rate.Value;
            }
            return total.HasValue?"約 ¥"+MonthlyRow.Number(decimal.Round(total.Value,0,MidpointRounding.AwayFromZero)):"—";
        }
        internal string Equivalent(DollarRate rate)
        {
            if(rate==null || !Dollar.HasValue)return "—";
            return "約 ¥"+MonthlyRow.Number(decimal.Round(Dollar.Value*rate.Value+(Yen??0),0,MidpointRounding.AwayFromZero));
        }
    }

    // A receipt sum, an entered bill and an extrapolation are different measures.
    // Never add a receipt total or an account meter to a declared monthly fee.
    internal static class SpendReport
    {
        static List<MonthlyRow> Aggregate(string month,List<Activity> usage,List<Bill> bills,
            List<KeyValuePair<string,PromptItem>> peers,ReceiptCache receipts)
        {
            var all=MonthlyRow.Build(month,usage,bills,peers);
            foreach(var ai in Feeds.Sources){
                var account=AccountData.Local(ai,month,receipts);
                if(account.Empty)continue;
                var own=all.FirstOrDefault(x=>x.Mine && x.Provider==ai);
                if(own==null){own=new MonthlyRow{Provider=ai};all.Add(own);}
                own.Account=account;
            }
            return all;
        }
        // An optional rolling mean uses completed, consecutive months only. It
        // stops at a plan, currency or fee change, conflicting rows or a gap.
        static bool Average(SpendLine x,DateTime month,DateTime today,List<Bill> bills,List<Receipt> local,List<Receipt> current)
        {
            var b=x.Entry.Bill;
            bool useFee=b!=null && b.Fee.HasValue;
            if(!useFee && (current.Count!=1 || current[0].Amount<=0 || string.IsNullOrEmpty(current[0].Plan)))return false;
            string plan=useFee?b.Plan:current[0].Plan,currency=useFee?b.Currency:current[0].Currency;
            if(string.IsNullOrWhiteSpace(plan) || !string.Equals(plan,x.Plan,StringComparison.OrdinalIgnoreCase))return false;
            var values=new List<decimal>();
            DateTime last=today.Date>=month.AddMonths(1)?month:month.AddMonths(-1);
            Receipt newer=useFee?null:current[0];
            for(int i=0;i<3;i++){
                string key=Activity.Period(last.AddMonths(-i));
                if(useFee){
                    var found=bills.Where(t=>t.Month==key && t.Provider==x.Entry.Provider).ToList();
                    if(found.Count!=1)break;
                    var a=found[0];
                    if(a.Currency!=currency || a.Fee!=b.Fee || !string.Equals(a.Plan,plan,StringComparison.OrdinalIgnoreCase) ||
                        a.Estimate || !a.Usage.HasValue)break;
                    values.Add(a.Usage.Value);
                }else{
                    var payments=local.Where(a=>Activity.Period(a.Day)==key).ToList();
                    if(payments.Count!=1)break;
                    var payment=payments[0];
                    if(payment.Amount<=0 || payment.Currency!=currency || !string.Equals(payment.Plan,plan,StringComparison.OrdinalIgnoreCase) ||
                        (newer.Day!=payment.Day && Math.Abs((newer.Day-payment.Day.AddMonths(1)).TotalDays)>3))break;
                    values.Add(payment.Amount);newer=payment;
                }
            }
            if(values.Count<2)return false;
            decimal mean=decimal.Round(values.Average(),currency=="JPY"?0:2,MidpointRounding.AwayFromZero);
            decimal total=mean+(useFee?b.Fee.Value:0m);
            if(currency=="JPY")x.NextYen=total;else x.NextDollar=total;
            x.Reason=(useFee?"登録固定費 ＋ 本人申告の従量平均":"領収書の支払平均（固定費込みの想定）")+
                "   "+Activity.Period(last.AddMonths(1-values.Count))+" ～ "+Activity.Period(last)+"   "+currency+" "+
                string.Join(" / ",values.AsEnumerable().Reverse().Select(v=>MonthlyRow.Number(v)))+" → 平均 "+MonthlyRow.Number(mean);
            return true;
        }
        static void Predict(SpendLine x,Renewal manual,DateTime month,DateTime today,List<Bill> bills,List<Receipt> local,List<Receipt> current,List<Receipt> previous)
        {
            string nextKey=Activity.Period(month.AddMonths(1));
            var entry=x.Entry;
            if(manual!=null){
                x.CancelDay=Renewal.Parse(manual.Deadline);
                x.RenewalDay=manual.Next(month.AddMonths(1));
                if(x.RenewalDay.HasValue)x.Upcoming="本人登録"+(manual.Every==1?"（毎月）":manual.Every==12?"（毎年）":"（1 回）");
                if(manual.Ignore){x.Reason="自動予測をオフ";return;}
            }
            if(x.Issue){x.Reason="共有に競合あり";return;}
            if(manual!=null && manual.Day!="" && (!x.RenewalDay.HasValue || Activity.Period(x.RenewalDay.Value)!=nextKey)){
                x.Reason="登録した更新日が翌月にありません";return;
            }
            if(!x.RenewalDay.HasValue && entry.Mine && current.Count==1 && previous.Count==1 && current[0].Currency==previous[0].Currency &&
                string.Equals(current[0].Plan,previous[0].Plan,StringComparison.OrdinalIgnoreCase) &&
                current[0].Amount>0 && current[0].Amount==previous[0].Amount && Math.Abs((current[0].Day-previous[0].Day.AddMonths(1)).TotalDays)<=3){
                x.RenewalDay=month.AddMonths(1).AddDays(Math.Min(Math.Max(previous[0].Day.Day,current[0].Day.Day),DateTime.DaysInMonth(month.AddMonths(1).Year,month.AddMonths(1).Month))-1);
                x.Upcoming="推定（2 か月連続の同額支払い）";
            }
            bool average=manual!=null && manual.Average && entry.Mine;
            if(average && Average(x,month,today,bills,local,current))return;
            string fallback=average?"（平均の条件を満たさず通常予測）":"";
            var b=entry.Bill;
            if(b!=null && b.Fee.HasValue){
                decimal estimate=b.Fee.Value+(b.Usage??0);
                if(b.Currency=="JPY")x.NextYen=estimate;else x.NextDollar=estimate;
                x.Reason=fallback+"登録固定費"+(b.Usage.HasValue?" ＋ 対象月の従量分"+(b.Estimate?"（概算）":"（申告）"):"のみ（従量分不明）");return;
            }
            if(x.Duplicate){x.Reason="同額複数のため予測対象外";return;}
            if(x.MultiplePlans){x.Reason="複数プランのため予測対象外";return;}
            if(x.Yen.HasValue || x.Dollar.HasValue){
                x.NextYen=x.Yen;x.NextDollar=x.Dollar;
                x.Reason=fallback+"対象月の支払額が翌月も続く場合（単発・年払いの可能性あり）";return;
            }
            x.Reason="根拠となる固定費または対象月の支払いが不明";
        }
        internal static List<SpendLine> Build(Snapshot snap,DateTime month,DateTime today,List<Bill> bills,
            List<KeyValuePair<string,PromptItem>> peers,ReceiptCache receipts,FinanceSettings options)
        {
            month=new DateTime(month.Year,month.Month,1);
            string period=Activity.Period(month),old=Activity.Period(month.AddMonths(-1));
            var usage=Activity.Local(snap);
            var active=Aggregate(period,usage,bills,peers,receipts);
            var before=Aggregate(old,usage,bills,peers,receipts);
            var previous=before.ToDictionary(x=>Tuple.Create(x.Person,x.Provider));
            foreach(var p in before.Where(x=>x.Account!=null))
                if(!active.Any(y=>p.Person==y.Person && p.Provider==y.Provider))active.Add(new MonthlyRow{Person=p.Person,Provider=p.Provider});
            foreach(var ai in Feeds.Sources.Concat(options.Dates.Select(r=>r.AI)).Distinct())
                if(!active.Any(y=>y.Mine && y.Provider==ai))active.Add(new MonthlyRow{Provider=ai});
            var completed=snap.Rows.Where(x=>x.Utc.Kind==DateTimeKind.Utc && x.Utc.Year>=1970 && x.Utc<=DateTime.UtcNow.AddMinutes(2) && !String.IsNullOrEmpty(x.Id) &&
                    !String.IsNullOrEmpty(x.Provider) && !snap.Children.Contains(x.Key))
                .GroupBy(x=>x.Key).Select(g=>g.OrderByDescending(x=>x.Utc).First())
                .Where(x=>Activity.Period(x.Utc.ToLocalTime())==period)
                .GroupBy(x=>x.Provider).ToDictionary(g=>g.Key,g=>g.Count(x=>x.State=="完了" && !(x.Detail??"").Contains("中止")));
            var list=new List<SpendLine>();
            foreach(var r in active.OrderBy(x=>x.Mine?0:1).ThenBy(x=>x.Person).ThenBy(x=>x.Provider)){
                var x=new SpendLine{Entry=r,Issue=r.AccountConflict || r.ActivityConflict || r.Conflict};
                if(r.Account!=null){
                    x.Yen=r.Account.Jpy;x.Dollar=r.Account.Usd;
                    x.Plan=r.Account.Plan;x.PlanSource=r.Account.Origin;
                }
                if(x.Plan=="" && r.Bill!=null && r.Bill.Plan!="" && !r.AccountConflict){x.Plan=r.Bill.Plan;x.PlanSource="本人入力";}
                MonthlyRow last;
                if(previous.TryGetValue(Tuple.Create(r.Person,r.Provider),out last) && last.Account!=null){
                    x.PreviousYen=last.Account.Jpy;x.PreviousDollar=last.Account.Usd;
                }
                int done;
                if(r.Mine && completed.TryGetValue(r.Provider,out done))x.Done=done;
                bool paid=(x.Yen>0 || x.Dollar>0 || (r.Bill!=null && r.Bill.Fee>0));
                x.Low=paid && !x.Issue && (today.Date-month).Days>=19 && r.Activity!=null && r.Activity.Days<=2 && (!r.Mine || snap.Errors==0);
                x.Unknown=paid && r.Activity==null;
                var local=receipts.Items.Where(q=>r.Mine && q.Provider==r.Provider).ToList();
                var now=local.Where(q=>Activity.Period(q.Day)==period).ToList();
                x.Count=now.Count;
                x.Duplicate=now.Where(a=>a.Amount>0).GroupBy(a=>new{a.Currency,a.Amount,a.Plan}).Any(g=>g.Count()>1);
                x.MultiplePlans=now.Where(a=>a.Amount>0 && !string.IsNullOrWhiteSpace(a.Plan)).Select(a=>a.Plan).Distinct(StringComparer.OrdinalIgnoreCase).Count()>1;
                Predict(x,r.Mine?options.Dates.FirstOrDefault(t=>t.AI==r.Provider):null,month,today,bills,local,now,local.Where(q=>Activity.Period(q.Day)==old).ToList());
                list.Add(x);
            }
            return list;
        }
    }
}
