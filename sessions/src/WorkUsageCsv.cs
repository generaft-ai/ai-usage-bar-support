using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    // No file name, raw row, user identifier or custom label crosses this boundary.
    internal sealed class WorkUsageSummary
    {
        public int Rows {get;set;}
        public int? Active {get;set;}
        public long? Interactions {get;set;}
        public DateTime? Latest {get;set;}
        public DateTime? AsOf {get;set;}
        public int? PeriodDays {get;set;}
    }

    internal static class WorkUsageCsv
    {
        const string Pick="PC 内に保存済みの CSV（UTF-8、1 MiB 以内）を選んでください。";
        const string Broken="CSV の列数や引用符を確認してください。編集前のカンマ区切り CSV を選んでください。";
        const string Mixed="複数の対象期間または更新日が含まれています。1 期間分だけを選んでください。";
        const string Conflicting="列や数値が一致しません。選択した AI のユーザー別 CSV を確認してください。";
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

        internal static WorkUsageSummary Read(string path,bool copilot)
        {
            byte[] bytes;
            try{
                if(String.IsNullOrEmpty(path) || path.Length>245 || path.Length<8 || path[1]!=':' || path[2]!='\\' ||
                    !Char.IsLetter(path[0]) || path.IndexOf(':',2)>=0 || !path.EndsWith(".csv",StringComparison.OrdinalIgnoreCase) ||
                    path!=Path.GetFullPath(path) || new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)
                    throw new FormatException(Pick);
                string parent=path.Substring(0,3);
                foreach(string part in path.Substring(3).Split('\\')){
                    parent=Path.Combine(parent,part);
                    if((File.GetAttributes(parent)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
                        throw new FormatException(Pick);
                }
                // Validates the final handle and prevents writes and deletion while reading.
                bytes=Sharing.ReadBytes(path);
            }catch(Exception e){
                if(e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                   e is NotSupportedException || e is System.Security.SecurityException || e is FormatException)
                    throw new FormatException(Pick);
                throw;
            }
            try{return Parse(Utf8.GetString(bytes),copilot);}
            catch(DecoderFallbackException){throw new FormatException(Pick);}
            finally{Array.Clear(bytes,0,bytes.Length);}
        }

        // Single pass, strict quoting. Retain only the current row and the set of
        // IDs needed to reject a duplicated or accidentally concatenated export.
        internal static IEnumerable<string[]> Records(string text)
        {
            int i=text[0]=='\uFEFF'?1:0;
            var row=new List<string>();
            var cell=new StringBuilder();
            while(i<text.Length){
                if(text[i]=='\r' || text[i]=='\n'){i++;continue;}
                row.Clear();
                for(;;){
                    if(row.Count>=256)throw new FormatException(Broken);
                    cell.Clear();
                    bool quoted=i<text.Length && text[i]=='"';
                    if(quoted)i++;
                    while(i<text.Length){
                        char ch=text[i];
                        if(!quoted && (ch==',' || ch=='\r' || ch=='\n'))break;
                        i++;
                        if(ch=='"'){
                            if(!quoted)throw new FormatException(Broken);
                            if(i>=text.Length || text[i]!='"'){quoted=false;break;}
                            i++;
                        }
                        if(cell.Length>=32768)throw new FormatException(Broken);
                        cell.Append(ch);
                    }
                    if(quoted)throw new FormatException(Broken);
                    row.Add(cell.ToString().Trim());
                    if(i>=text.Length || text[i]=='\r' || text[i]=='\n')break;
                    if(text[i++]!=',')throw new FormatException(Broken);
                }
                yield return row.ToArray();
            }
        }
        static string Key(string s)
        {
            return s.Normalize(NormalizationForm.FormKC).Replace(" ","").ToUpperInvariant();
        }
        static int Column(string[] headers,params string[] names)
        {
            int index=-1;
            foreach(var name in names){
                int found=Array.IndexOf(headers,Key(name));
                if(found<0)continue;
                if(index>=0 && index!=found)throw new FormatException(Conflicting);
                index=found;
            }
            return index;
        }
        static string Value(string[] row,int index)
        {
            if(index<0)return null;
            string v=row[index];
            return v=="" || v=="-" || v=="—" || v=="N/A" || v=="未確認"?null:v;
        }
        static int? Number(string value)
        {
            if(value==null)return null;
            int n;
            if(!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n))
                throw new FormatException("件数と日数には 0 以上の整数が必要です。元の CSV を確認してください。");
            return n;
        }
        static DateTime? Date(string value)
        {
            if(value==null)return null;
            DateTime date;
            if(!DateTime.TryParseExact(value,new[]{"yyyy-M-d","yyyy/M/d","yyyy年M月d日"},CultureInfo.InvariantCulture,
                DateTimeStyles.None,out date) || date.Year<1970 || date>DateTime.UtcNow.Date.AddDays(1))
                throw new FormatException("日付を確認できません。年・月・日の順で記録された CSV を選んでください。");
            // Preserve the report's calendar day during the JS serializer's
            // UTC conversion, including on PCs east of Greenwich.
            return DateTime.SpecifyKind(date,DateTimeKind.Utc);
        }
        static int? Period(string value)
        {
            if(value==null)return null;
            if(value.StartsWith("D",StringComparison.OrdinalIgnoreCase))value=value.Substring(1);
            if(value.EndsWith("日",StringComparison.Ordinal))value=value.Substring(0,value.Length-1);
            int? days=Number(value);
            if(!days.HasValue || days<1 || days>366)throw new FormatException(Mixed);
            return days;
        }
        static bool? Level(string value)
        {
            if(value==null)return null;
            switch(Key(value)){
                case "HIGH":case "MEDIUM":case "LOW":case "HIGHUSAGE":case "MEDIUMUSAGE":case "LOWUSAGE":
                case "高":case "中":case "低":return true;
                case "NOUSAGE":case "NONE":case "使用なし":case "利用なし":case "なし":return false;
                default:throw new FormatException("Gemini の使用レベルを確認できません。概要テーブルの CSV を選んでください。");
            }
        }

        // Microsoft admin and Graph user detail. "Last Activity Date" may predate
        // the selected period, so never use it to infer period activity.
        // https://learn.microsoft.com/microsoft-365/admin/activity-reports/microsoft-365-copilot-usage
        // https://learn.microsoft.com/microsoft-365/admin/activity-reports/microsoft-copilot-usage
        // https://learn.microsoft.com/microsoft-365/copilot/extensibility/api/admin-settings/reports/copilotreportroot-getmicrosoft365copilotusageuserdetail
        // Google documents summary fields, not a versioned CSV schema. Only
        // recognize known overall columns, never add per-app counts or tiers.
        // https://knowledge.workspace.google.com/admin/generative-ai/review-gemini-usage-in-your-organization
        internal static WorkUsageSummary Parse(string text,bool copilot)
        {
            if(String.IsNullOrEmpty(text) || text.Length>1048576 || text.IndexOf('\0')>=0 || Utf8.GetByteCount(text)>1048576)
                throw new FormatException(Pick);
            using(var rows=Records(text).GetEnumerator()){
                if(!rows.MoveNext())throw new FormatException(Broken);
                var h=rows.Current.Select(Key).ToArray();
                if(h.Any(x=>x=="") || h.Distinct().Count()!=h.Length)throw new FormatException(Broken);
                int msId=Column(h,"User Principal Name","ユーザー プリンシパル名");
                int email=Column(h,"Email","Email address","User email","メールアドレス","ユーザーのメールアドレス");
                int user=copilot?msId:email;
                if(user<0)user=Column(h,"User name","User","ユーザー名","ユーザー");
                int prompts=Column(h,"Prompts submitted (any app)","Prompts submitted","Prompts submitted for all apps",
                    "送信されたプロンプト (任意のアプリ)","送信されたプロンプト","すべてのアプリに対して送信されたプロンプト");
                int total=Column(h,"Total Gemini interactions","Total interactions","Gemini interactions",
                    "Gemini の合計使用回数","合計使用回数","Gemini の使用回数");
                int level=Column(h,"Overall usage","Overall usage level","Overall Gemini usage","全体的な使用状況","全体の使用レベル","全体的な使用レベル");
                int days=Column(h,"Active days","Active usage days for all apps","アクティブな日数","アクティブ日数","すべてのアプリのアクティブな使用日数");
                int last=Column(h,"Last Activity Date","Last Activity Date (UTC)","Last activity date (UTC (Universal Time Code))",
                    "最終アクティビティ日","最終アクティビティ日 (UTC)","最後のアクティビティ日 (UTC)","最後にアクティビティがあった日付 (UTC (世界時コード))");
                int refresh=Column(h,"Report Refresh Date","レポート更新日","レポートの更新日");
                int period=Column(h,"Report Period","レポート期間","レポートの期間");
                // UPN and last activity alone also occur in unrelated Microsoft
                // reports. Likewise a generic interaction count isn't a service.
                bool ms=h.Any(s=>s.Contains("COPILOT")) || prompts>=0;
                bool gemini=h.Any(s=>s.Contains("GEMINI")) || level>=0;
                if(user<0 || (copilot?gemini || !ms || (prompts<0 && days<0 && last<0)
                                      :ms || !gemini || (level<0 && total<0 && days<0)))
                    throw new FormatException(copilot?
                        "Copilot のユーザー別 CSV を選んでください。ユーザー名と送信されたプロンプトなどの列が必要です。":
                        "Gemini のユーザー別の概要テーブルを CSV で選んでください。メールアドレスと全体的な使用状況などの列が必要です。");
                var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var result=new WorkUsageSummary{Active=0,Interactions=0L};
                while(rows.MoveNext()){
                    var row=rows.Current;
                    if(row.Length!=h.Length)throw new FormatException(Broken);
                    var id=Value(row,user);
                    if(id==null || id.Length>512 || id.Any(Char.IsControl) || !ids.Add(id.Normalize(NormalizationForm.FormKC)))
                        throw new FormatException("ユーザー欄に空欄または重複があります。1 アカウント 1 行の CSV を選んでください。");
                    var asOf=Date(Value(row,refresh));
                    var length=Period(Value(row,period));
                    if(result.Rows>0 && (result.AsOf!=asOf || result.PeriodDays!=length))throw new FormatException(Mixed);
                    result.AsOf=asOf;result.PeriodDays=length;
                    var date=Date(Value(row,last));
                    if(date.HasValue && (!result.Latest.HasValue || date>result.Latest))result.Latest=date;
                    int? count=Number(Value(row,copilot?prompts:total));
                    int? activeDays=Number(Value(row,days));
                    if(activeDays>(length??366))throw new FormatException(Conflicting);
                    bool? active=count.HasValue?(bool?)(count>0):null;
                    // In Microsoft reports active days can be chat-only while
                    // prompts cover all apps. Prefer the reported prompt total.
                    if(!copilot){
                        bool? used=Level(Value(row,level));
                        if(active.HasValue && used.HasValue && active!=used)throw new FormatException(Conflicting);
                        active=active??used;
                        if(active.HasValue && activeDays.HasValue && active!=(activeDays>0))throw new FormatException(Conflicting);
                    }
                    if(!active.HasValue && activeDays.HasValue)active=activeDays>0;
                    result.Rows++;
                    // Missing values make the corresponding total unknown, not zero.
                    result.Active+=active.HasValue?(active.Value?1:0):(int?)null;
                    result.Interactions+=count;
                }
                if(result.Rows==0)throw new FormatException("ユーザー別の行が見つかりません。期間と絞り込みを確認してください。");
                return result;
            }
        }
    }
}
