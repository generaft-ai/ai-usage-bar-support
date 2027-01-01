using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // Only the CLI's own user-facing fields. Workspace names, model names, limits,
    // wallet balances and membership list prices are not billing observations.
    internal static class KimiPlan
    {
        static readonly string[] Tiers={
            "Go","Plus","Pro","Max","Ultra","Andante","Moderato","Allegretto","Allegro","Free","Enterprise",
            "Adagio","Vivace","Presto","Premium","Standard","Team","Business"
        };
        internal static string Tier(string value)
        {
            if(String.IsNullOrEmpty(value))return "";
            if(value.StartsWith("Kimi ",StringComparison.OrdinalIgnoreCase))value=value.Substring(5);
            return Tiers.FirstOrDefault(t=>String.Equals(t,value,StringComparison.OrdinalIgnoreCase))??"";
        }
        static string[] Lines(string text)
        {
            if (String.IsNullOrEmpty(text) || text.Length>16384) return new string[0];
            return text.Replace('\u00a0',' ').Split('\n')
                .Select(x=>x.Trim(' ','\t','\r','│','┃','|','║')).Where(x=>x!="").ToArray();
        }
        internal static string Parse(string text)
        {
            string[] rows=Lines(text);
            string result="";
            for (int i=0;i<rows.Length;i++)
            {
                var m=Regex.Match(rows[i],@"\A(Plan|套餐)[ \t]{2,}(.+)\z");
                if (!m.Success) continue;
                if (result!="" || i<1 || i+2>=rows.Length) return "";
                bool zh=m.Groups[1].Value=="套餐";
                if (!Regex.IsMatch(rows[i-1],zh?@"\A工作空间[ \t]{2,}\S":@"\AWorkspace[ \t]{2,}\S") ||
                    !Regex.IsMatch(rows[i+1],zh?@"\A权限[ \t]{2,}\S":@"\APermissions[ \t]{2,}\S") ||
                    !Regex.IsMatch(rows[i+2],zh?@"\A计划模式[ \t]{2,}\S":@"\APlan mode[ \t]{2,}\S")) return "";
                result=Tier(m.Groups[2].Value);
                if (result=="") return "";
            }
            return result;
        }
        // Kimi Code formats USD as "$" and CNY as "¥". Never treat "¥" as JPY.
        // This is month-to-date wallet consumption, not cash paid or a renewal fee.
        internal static decimal? ExtraUsd(string text)
        {
            string[] rows=Lines(text);
            int i=Array.FindIndex(rows,s=>s=="Extra Usage" || s=="加油包");
            if (i<0 || rows.Count(s=>s=="Extra Usage" || s=="加油包")!=1 ||
                rows.Count(s=>s.StartsWith("Used this month ",StringComparison.Ordinal) ||
                    s.StartsWith("本月已用 ",StringComparison.Ordinal))!=1) return null;
            bool zh=rows[i++]=="加油包";
            if (i<rows.Length && Regex.IsMatch(rows[i],@"\A[█░]{2,40}\z")) i++;
            if (i+2>=rows.Length) return null;
            const string dollars=@"\$[ \t]*((?:0|[1-9][0-9]{0,9})\.[0-9]{2})";
            var used=Regex.Match(rows[i],(zh?@"\A本月已用":@"\AUsed this month")+@"[ \t]{2,}"+dollars+@"\z");
            if (!used.Success ||
                !Regex.IsMatch(rows[i+1],(zh?@"\A每月上限":@"\AMonthly limit")+@"[ \t]{2,}(?:"+dollars+(zh?@"|不限)\z":@"|Unlimited)\z")) ||
                !Regex.IsMatch(rows[i+2],(zh?@"\A余额":@"\ABalance")+@"[ \t]{2,}"+dollars+@"\z")) return null;
            decimal amount;
            if (!Decimal.TryParse(used.Groups[1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out amount))
                return null;
            return amount;
        }
    }
}
