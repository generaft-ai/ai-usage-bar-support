using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class MonthlyView : ShareForm
    {
        readonly Func<Snapshot> data;
        readonly DateTimePicker month;
        readonly ComboBox member,provider;
        readonly Label help,summary,yen,dollar,name,warning;
        readonly DataGridView table;
        readonly TextBox detail;
        readonly Button edit,history;
        List<Bill> bills=new List<Bill>();
        List<KeyValuePair<string,PromptItem>> received=new List<KeyValuePair<string,PromptItem>>();
        List<MonthlyRow> shown=new List<MonthlyRow>();
        bool busy,errors,failed;
        string initial;
        ReceiptCache cache=new ReceiptCache();
        internal string ShowPerson,ShowAI,ShowMonth;
        internal MonthlyView(Func<Snapshot> snapshot,string selected,bool standalone=false):base("月別の利用状況・料金  |  AI Usage Bar Sessions",1090,673)
        {
            data=snapshot;initial=selected;
            L("月別の利用状況・料金",22,12,319,39,Heading);
            help=L("",295,18,236,29);
            B("領収書の連携",534,15,135,Guide);
            B("自動共有の設定",679,15,149,SharingOptions);
            edit=B("自分のプラン・料金を編集",839,15,229,Edit,true);
            month=Add(new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy 年 MM 月",ShowUpDown=true,
                MinDate=new DateTime(1970,1,1),MaxDate=new DateTime(9998,12,31),Value=DateTime.Today.AddDays(1-DateTime.Today.Day)},22,72,172,28,"対象月");
            B("今月",204,68,76,()=>month.Value=DateTime.Today.AddDays(1-DateTime.Today.Day));
            member=Combo("メンバー",294,72,216);
            provider=Combo("AI",524,72,198);
            summary=L("",736,67,332,37,Strong);summary.TextAlign=ContentAlignment.MiddleRight;
            yen=L("",22,116,516,46,Strong);dollar=L("",551,116,517,46,Strong);
            foreach(var label in new[]{yen,dollar}){label.BackColor=Color.White;label.ForeColor=Teal;label.Padding=new Padding(D(12),0,0,0);}
            table=Table("月別の利用状況・料金",22,170,1046,257,
                new[]{"メンバー","AI","会話","送信文","プラン","支払済み","月額固定","従量分","予算の残り"},
                new[]{125,116,80,80,135,119,103,111,0});
            foreach(var i in new[]{2,3,5,6,7})table.Columns[i].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
            table.ShowCellToolTips=true;
            name=L("内訳",22,432,802,32,Strong);
            history=B("この月の共有履歴へ",870,428,198,History);
            detail=BodyBox("選択した行の内訳",22,474,1046,87);
            warning=L("",22,567,1046,25);
            L("支払済みは確認できた領収書の合計です。返金は未反映。月額・従量・予算は本人登録で、支払額と合算しません。\n会話は最終更新月、送信文は受信分です。※ は一部未入力または見積を含みます。予算は目安です。",22,599,914,56);
            B("閉じる",956,612,112,Close);
            month.ValueChanged+=delegate{Render();};
            member.SelectedIndexChanged+=delegate{Render();};
            provider.SelectedIndexChanged+=delegate{Render();};
            table.CurrentCellChanged+=delegate{if(!busy)Preview();};
            KeyPreview=true;KeyDown+=delegate(object o,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close();};
            ReadBills();
            if(standalone){
                var refresh=new Timer{Interval=15000};
                refresh.Tick+=delegate{RefreshReceived();};
                Shown+=delegate{Render();refresh.Start();RefreshReceived();};
                Disposed+=delegate{refresh.Dispose();};
            }else Shown+=delegate{Render();};
        }
        bool reading;
        async void RefreshReceived()
        {
            if(reading || IsDisposed)return;
            reading=true;
            try{
                bool problem=false;
                var list=await System.Threading.Tasks.Task.Run(()=>PromptCenter.ReportRows(out problem));
                if(!IsDisposed && !Disposing)UpdateData(list,problem);
            }catch{
                if(!IsDisposed && !Disposing)UpdateData(new List<KeyValuePair<string,PromptItem>>(),true);
            }finally{reading=false;}
        }
        void Guide()
        {
            using(var panel=new ReceiptSetup())Inside.Show(panel,this);
            Render();
        }
        void SharingOptions()
        {
            using(var f=new AutoShareForm(data))Inside.Show(f,this);
            Render();
        }
        void ReadBills()
        {
            try{bills=Bill.Load();failed=false;}
            catch{failed=true;bills.Clear();}
            edit.Enabled=!failed;
        }
        static void Choices(ComboBox combo,string title,IEnumerable<string> values,string key,int start)
        {
            var items=new[]{title}.Concat(values).ToArray();
            if(combo.Items.Cast<string>().SequenceEqual(items))return;
            combo.BeginUpdate();
            combo.Items.Clear();combo.Items.AddRange(items);
            var idx=key==null?-1:Array.IndexOf(items,key,start);
            combo.SelectedIndex=idx==-1?0:idx;
            combo.EndUpdate();
        }
        internal void UpdateData(List<KeyValuePair<string,PromptItem>> list,bool incomplete)
        {
            if(IsDisposed)return;
            received=list;errors=incomplete;Render();
        }
        string Period {get{return Activity.Period(month.Value);}}
        MonthlyRow Current {get{return table.CurrentRow==null || table.CurrentRow.Index>=shown.Count?null:shown[table.CurrentRow.Index];}}
        string AutoPlan {get{return AccountData.Local("Codex",Period,new ReceiptCache()).Plan;}}
        static string Total(string currency,List<MonthlyRow> rows)
        {
            var bills=rows.Where(x=>x.Bill!=null && x.Bill.Currency==currency).ToList();
            var reported=bills.Where(x=>x.Reported.HasValue).ToList();
            var estimated=bills.Where(x=>x.Estimate.HasValue).ToList();
            var paid=rows.Where(x=>x.Account!=null).Select(x=>currency=="JPY"?x.Account.Jpy:x.Account.Usd).Where(x=>x.HasValue).ToList();
            return currency+"    支払済み  "+MonthlyRow.Number(paid.Count==0?(decimal?)null:paid.Sum())+
                "     申告  "+MonthlyRow.Number(reported.Count>0?(decimal?)reported.Sum(x=>x.Reported.Value):null)+
                "     見積  "+MonthlyRow.Number(estimated.Count>0?(decimal?)estimated.Sum(x=>x.Estimate.Value):null);
        }
        string Plan(MonthlyRow row)
        {
            if(row.AccountConflict)return "要確認";
            if(row.Account!=null && row.Account.Plan!="")return row.Account.Plan+(row.Account.FromReceipt?"（領収）":"（自動）");
            if(row.Conflict)return "要確認";
            if(row.Bill!=null && !String.IsNullOrEmpty(row.Bill.Plan))return row.Bill.Plan;
            return "—";
        }
        void Render()
        {
            if(busy || IsDisposed)return;
            busy=true;table.SuspendLayout();
            try{
                var previous=Current;int top=table.FirstDisplayedScrollingRowIndex;
                var snap=data();
                var rows=MonthlyRow.Build(Period,Activity.Local(snap),bills,received);
                cache=ReceiptCache.Load();
                foreach(var source in Feeds.Sources){
                    var a=AccountData.Local(source,Period,cache);
                    var own=rows.FirstOrDefault(r=>r.Mine && r.Provider==source);
                    if(own==null && (!a.Empty || Period==Activity.Period(DateTime.Now))){
                        own=new MonthlyRow{Provider=source};rows.Insert(rows.TakeWhile(r=>r.Mine).Count(),own);
                    }
                    if(own!=null && !a.Empty)own.Account=a;
                }
                var people=received.Select(p=>p.Key).Distinct().OrderBy(x=>x).ToList();
                string keep=initial??(member.SelectedIndex>0?member.Text:null);
                Choices(member,"全メンバー",new[]{"自分"}.Concat(people.Select(x=>"共有  /  "+x)),initial==null?keep:"共有  /  "+initial,1);
                initial=null;
                Choices(provider,"すべての AI",snap.Providers.Concat(rows.Select(x=>x.Provider)).Distinct(),provider.SelectedIndex>0?provider.Text:null,1);
                shown=rows.Where(x=>(member.SelectedIndex<=0 || (member.SelectedIndex==1?x.Mine:x.Person==people[member.SelectedIndex-2])) &&
                    (provider.SelectedIndex<=0 || x.Provider==provider.Text)).ToList();
                help.Text=cache.Status;
                summary.Text=shown.Count+" 行     支払記録 "+shown.Count(x=>x.Account!=null && x.Account.PaidDay!="")+" 件     予算注意 "+shown.Count(x=>x.Alert>=1)+" 件";
                yen.Text=Total("JPY",shown);dollar.Text=Total("USD",shown);
                table.Rows.Clear();
                foreach(var x in shown){
                    var b=x.Bill;var a=x.Activity;
                    string currency=b==null?"":b.Currency=="JPY"?"¥":"$";
                    var row=table.Rows[table.Rows.Add(x.Mine?"自分":"共有  /  "+x.Person,x.Provider,
                        a==null?(x.ActivityConflict?"要確認":"—"):a.Count.ToString("N0"),
                        x.Prompts==0?"—":x.Prompts.ToString("N0"),Plan(x),x.Account==null?"—":x.Account.Paid,
                        b==null || !b.Fee.HasValue?"—":currency+MonthlyRow.Number(b.Fee),
                        b==null || !b.Usage.HasValue?"—":(b.Estimate?"見積 ":"")+currency+MonthlyRow.Number(b.Usage),x.BudgetText)];
                    if(x.Alert>=1 || x.Conflict || x.ActivityConflict || x.AccountConflict){
                        var style=row.Cells[x.Conflict || x.AccountConflict?4:x.ActivityConflict?2:8].Style;
                        style.ForeColor=style.SelectionForeColor=x.Alert==1?Color.FromArgb(145,89,4):Color.FromArgb(165,51,32);
                        style.BackColor=Color.FromArgb(255,246,226);style.Font=Strong;
                    }
                }
                if(shown.Count>0 && previous!=null){
                    int ix=shown.FindIndex(x=>x.Person==previous.Person && x.Provider==previous.Provider);
                    if(ix>=0){table.CurrentCell=table[0,ix];if(top>=0 && top<shown.Count)table.FirstDisplayedScrollingRowIndex=top;}
                }
                bool conflict=shown.Any(x=>x.Conflict || x.ActivityConflict || x.AccountConflict);
                warning.Text=failed?"料金設定を読み込めません。上書きを防ぐため編集を停止しました。":
                    errors || snap.Errors>0?"一部の記録を取得できません。読み込めた範囲だけで集計しています。":
                    conflict?"同じ日時の異なる共有記録があります。競合する項目は集計対象外です。":
                    "「—」は記録なし・未共有です。同じメンバー・AI・対象月の料金と会話数は、それぞれ最新の記録を使用します。";
                warning.ForeColor=failed || errors || snap.Errors>0 || conflict?Color.FromArgb(162,63,27):Muted;
            }
            finally{table.ResumeLayout();busy=false;}
            Preview();
        }
        static string Stamp(DateTime stamp){return stamp.ToLocalTime().ToString("yyyy/MM/dd HH:mm");}
        void Preview()
        {
            var x=Current;
            history.Enabled=x!=null && !x.Mine;
            if(x==null){
                name.Text="該当する記録はありません";
                ShowText(detail,"対象月や絞り込みを確認してください。\r\n「自分のプラン・料金を編集」で契約や予算を登録できます。相手の集計は「自分の履歴・共有」から「月別の会話数」を共有してもらうと表示されます。");return;
            }
            var b=x.Bill;var a=x.Activity;
            name.Text=(x.Mine?"自分":"共有  /  "+x.Person)+"    /    "+x.Provider+"    /    "+Period+"     "+Plan(x);
            var lines=new List<string>();
            lines.Add((a==null?(x.ActivityConflict?"会話数が競合":"会話数の記録なし"):
                "親会話 "+a.Count.ToString("N0")+" 件   ・   更新日数 "+a.Days+" 日   ・   "+Stamp(a.Utc)+" 集計")+
                (x.Mine?"    ／    本文は集計しません。":"    ／    受信した送信文 "+x.Prompts+" 件、本人入力 "+x.Manual+" 件、タスク "+x.Tasks+" 件"));
            var account=x.Account;
            string prev="";
            if(x.Mine && Period==Activity.Period(DateTime.Now) && (account==null || account.PaidDay=="")){
                var old=cache.Items.Where(r=>r.Provider==x.Provider && String.CompareOrdinal(Activity.Period(r.Day),Period)<0).OrderByDescending(r=>r.Day).FirstOrDefault();
                if(old!=null)prev="   前回の支払い "+old.Day.ToString("yyyy/MM/dd")+" "+old.Currency+" "+MonthlyRow.Number(old.Amount);
            }
            lines.Add((account==null?"自動取得の記録なし":(account.Plan==""?"プラン不明":account.Origin+"  "+account.Plan)+
                "    支払済み "+account.Paid+(account.PaidDay!=""?"（最終 "+account.PaidDay+"）":"")+
                (account.Meter==null?"":"    追加利用 USD "+MonthlyRow.Number(account.Meter))+
                (x.Mine?"":"    共有 "+Stamp(account.Stamp)))+prev);
            lines.Add(b==null?(x.Conflict?"料金の記録が競合しています。":"本人登録なし"):
                b.Currency+"   固定費 "+MonthlyRow.Number(b.Fee)+"   ＋   従量分"+(b.Estimate?"（見積）":"（申告）")+MonthlyRow.Number(b.Usage)+
                "     予算 "+MonthlyRow.Number(b.Budget)+"     "+x.BudgetText+"      "+Stamp(b.Utc)+" 登録   "+b.Plan);
            lines.Add(x.Mine?"領収書と端末のアカウントは照合していません。自動共有は自分で許諾した項目だけです。":"受け取った記録です。本人や請求額を証明するものではありません。");
            var value=String.Join("\r\n",lines);
            if(detail.Text!=value)ShowText(detail,value);
        }
        void Edit()
        {
            var x=Current;
            using(var form=new BillEditor(data().Providers,provider.SelectedIndex>0?provider.Text:x==null?null:x.Provider,Period,bills,AutoPlan))
            {
                if(Inside.Show(form,this)!=DialogResult.OK)return;
                ReadBills();
                busy=true;member.SelectedIndex=1;provider.SelectedIndex=0;busy=false;
                Render();
                int index=shown.FindIndex(z=>z.Mine && z.Provider==form.Provider);
                if(index>=0)table.CurrentCell=table[0,index];
            }
        }
        void History()
        {
            var x=Current;if(x==null || x.Mine)return;
            ShowPerson=x.Person;ShowAI=x.Provider;ShowMonth=Period;DialogResult=DialogResult.OK;
        }
    }
}
