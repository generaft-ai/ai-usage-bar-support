using System;
using System.Linq;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.IO;
using Pair=System.Collections.Generic.KeyValuePair<string,UsageSessions.PromptItem>;

namespace UsageSessions
{
    internal static class FinancePlus
    {
        internal static void Open(IWin32Window owner,List<Row> rows)
        {
            var s=new Snapshot{Rows=rows??new List<Row>()};
            foreach(var r in s.Rows)if(Collectors.IsChild(r.Provider,r.Id))s.Children.Add(r.Key);
            Open(owner,s);
        }
        internal static void Open(IWin32Window owner,Snapshot snap)
        {
            try{using(var form=new FinanceDashboard(snap??new Snapshot()))Inside.Show(form,owner);}
            catch{Inside.Say(owner,"費用の記録を確認できません。","費用と契約",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        }
        internal static void Summary(out string paid,out string forecast)
        {
            paid=forecast="—";
            try{
                var cache=ReceiptCache.Load();
                if(cache.Failed)return;
                var month=Activity.Period(DateTime.Today);
                var items=cache.Items.Where(r=>Activity.Period(r.Day)==month).ToList();
                paid=SpendLine.Money(items.Any(x=>x.Currency=="JPY")?(decimal?)items.Where(x=>x.Currency=="JPY").Sum(x=>x.Amount):null,
                    items.Any(x=>x.Currency=="USD")?(decimal?)items.Where(x=>x.Currency=="USD").Sum(x=>x.Amount):null);
                var lines=SpendReport.Build(new Snapshot(),DateTime.Today,DateTime.Today,Bill.Load(),new List<Pair>(),cache,FinanceSettings.Load(Feeds.Root));
                forecast=SpendLine.Sum(lines,true);
            }catch{forecast="—";}
        }
    }

    internal sealed class FinanceDashboard:ShareForm
    {
        readonly Snapshot snap;
        readonly DateTimePicker month;
        readonly ComboBox member;
        readonly DataGridView grid;
        readonly Label paid,forecast,review,info,status,rateLabel;
        readonly TextBox detail;
        readonly Button shared,export,compare,dates,rate;
        readonly System.Windows.Forms.Timer sync=new System.Windows.Forms.Timer{Interval=60000};
        List<SpendLine> lines=new List<SpendLine>();
        List<Pair> peers=new List<Pair>();
        List<Bill> bills=new List<Bill>();
        ReceiptCache receipts=new ReceiptCache();
        FinanceSettings options=new FinanceSettings();
        bool busy,invalid,missing,peerError,followPeers;
        SpendLine Current {get{return grid.CurrentRow==null?null:grid.CurrentRow.Tag as SpendLine;}}
        DateTime Target {get{return new DateTime(month.Value.Year,month.Value.Month,1);}}
        internal FinanceDashboard(Snapshot data):base("費用と契約  |  AI Usage Bar Sessions",1104,689)
        {
            SuspendLayout();
            snap=data;
            L("費用と契約",22,13,170,35,Heading);
            status=L("",193,14,281,35);
            shared=B("共有分を読込",479,14,138,()=>ReadPeers(true));
            dates=B("更新カレンダー",627,14,155,Calendar);
            rate=B("参考レート",792,14,125,Exchange);
            export=B("経費を書き出す",927,14,155,()=>Export(false),true);
            month=Add(new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy 年 MM 月",ShowUpDown=true,
                MinDate=new DateTime(1971,1,1),MaxDate=DateTime.Today,Value=DateTime.Today.AddDays(1-DateTime.Today.Day)},22,69,164,27,"対象月");
            B("今月",196,65,76,()=>month.Value=DateTime.Today.AddDays(1-DateTime.Today.Day));
            member=Combo("表示するメンバー",285,69,254);member.Items.Add("自分");member.SelectedIndex=0;
            rateLabel=L("",548,64,534,39);rateLabel.TextAlign=ContentAlignment.MiddleRight;
            paid=Tile(22,348);forecast=Tile(381,359);review=Tile(751,331);
            grid=Table("支払額・翌月予測と利用状況",22,180,1060,242,
                new[]{"メンバー","AI","プラン","支払済み","翌月予測","会話","完了","日数","完了単価","見直し"},
                new[]{100,117,132,110,110,80,80,80,105,0});
            grid.ShowCellToolTips=true;
            for(int i=3;i<9;i++)grid.Columns[i].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
            grid.CurrentCellChanged+=delegate{if(!busy)Preview();};
            info=L("",22,427,1060,31,Strong);
            detail=BodyBox("選択行の計算根拠",22,463,1060,103);
            L("会話は親会話の最終更新月、完了は最後の応答が完了した会話です。履歴がない場合は「—」です。\n20 日以降で更新日が 2 日以下の有料 AI を低利用候補とします。同額複数には別契約や追加購入も含まれます。\n支払済みは確認できた領収書分です。返金や手数料は未反映。予測は解約や年払いを自動判別しません。",22,575,930,83);
            compare=B("比較表を保存",956,578,126,()=>Export(true));
            B("閉じる",956,621,126,Close);
            month.ValueChanged+=delegate{Render();};member.SelectedIndexChanged+=delegate{Render();};
            KeyPreview=true;KeyDown+=delegate(object o,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close();};
            Shown+=delegate{LoadLocal();Render();sync.Start();};
            sync.Tick+=delegate{
                if(!Enabled || busy || !shared.Enabled)return;
                receipts=ReceiptCache.Load();
                if(followPeers)ReadPeers(false);else Render();
            };
            FormClosed+=delegate{sync.Stop();sync.Dispose();};
            ResumeLayout(true);
        }
        Label Tile(int x,int w)
        {
            var l=L("",x,115,w,49,Strong);l.BackColor=Color.White;l.ForeColor=Teal;l.Padding=new Padding(D(12),0,D(3),0);return l;
        }
        void LoadLocal()
        {
            try{options=FinanceSettings.Load(Feeds.Root);}catch{invalid=true;}
            try{bills=Bill.Load();}catch{missing=true;}
            receipts=ReceiptCache.Load();
            dates.Enabled=rate.Enabled=!invalid;
        }
        // Rebuild from the current grants each time. Never merge members by an
        // alias shared between the two transports, or retain an old grant.
        internal static List<Pair> FinancePeers(IEnumerable<Pair> files,IEnumerable<MailView> mail,DateTime now)
        {
            var rows=new List<Pair>();
            foreach(var f in files)
                if(f.Value.Kind=="account" || f.Value.Kind=="billing" || f.Value.Kind=="activity")
                    rows.Add(new Pair("ファイル / "+f.Key,f.Value));
            foreach(var v in mail){
                if(v.Errors!=0 || v.Status!="受信中" || v.Peer==null || !v.Peer.Enabled ||
                   String.IsNullOrEmpty(v.Peer.Secret) || !(v.Peer.Name??"").StartsWith("招待 / ",StringComparison.Ordinal))continue;
                foreach(var item in v.Items){
                    if(item==null || (item.Kind!="account" && item.Kind!="activity") ||
                       item.SharedUtc.Kind!=DateTimeKind.Utc || item.SharedUtc<now.AddDays(-1) || item.SharedUtc>now.AddMinutes(2) ||
                       item.Utc>now.AddMinutes(2) || !Feeds.Sources.Contains(item.Provider) || Sharing.Check(item)!="")continue;
                    rows.Add(new Pair(v.Peer.Name,item));
                }
            }
            return rows;
        }
        async void ReadPeers(bool manual)
        {
            if(manual)followPeers=true;
            shared.Enabled=false;
            bool failed=false;
            try{
                var list=await Task.Run(delegate{
                    var output=new List<Pair>();
                    try{
                        foreach(var p in Sharing.Load().Where(x=>x.Enabled)){
                            int errors;
                            foreach(var value in Sharing.ReadPeer(p,out errors))
                                if(value.Kind=="account" || value.Kind=="billing" || value.Kind=="activity")output.Add(new Pair(p.Name,value));
                            if(errors>0)failed=true;
                        }
                    }catch{failed=true;}
                    var mail=new List<MailView>();
                    try{mail=MailRelay.Local.Inbox();if(mail.Any(v=>v.Errors!=0))failed=true;}
                    catch{failed=true;}
                    return FinancePeers(output,mail,DateTime.UtcNow);
                });
                if(IsDisposed)return;peers=list;peerError=failed;
            }catch{peers.Clear();peerError=true;}
            finally{if(!IsDisposed)shared.Enabled=true;}
            if(IsDisposed)return;
            string selected=member.Text;
            busy=true;member.Items.Clear();member.Items.Add("自分");
            // Keep the combined view selected even when the first sync has no rows yet.
            member.Items.Add("自分と共有メンバー");
            foreach(string name in peers.Select(x=>x.Key).Distinct().OrderBy(x=>x))member.Items.Add("共有 / "+name);
            member.SelectedIndex=manual?1:Math.Max(0,member.Items.IndexOf(selected));
            shared.Text="共有分を更新";
            busy=false;Render();
            if(manual && peers.Count==0)Warn(peerError?"共有設定や通信状況を確認してください。":"共有された料金・会話数はまだありません。\nこの画面で自動更新します。残量だけの共有はホームで確認できます。");
        }
        void Render()
        {
            if(busy || IsDisposed)return;
            busy=true;
            var old=Current;
            grid.SuspendLayout();
            try{
                lines=SpendReport.Build(snap,Target,DateTime.Today,bills,peers,receipts,options);
                var visible=lines.Where(x=>member.SelectedIndex==1 || (member.SelectedIndex==0?x.Entry.Mine:x.Who==member.Text)).ToList();
                grid.Rows.Clear();
                DataGridViewRow keep=null;
                foreach(var x in visible){
                    var e=x.Entry;var a=e.Activity;
                    var r=grid.Rows[grid.Rows.Add(x.Who,e.Provider,x.Plan==""?"—":x.Plan,x.Paid,invalid?"—":x.Forecast,
                        a==null?"—":a.Count.ToString("N0"),x.Done.HasValue?x.Done.Value.ToString("N0"):"—",
                        a==null?"—":a.Days.ToString(),SpendLine.Unit(x.Yen,x.Dollar,x.Done),x.Tags)];
                    r.Tag=x;
                    if(old!=null && old.Entry.Person==e.Person && old.Entry.Provider==e.Provider)keep=r;
                    if(x.Tags!=""){
                        r.Cells[9].Style.BackColor=Color.FromArgb(255,246,226);
                        r.Cells[9].Style.ForeColor=Color.FromArgb(149,82,0);
                    }
                }
                if(keep!=null)grid.CurrentCell=keep.Cells[1];
                var bad=missing || invalid || receipts.Failed || peerError || snap.Errors>0;
                status.Text=bad?"一部の記録が未取得です":receipts.Status;
                status.ForeColor=bad?Color.FromArgb(151,61,23):Muted;
                rateLabel.Text=options.Rate==null?"参考円換算は「参考レート」から設定":options.Rate.Label+
                    "\n参考換算   支払済み "+SpendLine.SumYen(visible,false,options.Rate)+"     翌月 "+SpendLine.SumYen(visible,true,options.Rate);
                rateLabel.ForeColor=options.Rate!=null && Renewal.Parse(options.Rate.Day)<DateTime.Today.AddDays(-7)?Color.FromArgb(151,61,23):Muted;
                paid.Text=Target.ToString("yyyy/MM")+"  支払済み   "+SpendLine.Sum(visible,false);
                forecast.Text=Target.AddMonths(1).ToString("yyyy/MM")+"  予測（判明分）   "+(invalid?"—":SpendLine.Sum(visible,true));
                review.Text="低利用候補   "+visible.Count(x=>x.Low)+" 件      重複候補   "+visible.Count(x=>x.Duplicate || x.MultiplePlans)+" 件";
                export.Enabled=member.SelectedIndex==0 && !receipts.Failed && !missing;
                compare.Enabled=export.Enabled && !invalid;
            }catch{
                grid.Rows.Clear();lines.Clear();paid.Text=forecast.Text=review.Text="—";
                status.Text="一部の記録を確認できません";export.Enabled=compare.Enabled=false;
            }
            finally{grid.ResumeLayout();busy=false;}
            Preview();
        }
        void Preview()
        {
            var x=Current;
            if(x==null){info.Text="選択した月の記録はありません";detail.Clear();return;}
            var e=x.Entry;
            info.Text=x.Who+"   /   "+e.Provider+"     "+(x.Plan==""?"プラン不明":x.Plan+"（"+x.PlanSource+"）")+
                (x.RenewalDay.HasValue?"     更新 "+Renewal.Format(x.RenewalDay)+"  "+x.Upcoming:"")+
                (x.CancelDay.HasValue?"     解約期限 "+Renewal.Format(x.CancelDay):"");
            var text=new List<string>();
            text.Add("支払済み "+x.Paid+(e.Mine?"（"+x.Count+" 件）":"（共有値）")+"     前月 "+x.Previous+
                "      参考円換算 "+x.Equivalent(options.Rate)+"     会話単価 "+SpendLine.Unit(x.Yen,x.Dollar,e.Activity==null?(int?)null:e.Activity.Count)+"     更新日単価 "+x.Daily);
            text.Add(invalid?"予測設定を確認できません。上書きを防ぐため編集を停止しています。":"翌月予測 "+x.Forecast+"    "+x.Reason);
            if(e.Bill!=null)text.Add("本人登録 "+e.Bill.Currency+"   固定費 "+MonthlyRow.Number(e.Bill.Fee)+"   従量 "+MonthlyRow.Number(e.Bill.Usage)+(e.Bill.Estimate?"（概算）":"")+"   予算 "+MonthlyRow.Number(e.Bill.Budget)+"   "+e.BudgetText);
            if(x.Duplicate)text.Add("同じ AI・プラン・通貨・金額の支払いが複数あります。契約一覧と領収書を照合してください。");
            if(x.MultiplePlans)text.Add("同じ AI に複数プランの支払いがあります。途中変更や追加購入もあり得るため契約期間を確認してください。");
            if(e.Account!=null && e.Account.Meter.HasValue)text.Add("当月の追加利用 "+SpendLine.Money(null,e.Account.Meter)+"（支払済みや予測への加算なし）");
            if(x.Low)text.Add("更新日が少ないため利用頻度を確認してください。Web 専用の会話や未取得のログは含みません。");
            if(x.Unknown)text.Add("会話記録がないため、低利用かどうかは判定しません。");
            if(!e.Mine)text.Add("本人が共有した項目です。完了数・個別の明細は受信していません。");
            else foreach(var r in receipts.Items.Where(r=>r.Provider==e.Provider && Activity.Period(r.Day)==Activity.Period(Target)).OrderBy(r=>r.Day))
                text.Add("領収書  "+Renewal.Format(r.Day)+"   "+r.Currency+" "+MonthlyRow.Number(r.Amount)+"   "+r.Plan);
            ShowText(detail,string.Join("\r\n",text));
        }
        void Calendar()
        {
            using(var f=new FinanceCalendar(lines.Where(x=>x.Entry.Mine).ToList(),Target,options,Current==null?null:Current.Entry.Provider)){
                Inside.Show(f,this);options=f.Saved;
            }
            Render();
        }
        void Exchange()
        {
            using(var f=new RateDialog(options)){
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                options=f.Saved;
            }
            Render();
        }
        void Export(bool comparison)
        {
            if(member.SelectedIndex!=0)return;
            var rows=comparison?FinanceExport.Comparison(Target,lines):FinanceExport.Records(Activity.Period(Target),bills,receipts,options.Rate);
            if(rows.Count==1){Warn("この月の領収書と登録料金はありません。");return;}
            if(!Confirm("自分の "+Activity.Period(Target)+(comparison?" の費用・会話数・更新日・予測とその根拠を ":" の支払明細と登録料金を ")+(rows.Count-1)+" 行、暗号化せずに保存します。\n領収書の原本・メール・会話本文・共有メンバーは含みません。本人専用のローカルフォルダーを選んでください。"))return;
            using(var s=new SaveFileDialog{Title="新しいファイル名を指定",FileName=(comparison?"AI-comparison-":"AI-expenses-")+Activity.Period(Target),Filter="Excel ブック (*.xlsx)|*.xlsx|CSV UTF-8 (*.csv)|*.csv",RestoreDirectory=true,AddExtension=true,OverwritePrompt=false}){
                if(Inside.Show(s,this)!=DialogResult.OK)return;
                try{
                    string ext=Path.GetExtension(s.FileName).ToLowerInvariant();
                    if(ext!=".xlsx" && ext!=".csv")throw new IOException();
                    FinanceExport.Save(s.FileName,ext==".xlsx"?FinanceExport.Excel(rows,comparison):FinanceExport.Csv(rows));
                    Warn(comparison?"比較表を保存しました。予測は目安です。支払額には確認済みの領収書だけを含みます。":"保存しました。支払済みと本人登録は重複する場合があるため、別の列に分けています。");
                }catch{Warn("保存できません。ローカルディスクの新しいファイル名で保存してください。");}
            }
        }
    }

    internal sealed class RateDialog:ShareForm
    {
        internal FinanceSettings Saved;
        readonly TextBox field;
        readonly DateTimePicker day;
        readonly Label source;
        readonly Button load,save;
        DollarRate downloaded;
        bool writing;
        internal RateDialog(FinanceSettings current):base("米ドルの参考円換算",566,357)
        {
            Saved=current;
            L("米ドルの参考円換算",21,16,350,37,Heading);
            L("ECB の日次レートまたは手入力を利用します。すべての月で同じレートを使い、支払いの原通貨と金額は変更しません。",22,61,523,56);
            L("1 USD あたりの円",22,121,179,26,Strong);L("基準日",222,121,160,26,Strong);
            field=Add(new TextBox{MaxLength=12},22,152,178,28,"1 ドルあたりの円");
            day=Add(new DateTimePicker{Format=DateTimePickerFormat.Short,MinDate=new DateTime(1970,1,1),MaxDate=DateTime.Today.AddDays(1)},222,152,146,28,"基準日");
            load=B("ECB から取得",384,148,160,Download);
            source=L("",22,189,522,29,Strong);
            L("取得時のみ www.ecb.europa.eu に接続します。AI の利用情報は送りません。\n取引・会計用の確定レートではありません。",22,222,522,54);
            B("換算を解除",22,291,132,()=>Commit(null));
            B("キャンセル",284,291,121,Close);
            save=B("保存",419,291,125,Store,true);
            field.TextChanged+=delegate{MarkManual();};day.ValueChanged+=delegate{MarkManual();};
            if(current.Rate!=null)Set(current.Rate);else MarkManual();
        }
        void MarkManual(){if(!writing){source.Text="本人入力   小数点以下 6 桁まで";downloaded=null;}}
        void Set(DollarRate r)
        {
            writing=true;
            field.Text=r.Value.ToString("0.######",Activity.Iso);day.Value=Renewal.Parse(r.Day).Value;
            source.Text=r.Source;downloaded=r.ECB?r:null;writing=false;
        }
        async void Download()
        {
            load.Enabled=save.Enabled=field.Enabled=day.Enabled=false;load.Text="取得中…";
            try{
                var r=await Task.Run(()=>DollarRate.Fetch());
                if(!IsDisposed && Visible)Set(r);
            }catch{if(!IsDisposed && Visible)Warn("ECB の日次レートを確認できません。入力した値は変更していません。");}
            finally{if(!IsDisposed){load.Text="ECB から取得";load.Enabled=save.Enabled=field.Enabled=day.Enabled=true;}}
        }
        void Store()
        {
            decimal value;
            if(!decimal.TryParse(field.Text,System.Globalization.NumberStyles.AllowDecimalPoint,Activity.Iso,out value) ||
                value<=0 || value>10000 || decimal.Round(value,6)!=value){Warn("0 より大きく 10,000 以下の数値を小数点以下 6 桁以内で入力してください。");return;}
            Commit(downloaded??new DollarRate{Value=value,Day=Renewal.Format(day.Value)});
        }
        void Commit(DollarRate r)
        {
            var copy=Saved.Copy();copy.Rate=r;
            try{copy.Save(Feeds.Root);Saved=copy;DialogResult=DialogResult.OK;}catch{Warn("設定を保存できません。");}
        }
    }
}
