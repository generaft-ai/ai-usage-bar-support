using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class BillEditor : ShareForm
    {
        readonly List<Bill> saved;
        readonly ComboBox ai,currency,basis;
        readonly TextBox plan,fee,usage,budget;
        readonly Label local;
        readonly Button remove;
        readonly string month,detected;
        bool dirty,loading;
        int current;
        internal string Provider {get{return ai.Text;}}
        internal BillEditor(IEnumerable<string> providers,string selected,string period,List<Bill> bills,string hint)
            :base("自分のプラン・料金",660,528)
        {
            saved=bills;month=period;detected=hint;
            L("自分のプラン・料金",22,12,374,36,Heading);
            L(month+"   ／   この PC に保存",429,16,216,30,Strong);
            L("この月の合計を登録します。分からない項目は空欄、無料と確認できた項目は 0 にしてください。",22,53,624,25);
            L("AI",22,91,208,23,Strong);L("プラン名",258,91,372,23,Strong);
            ai=Combo("AI",22,119,216);
            foreach(var name in providers.Concat(bills.Select(b=>b.Provider)).Distinct())ai.Items.Add(name);
            plan=Entry("プラン名",258,119,380,48);
            local=L("",22,150,614,26);
            L("通貨",22,188,106,24,Strong);L("月額固定費",154,188,164,24,Strong);
            L("従量・追加費用",322,188,168,24,Strong);L("従量分の区分",492,188,146,24,Strong);
            currency=Combo("通貨",22,216,116);currency.Items.AddRange(new[]{"JPY","USD"});
            fee=Entry("月額固定費",154,216,152,20);
            usage=Entry("月内の従量・追加費用",322,216,154,20);
            basis=Combo("従量分の区分",492,216,146);basis.Items.AddRange(new[]{"申告額","見積額"});
            L("この AI の月間予算",22,263,191,26,Strong);
            budget=Entry("月間予算",22,295,170,20);
            L("固定費と従量分を合わせて、予算の 80% で注意を表示します。\n見積額も含みます。サービスの利用や支払いは停止しません。",211,278,430,56);
            L("固定費に含まれる利用分は、従量分に重ねて入力しないでください。\n金額は半角数字と小数点で入力します。アカウント名、支払い情報、秘密情報は入力しないでください。",22,348,618,57);
            L("ここで保存した内容は自動共有されません。共有するには「自分の履歴・共有」で選択します。",22,418,620,28);
            remove=B("この月の登録を削除",22,468,176,Delete);
            B("キャンセル",353,468,120,Close);
            B("保存",484,468,154,Save,true);
            ai.SelectedIndexChanged+=delegate{
                if(loading)return;
                if(dirty && !Confirm("変更を破棄して別の AI に切り替えますか？"))
                {loading=true;ai.SelectedIndex=current;loading=false;return;}
                current=ai.SelectedIndex;Fill();
            };
            foreach(Control field in new Control[]{plan,fee,usage,budget,currency,basis})
                field.TextChanged+=delegate{if(!loading)dirty=true;};
            ai.SelectedIndex=Math.Max(0,ai.Items.IndexOf(selected??""));
            FormClosing+=delegate(object o,FormClosingEventArgs e){
                if(dirty && DialogResult!=DialogResult.OK && !Confirm("変更を保存せず閉じますか？"))e.Cancel=true;
            };
        }
        TextBox Entry(string title,int x,int y,int w,int max)
        {
            return Add(new TextBox{MaxLength=max},x,y,w,28,title);
        }
        static string Format(decimal? n){return n.HasValue?n.Value.ToString("0.######",Activity.Iso):"";}
        void Fill()
        {
            loading=true;
            var b=saved.FirstOrDefault(x=>x.Month==month && String.Equals(x.Provider,ai.Text,StringComparison.OrdinalIgnoreCase));
            remove.Enabled=b!=null;
            if(b==null)b=new Bill{Plan="",Currency="JPY"};
            plan.Text=b.Plan;
            local.Text=ai.Text=="Codex" && !String.IsNullOrEmpty(detected)?
                "参考   Codex が記録したプランは "+detected+" です。必要な場合だけ上に入力してください。":
                "請求明細などで確認できた範囲で登録できます。";
            fee.Text=Format(b.Fee);usage.Text=Format(b.Usage);budget.Text=Format(b.Budget);
            currency.SelectedItem=b.Currency;basis.SelectedIndex=b.Estimate?1:0;
            loading=dirty=false;
        }
        internal static decimal? Money(string s)
        {
            s=s.Trim();
            if(s=="")return null;
            if(!Regex.IsMatch(s,@"\A[0-9]{1,10}(?:\.[0-9]{1,6})?\z"))throw new FormatException("金額は整数部 10 桁、小数部 6 桁以内で入力してください。");
            return decimal.Parse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture);
        }
        void Save()
        {
            try{
                var b=new Bill{Month=month,Provider=ai.Text,Plan=plan.Text.Trim(),Currency=currency.Text,Fee=Money(fee.Text),
                    Usage=Money(usage.Text),Budget=Money(budget.Text),Estimate=basis.SelectedIndex==1,Utc=DateTime.UtcNow};
                if(b.Fee==null && b.Usage==null && b.Budget==null && b.Plan==""){Warn("プラン名か金額を一つ以上入力してください。");return;}
                Bill.Save(b);DialogResult=DialogResult.OK;
            }
            catch(FormatException e){Warn(e.Message);}
            catch{Warn("保存できませんでした。ローカル設定を確認してください。");}
        }
        void Delete()
        {
            if(!Confirm(month+" の "+ai.Text+" の登録を削除しますか？\n以前に共有したファイルは残ります。"))return;
            try{Bill.Delete(ai.Text,month);DialogResult=DialogResult.OK;}
            catch{Warn("削除できません。設定ファイルを確認してください。");}
        }
    }
}
