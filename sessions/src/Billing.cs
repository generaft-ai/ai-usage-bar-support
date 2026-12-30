using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // A local, user-entered record. Only an explicit selection in the share
    // composer can include its Item() in a snapshot. Unknown amounts stay null.
    internal sealed class Bill
    {
        internal string Provider="", Month="", Plan="", Currency="JPY";
        internal decimal? Fee, Usage, Budget;
        internal bool Estimate;
        internal DateTime Utc;

        const string Empty="未入力";
        static readonly CultureInfo Iso=CultureInfo.InvariantCulture;
        static readonly object Gate=new object();
        static FormatException Invalid() { return new FormatException("料金の形式を確認してください。"); }
        static void CheckMonth(string month)
        {
            DateTime parsed;
            if (month==null || month.Length!=7 || !DateTime.TryParseExact(month,"yyyy-MM",Iso,DateTimeStyles.None,out parsed)
                || month!=parsed.ToString("yyyy-MM",Iso)) throw new FormatException("対象月は yyyy-MM 形式で入力してください。");
        }
        static string Amount(decimal? value)
        {
            if (!value.HasValue) return Empty;
            decimal number=value.Value;
            if (number<0 || number>9999999999.999999m || Decimal.Round(number,6)!=number)
                throw new FormatException("金額は 0 から 9999999999.999999 まで、小数点以下 6 桁以内で入力してください。");
            return number.ToString("0.######",Iso);
        }
        static decimal? Money(string value)
        {
            if (value==Empty) return null;
            decimal number;
            if (value.Length>17 || !Regex.IsMatch(value,@"\A(?:0|[1-9][0-9]{0,9})(?:\.[0-9]{1,6})?\z") ||
                !Decimal.TryParse(value,NumberStyles.AllowDecimalPoint,Iso,out number)) throw Invalid();
            return number;
        }
        internal PromptItem Item()
        {
            CheckMonth(Month);
            string plan=(Plan??"").Trim();
            if (plan.Length>48 || Regex.IsMatch(plan,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"))
                throw new FormatException("プラン名は改行を含めず 48 文字以内にしてください。");
            if (plan.Length==0 && !Fee.HasValue && !Usage.HasValue && !Budget.HasValue)
                throw new FormatException("プラン名か金額を一つ以上入力してください。");
            if (Currency!="JPY" && Currency!="USD") throw new FormatException("通貨は JPY または USD を選択してください。");
            string label=!Usage.HasValue ? "" : Estimate ? "（概算）" : "（本人申告）";
            string text="対象月 "+Month+"\nプラン "+(plan=="" ? Empty : "「"+plan+"」")+
                "\n通貨 "+Currency+"\n月額料金 "+Amount(Fee)+"\n従量料金"+label+" "+Amount(Usage)+"\n月間予算 "+Amount(Budget);
            var item=new PromptItem {Kind="billing",Provider=Provider,Utc=Utc,Text=text};
            string reason=Sharing.CheckBase(item);
            if (reason!="") throw new FormatException(reason);
            return item;
        }
        static string Field(string line,string name)
        {
            if (!line.StartsWith(name+" ",StringComparison.Ordinal)) throw Invalid();
            return line.Substring(name.Length+1);
        }
        internal static Bill Parse(PromptItem item)
        {
            if (item==null || item.Kind!="billing" || item.Text==null || item.Text.Length>256) throw Invalid();
            string[] fields=item.Text.Split('\n');
            if (fields.Length!=6) throw Invalid();
            string plan=Field(fields[1],"プラン");
            if (plan==Empty) plan="";
            else if (plan.Length>=3 && plan[0]=='「' && plan[plan.Length-1]=='」') plan=plan.Substring(1,plan.Length-2);
            else throw Invalid();
            bool estimate=fields[4].StartsWith("従量料金（概算） ",StringComparison.Ordinal);
            string usage=estimate ? "従量料金（概算）" : fields[4].StartsWith("従量料金（本人申告） ",StringComparison.Ordinal)
                ? "従量料金（本人申告）" : "従量料金";
            var bill=new Bill {
                Provider=item.Provider,Utc=item.Utc,Month=Field(fields[0],"対象月"),Plan=plan,
                Currency=Field(fields[2],"通貨"),Fee=Money(Field(fields[3],"月額料金")),
                Usage=Money(Field(fields[4],usage)),Estimate=estimate,Budget=Money(Field(fields[5],"月間予算"))
            };
            // This also checks provider, UTC stamp, plan and secret filtering.
            if (bill.Item().Text!=item.Text) throw Invalid();
            return bill;
        }

        internal static List<Bill> Load() { return LoadAt(Feeds.Root); }
        internal static void Save(Bill value) { SaveAt(Feeds.Root,value); }
        internal static void Delete(string provider,string month) { DeleteAt(Feeds.Root,provider,month); }
        internal static List<Bill> LoadAt(string root)
        {
            var list=new List<Bill>();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Sharing.ReadBills(root))
            {
                var bill=Parse(item);
                if (!seen.Add(bill.Provider+"\n"+bill.Month)) throw new FormatException("同じ AI と対象月の料金が重複しています。");
                list.Add(bill);
            }
            return list;
        }
        static int Index(List<Bill> list,string provider,string month)
        {
            return list.FindIndex(b=>b.Month==month && String.Equals(b.Provider,provider,StringComparison.OrdinalIgnoreCase));
        }
        internal static void SaveAt(string root,Bill value)
        {
            if (value==null) throw Invalid();
            var copy=Parse(value.Item());
            lock (Gate)
            {
                var list=LoadAt(root);
                int index=Index(list,copy.Provider,copy.Month);
                if (index<0) list.Add(copy); else list[index]=copy;
                Sharing.WriteBills(root,list);
            }
        }
        internal static void DeleteAt(string root,string provider,string month)
        {
            CheckMonth(month);
            if (String.IsNullOrWhiteSpace(provider)) throw Invalid();
            lock (Gate)
            {
                var list=LoadAt(root);
                int index=Index(list,provider,month);
                if (index<0) return;
                list.RemoveAt(index);
                Sharing.WriteBills(root,list);
            }
        }
    }
}
