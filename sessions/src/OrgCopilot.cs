using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    // https://learn.microsoft.com/microsoft-365/copilot/extensibility/api/admin-settings/reports/copilotreportroot-getmicrosoft365copilotusageuserdetail?pivots=graph-v1
    // v1.0 returns a single 200 CSV stream for licensed users. No nextLink or
    // download URL is followed. The JSON version is a different (preview) API.
    internal static class OrgCopilot
    {
        internal const string Endpoint="https://graph.microsoft.com/v1.0/copilot/reports/getMicrosoft365CopilotUsageUserDetail(period='D28')";
        const int Days=28, MaxRows=100000, MaxBytes=32*1024*1024;
        const string Bad="Microsoft 365 Copilot の利用レポートを確認できません。時間をおいてもう一度お試しください。";
        const string Large="Copilot のレポートが上限（32 MiB または 10 万件）を超えました。";
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

        static string Key(string value)
        {
            return value.Normalize(NormalizationForm.FormKC).Replace(" ","").ToUpperInvariant();
        }

        static int Column(string[] headers,params string[] aliases)
        {
            int index=-1;
            foreach(string alias in aliases){
                int i=Array.IndexOf(headers,Key(alias));
                if(i<0)continue;
                if(index>=0)throw new FormatException(Bad);
                index=i;
            }
            return index;
        }

        static string Cell(string[] row,int index)
        {
            if(index<0)return null;
            string s=row[index];
            return s=="" || s=="-" || s=="—" || s=="N/A"?null:s;
        }

        static int? Number(string s)
        {
            if(s==null)return null;
            int n;
            if(!Int32.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out n))
                throw new FormatException(Bad);
            return n;
        }

        static DateTime? Date(string s,DateTime today)
        {
            if(s==null)return null;
            DateTime d;
            if(!DateTime.TryParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d) ||
               d.Year<1970 || d>today)throw new FormatException(Bad);
            return DateTime.SpecifyKind(d,DateTimeKind.Utc);
        }

        internal static OrgReport Read(Func<string,string> get,DateTime nowUtc)
        {
            // Transport failures and cancellation must reach the scheduler intact.
            string body=get(Endpoint);
            if(String.IsNullOrEmpty(body) || body.IndexOf('\0')>=0 || body.IndexOf('\uFFFD')>=0)
                throw new FormatException(Bad);
            try{
                if(body.Length>MaxBytes || Utf8.GetByteCount(body)>MaxBytes)throw new FormatException(Large);
                using(var rows=WorkUsageCsv.Records(body).GetEnumerator()){
                    if(!rows.MoveNext())throw new FormatException(Bad);
                    var h=rows.Current.Select(Key).ToArray();
                    if(h.Any(String.IsNullOrEmpty) || h.Distinct().Count()!=h.Length)throw new FormatException(Bad);
                    int user=Column(h,"User Principal Name");
                    int refresh=Column(h,"Report Refresh Date");
                    int period=Column(h,"Report Period");
                    int last=Column(h,"Last Activity Date","Last Activity Date (UTC)");
                    int prompts=Column(h,"Prompts submitted for all apps","Prompts submitted (any app)","Prompts submitted");
                    int days=Column(h,"Active Usage Days for all apps","Active Days");
                    if(user<0 || refresh<0 || period<0 || (prompts<0 && days<0 && last<0) ||
                       (prompts<0 && days<0 && !h.Any(x=>x.Contains("COPILOT"))))
                        throw new FormatException(Bad);

                    var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var members=new List<OrgMember>();
                    var total=new WorkUsageSummary{PeriodDays=Days,Active=0,Interactions=0L};
                    while(rows.MoveNext()){
                        if(total.Rows>=MaxRows)throw new FormatException(Large);
                        var row=rows.Current;
                        if(row.Length!=h.Length || (row[period]!="28" && row[period]!="D28"))
                            throw new FormatException(Bad);
                        // Preserve Microsoft's own masked UPN, never join another
                        // data source or try to reverse a tenant's privacy choice.
                        string id=Cell(row,user);
                        if(id==null || id.Length>512 || id.Any(c=>Char.IsControl(c) ||
                           Char.GetUnicodeCategory(c)==UnicodeCategory.Format) ||
                           !ids.Add(id.Normalize(NormalizationForm.FormKC)))throw new FormatException(Bad);
                        DateTime? asOf=Date(Cell(row,refresh),nowUtc.Date);
                        DateTime? latest=Date(Cell(row,last),nowUtc.Date);
                        if(!asOf.HasValue || (total.Rows>0 && asOf!=total.AsOf) || latest>asOf)
                            throw new FormatException(Bad);
                        int? activeDays=Number(Cell(row,days));
                        long? count=Number(Cell(row,prompts));
                        if(activeDays>Days)throw new FormatException(Bad);
                        // A last activity date can fall outside the report window.
                        // Only period metrics count. Never sum app-specific columns.
                        bool? active=activeDays>0 || count>0 ? true :
                            (activeDays.HasValue || count.HasValue ? (bool?)false : null);
                        members.Add(new OrgMember{Name=id,Active=active,Latest=latest,Count=count});
                        total.Rows++;
                        total.Active+=active.HasValue?(active.Value?1:0):(int?)null;
                        total.Interactions+=count;
                        total.AsOf=asOf;
                        if(!total.Latest.HasValue || latest>total.Latest)total.Latest=latest;
                    }
                    if(total.Rows==0){total.Active=null;total.Interactions=null;}
                    return new OrgReport{Summary=total,Members=members};
                }
            }
            // Avoid passing through cell values or CSV-file instructions.
            catch(FormatException e){throw new FormatException(e.Message==Large?Large:Bad);}
            catch(ArgumentException){throw new FormatException(Bad);}
        }
    }
}
