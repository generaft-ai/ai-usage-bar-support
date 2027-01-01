using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    internal static class Muse
    {
        const string Open="Muse の設定 → 一般を開いてください";
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackageFamilyName(IntPtr process,ref int length,StringBuilder name);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int id);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        internal static IntPtr Window(){
            var found=IntPtr.Zero;
            foreach(var p in Process.GetProcessesByName("Muse.Root"))using(p){
                var h=p.MainWindowHandle;
                if(h==IntPtr.Zero || !IsWindowVisible(h) || IsIconic(h) || IsHungAppWindow(h))continue;
                int id,n=256;
                var name=new StringBuilder(n);
                if(GetWindowThreadProcessId(h,out id)==0 || id!=p.Id ||
                   GetPackageFamilyName(p.Handle,ref n,name)!=0 ||
                   name.ToString()!="Facebook.Muse_8xx8rvfyw5nnt")continue;
                if(found!=IntPtr.Zero)return IntPtr.Zero;
                found=h;
            }
            return found;
        }

        const RegexOptions Opt=RegexOptions.CultureInvariant|RegexOptions.IgnoreCase;
        const string Amount=@"(?<tokens>(?:[1-9][0-9]{0,2}(?:,[0-9]{3}){1,4}|0|[1-9][0-9]{0,11})(?:\.[0-9]{1,3})?(?:万|億|兆|[KMBT])?)";
        // Keep Web and OCR names identical. Never display arbitrary response or OCR text.
        static readonly Dictionary<string,string> Plans=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
            {"マキシマム","Maximum"},{"Maximum","Maximum"},{"パワー","Power"},{"Power","Power"},
            {"無料","Free"},{"フリー","Free"},{"Free","Free"},{"プロ","Pro"},{"Pro","Pro"},
            {"スタンダード","Standard"},{"Standard","Standard"}
        };
        static readonly string Plan=@"(?<tier>"+String.Join("|",Plans.Keys.Select(Regex.Escape))+@")(?:プラン|plan)";
        static readonly Regex Used=new Regex(@"^(?:"+Plan+@")?(?<used>100(?:\.0+)?|(?:0|[1-9][0-9]?)(?:\.[0-9]{1,2})?)%(?:使用済み?(?:\(残り"+Amount+@"トークン\))?|used(?:\("+Amount+@"tokens?(?:left|remaining)\))?)$",Opt);
        // Japanese OCR sometimes reads 間 as 問. Never "correct" digits or dates.
        static readonly Regex Day=new Regex(@"^(?:1週[間問]の上限は|週間の上限は|毎週)(?<m>[0-9]{1,2})月(?<d>[0-9]{1,2})日にリセット(?:されます)?[。.]?$",Opt);
        static readonly Regex EnglishDay=new Regex(@"^(?:weekly(?:usage)?limit)?resets(?:on)?(?<month>[a-z]{3,9})(?<d>[0-9]{1,2})\.?$",Opt);
        static readonly Regex PlanLine=new Regex("^"+Plan+"$",Opt);
        static readonly Regex Spaces=new Regex(@"\s+");
        internal static string Clean(string value){
            return value==null || value.Length>160?"":Spaces.Replace(value.Normalize(NormalizationForm.FormKC),"");
        }
        internal static string PlanName(string value){
            string name;
            var tier=Regex.Replace(Clean(value),@"(?:プラン|plan)\z","",Opt);
            return Plans.TryGetValue(tier,out name)?name:"";
        }
        internal static bool Settings(string[] lines){
            return lines.Length<=6 && lines.Select(Clean).Any(x=>Regex.IsMatch(x,@"^(?:設定(?:一般)?|Settings(?:General)?)$",Opt));
        }
        // A month and day are a local calendar date. Do not invent midnight
        // as a reset instant or roll a stale date forward by an entire year.
        static DateTime DateOf(string text,DateTime today){
            var m=Day.Match(text);
            int month;
            if(m.Success)month=int.Parse(m.Groups["m"].Value,CultureInfo.InvariantCulture);
            else{
                m=EnglishDay.Match(text);
                if(!m.Success)return DateTime.MinValue;
                DateTime first;
                if(!DateTime.TryParseExact(m.Groups["month"].Value+" 1 2000",new[]{"MMM d yyyy","MMMM d yyyy"},
                    CultureInfo.InvariantCulture,DateTimeStyles.None,out first))return DateTime.MinValue;
                month=first.Month;
            }
            int day=int.Parse(m.Groups["d"].Value,CultureInfo.InvariantCulture);
            for(int i=0;i<=7;i++){
                var candidate=today.AddDays(i);
                if(candidate.Month==month && candidate.Day==day)return candidate.Date;
            }
            return DateTime.MinValue;
        }
        internal static Quota Parse(string[] lines,DateTime utc){
            if(lines==null || lines.Length<3 || lines.Length>12)return null;
            bool title=false;
            var plans=new HashSet<string>();
            Match amount=null; DateTime date=DateTime.MinValue;
            foreach(var raw in lines){
                string line=Clean(raw);
                if(line=="利用状況" || line.Equals("Usage",StringComparison.OrdinalIgnoreCase)){
                    if(title)return null;
                    title=true;continue;
                }
                if(PlanLine.IsMatch(line)){plans.Add(PlanName(line));continue;}
                var used=Used.Match(line);
                if(used.Success){
                    if(amount!=null)return null;
                    amount=used;
                    if(used.Groups["tier"].Success)plans.Add(PlanName(used.Groups["tier"].Value));
                    continue;
                }
                var d=DateOf(line,utc.ToLocalTime().Date);
                if(d!=DateTime.MinValue){
                    if(date!=DateTime.MinValue)return null;
                    date=d;
                }
            }
            if(!title || plans.Count==0 || amount==null || date==DateTime.MinValue)return null;
            string tokens=amount.Groups["tokens"].Value;
            double pct=double.Parse(amount.Groups["used"].Value,CultureInfo.InvariantCulture);
            return new Quota{Provider="Muse",Label="週間枠",Remaining=100-pct,Utc=utc,
                LocalPlan=plans.Count==1?plans.Single():"",MuseTokens=tokens,MuseResetDate=date,
                Detail="Muse 公式画面"+(tokens==""?"":" ・ 残り"+tokens+"トークン")+" ・ リセット "+date.ToString("M/d",CultureInfo.InvariantCulture)};
        }
        internal static bool Agree(Quota a,Quota b){
            return a!=null && b!=null && a.LocalPlan==b.LocalPlan && a.MuseTokens==b.MuseTokens &&
                a.Remaining==b.Remaining && a.MuseResetDate==b.MuseResetDate;
        }
        internal static List<Quota> Probe(out string status){
            status=Open;
            var list=new List<Quota>();
            try{
                var h=Window();
                if(h==IntPtr.Zero)return list;
                var q=MuseCard.Read(h,out status);
                if(q!=null && Window()==h){
                    list.Add(q);
                    status="Muse の週間枠を取得しました";
                }
            }catch{status="Muse の利用状況を読み取れません";}
            return list;
        }
    }
}
