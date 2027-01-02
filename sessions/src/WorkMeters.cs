using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // Company reports count events, never infer a person's allowance from them.
    internal static class WorkMeters
    {
        internal const string Primary="本人確認・01";
        internal const string PrimaryFile="残量ファイル・01";
        internal static readonly string[] Labels={"5時間","週間","月間","契約枠"};
        internal static bool Shareable(Quota q){
            return q!=null && WorkAi.Known(q.Provider) && (q.Detail==Primary || q.Detail==PrimaryFile)
                && Labels.Contains(q.Label);
        }
        internal static void Merge(Snapshot snap,PersonalBook book,DateTime now){
            foreach(string ai in new[]{WorkAi.Copilot,WorkAi.Gemini}){
                var r=book.View(1,ai,now);
                if(r==null)continue;
                snap.Quotas.RemoveAll(x=>x.Provider==ai);
                foreach(var q in r.Quotas.Where(q=>q.Provider==ai && q.Fresh(now))){
                    snap.Quotas.Add(new Quota{Provider=ai,Label=q.Label,Remaining=q.Remaining,ResetUtc=q.ResetUtc,
                        Utc=q.Utc,Detail=r.Kind=="manual"?Primary:PrimaryFile});
                }
            }
        }
        internal static string Url(string ai){
            if(ai==WorkAi.Copilot)return "https://account.microsoft.com/services";
            if(ai==WorkAi.Gemini)return "https://gemini.google.com/app";
            throw new ArgumentException();
        }
        internal static bool Open(string ai){
            try{using(Process.Start(new ProcessStartInfo(Url(ai)){UseShellExecute=true})){}return true;}
            catch{return false;}
        }
        // One figure at a time, only in the field the user explicitly edits.
        // Do not read the clipboard, track a browser or store pasted text.
        const string Word=@"(?:残り|残量|利用可能|使用済み|使用済|利用済み|使用率|使用|利用率|消費済み|remaining|left|used|available)";
        const string N=@"[0-9]{1,9}(?:\.[0-9]{1,4})?";
        static readonly Regex Figure=new Regex(@"\A\s*(?:(?<before>"+Word+@")\s*:?\s*)?(?<n>"+N+@")\s*(?:%|(?:/|\bof\b)\s*(?<d>"+N+@"))?\s*(?:AI\s*)?(?:クレジット|credits?)?\s*(?<after>"+Word+@")?\s*\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
        static readonly Regex Used=new Regex(@"\A(?:使用済み|使用済|利用済み|使用率|使用|利用率|消費済み|used)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static bool TryLeft(string input,out double percent){
            percent=0;
            if(String.IsNullOrWhiteSpace(input) || input.Length>96)return false;
            var s=input.Normalize(NormalizationForm.FormKC).Trim();
            var m=Figure.Match(s);
            if(!m.Success)return false;
            string word=m.Groups["before"].Value+m.Groups["after"].Value;
            bool fraction=m.Groups["d"].Success;
            if(m.Groups["before"].Success && m.Groups["after"].Success)return false;
            // A plain number means the labelled field "残り (%)". Credit amounts
            // need both a total and direction and must not become a percentage.
            if(fraction && word=="" || !fraction && !s.Contains("%") && !Regex.IsMatch(s,@"\A"+N+@"\z") ||
                !fraction && Regex.IsMatch(s,@"クレジット|credit",RegexOptions.IgnoreCase))return false;
            decimal value=decimal.Parse(m.Groups["n"].Value,CultureInfo.InvariantCulture);
            decimal total=fraction?decimal.Parse(m.Groups["d"].Value,CultureInfo.InvariantCulture):100m;
            if(total<=0 || value>total)return false;
            percent=(double)Decimal.Round((Used.IsMatch(word)?total-value:value)*100m/total,3,MidpointRounding.AwayFromZero);
            return true;
        }
    }
}
