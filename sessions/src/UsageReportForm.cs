using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class UsageReportForm:ReportCanvasForm
    {
        readonly Func<Snapshot> snapshot;
        readonly DateTimePicker period;
        readonly ComboBox scope;
        readonly CheckBox demo;
        readonly Button refresh,html,csv,pdf,discuss,sakana,previous,nextMonth,thisMonth;
        readonly DeskPanel panel;
        readonly Label status,demoPeriod,reading,coverage;
        UsageReport report;
        bool busy;
        readonly DataGridView details;
        readonly Timer poll=new Timer{Interval=15000};
        internal Func<Snapshot,DateTime,bool,UsageReport> ReadReport=UsageReport.Load;
        internal bool Continuous=UsageSchedule.Continuous;
        internal Func<UsageReport,bool> CheckSharing=r=>r.StillShared();
        int renderedRevision=-1;
        bool polling;
        int revision;
        public UsageReportForm(Func<Snapshot> get):this(get,false){}
        internal UsageReportForm(Func<Snapshot> get,bool showSample):base("活用レポート",836,726)
        {
            snapshot=get;
            L("活用レポート",18,11,134,38,Heading);
            L("対象月",156,15,48,30);
            previous=B("前月",206,12,55,()=>ChooseMonth(-1));
            period=Add(new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy 年 MM 月",
                MinDate=new DateTime(1970,1,1),MaxDate=DateTime.Today,Value=MonthStart(DateTime.Today),ShowUpDown=true},
                267,18,132,30,"対象月");
            nextMonth=B("翌月",405,12,55,()=>ChooseMonth(1));
            thisMonth=B("今月",466,12,55,()=>ChooseMonth(0));
            scope=Combo("集計の範囲",532,18,121);
            scope.Items.AddRange(new object[]{"自分のみ","自分＋共有分"});scope.SelectedIndex=0;
            demoPeriod=L("2026 年 9 月　　 自分＋共有分",213,15,432,31,Strong);demoPeriod.Visible=false;
            demo=Add(new CheckBox{Text="見本",Font=Strong,ForeColor=Teal},666,15,62,31);
            demo.Checked=showSample;
            refresh=B("再集計",735,12,81,Reload);
            status=L("",20,52,797,25,Strong);
            panel=Add(new DeskPanel{BackColor=Paper,AccessibleRole=AccessibleRole.Chart},18,81,800,322,"月別の推移と AI 別の内訳");
            panel.Paint+=(s,e)=>Draw(e.Graphics,report);
            reading=L("",21,401,795,29,Strong);
            reading.ForeColor=Teal;
            details=Table("AI 別の会話数・契約プラン・支払済み",18,433,800,140,
                new[]{"対象","AI","会話数","契約プラン","支払済み 円","支払済み USD","追加利用 USD"},
                new[]{80,131,80,0,110,120,120});
            details.ShowCellToolTips=true;
            details.RowTemplate.Height=D(27);
            details.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.False;
            foreach(int n in new[]{2,4,5,6}){
                details.Columns[n].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
                details.Columns[n].HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleRight;
            }
            L("会話や作業は最後に更新した月に 1 件と数え、子タスクは除きます。Gmail 共有は当月分のみ。「—」は未共有・未確認です。",21,574,795,22);
            L("支払済みは取得した領収書の合計です。追加利用は参考額で、支払済みに足しません。共有分は AI ごとの合計です。",21,596,795,22);
            coverage=L("",21,617,585,23);
            L("グラフは PDF・HTML、表は CSV で保存できます。共有先にご注意ください。",21,640,590,25,Strong).ForeColor=Teal;
            sakana=B("Sakana 01 で会話",620,624,198,delegate{
                if(busy || demo.Checked || report==null)return;
                using(var chat=new SakanaConversationForm())Inside.Show(chat,this);
                if(!IsDisposed)Reload();
            });
            B("組織の使用量",18,669,138,delegate{WorkAdmin.ShowFor(this,true,demo.Checked);});
            discuss=B("AI に相談",164,669,112,Consult);
            pdf=B("PDF を保存",284,669,137,()=>Save("pdf"),true);
            html=B("HTML を保存",429,669,137,()=>Save("html"));
            csv=B("CSV を保存",574,669,126,()=>Save("csv"));
            B("閉じる",708,669,110,()=>Close());
            poll.Tick+=delegate{
                if(!Visible || !Enabled || demo.Checked || polling || busy)return;
                var current=snapshot();
                if(Continuous || renderedRevision<0 || (current!=null && current.UsageRevision!=renderedRevision))Reload(true);
                else if(report!=null && report.Team && (report.HasShared || report.Trend.Any(m=>m.Shared>0)))AuditSharing();
            };
            Disposed+=delegate{poll.Dispose();};
            Shown+=delegate{poll.Start();Reload();};
            period.ValueChanged+=delegate{Reload();};
            scope.SelectedIndexChanged+=delegate{Reload();};
            demo.CheckedChanged+=delegate{Reload();};
        }
        static DateTime MonthStart(DateTime date){return new DateTime(date.Year,date.Month,1);}
        void ChooseMonth(int step)
        {
            if(busy || demo.Checked)return;
            var today=DateTime.Today;
            var target=step==0?MonthStart(today):MonthStart(period.Value).AddMonths(step);
            if(target<period.MinDate || target>today)return;
            if(period.MaxDate!=today)period.MaxDate=today;
            period.Value=target;
        }
        void SetBusy(bool value)
        {
            if(value)revision++;
            busy=value;
            period.Visible=scope.Visible=!demo.Checked;demoPeriod.Visible=demo.Checked;
            previous.Visible=nextMonth.Visible=thisMonth.Visible=!demo.Checked;
            var selected=MonthStart(period.Value);
            var current=MonthStart(DateTime.Today);
            previous.Enabled=!busy && selected>period.MinDate;
            nextMonth.Enabled=!busy && selected<current;
            thisMonth.Enabled=!busy && selected!=current;
            period.Enabled=scope.Enabled=!busy;
            demo.Enabled=refresh.Enabled=!busy;
            sakana.Enabled=!busy && !demo.Checked && report!=null;
            discuss.Enabled=pdf.Enabled=html.Enabled=csv.Enabled=!busy && report!=null;
        }
        static string Amount(decimal? value,bool usd)
        {
            return value.HasValue?value.Value.ToString(usd?"#,0.00####":"#,0.######",Activity.Iso):"—";
        }
        internal static string ReadChart(UsageReport view)
        {
            if(view.Current.Count==0)
                return "記録が見つからなくても、使っていないとは限りません。「対象月」で別の月を見てみましょう。";
            string month=view.Month.Month+" 月";
            string guide="左は月ごとの件数。右は "+month+" の AI 別の件数と、全体に占める割合です。";
            // Only compare complete personal months. Membership and the
            // coverage of shared records may vary even between adjacent months.
            var prior=view.Trend[view.Trend.Count-2];
            if(view.Partial || view.InProgress || (view.Team && !view.Sample) || prior.Count<=0)return guide;
            long change=view.Current.Count-prior.Count;
            string comparison=change==0?"同じです。":Number(Math.Abs(change))+" 件"+(change>0?"多いです。":"少ないです。");
            return guide+" "+month+" は "+prior.Month.Month+" 月"+(change==0?"と":"より ")+comparison;
        }
        void Display(UsageReport next)
        {
            bool changed=report==null || report.Csv()!=next.Csv();
            report=next;
            status.ForeColor=next.Partial?Color.SaddleBrown:Teal;
            status.Text=next.Month.ToString("yyyy 年 M 月")+"    "+
                (next.Sample?"見本（架空のデータ）　「見本」のチェックを外すと元の記録に戻ります。":next.Team?
                (!next.HasShared?"この月の共有記録はありません":"自分＋共有分"):"自分のみ")+
                (next.InProgress?"    今月を表示中（月の途中）":"")+(next.Partial?"    一部の記録を集計できませんでした":"")+
                (next.Sample?"":"    自動集計 "+DateTime.Now.ToString("HH:mm:ss"));
            reading.Text=ReadChart(next);
            coverage.Text=next.Sample?"見本はすべて架空のデータです。":
                next.SakanaNote!=""?next.SakanaNote:
                next.SakanaUnknown?"Sakana の会話数は未確認。右のボタンで開始できます。Muse はメイン会話のみ。":
                "Muse はメイン会話のみ。Sakana は確認できた会話・作業のみです。";
            coverage.AutoEllipsis=true;
            coverage.AccessibleDescription=coverage.Text;
            if(!changed)return;
            panel.AccessibleDescription=status.Text+"。"+String.Join("、",next.Trend.Select(m=>m.Month.ToString("M月")+" "+Number(m.Count)))+
                "。"+String.Join("、",next.Providers.Select(x=>x.Name+" "+Number(x.Count)));
            panel.Invalidate();
            var anchor=details.CurrentRow==null?null:details.CurrentRow.Tag as string;
            int top=details.FirstDisplayedScrollingRowIndex;
            details.Rows.Clear();
            foreach(var x in next.Lines.OrderByDescending(l=>l.Shared)){
                string plans=UsageLine.SafePlans(x.Plans);
                int i=details.Rows.Add(x.Shared?"共有分":"自分",x.Name,
                    x.Count.HasValue?x.Count.Value.ToString("N0",Activity.Iso):"—",plans==""?"—":plans,
                    Amount(x.Jpy,false),Amount(x.Usd,true),Amount(x.Meter,true));
                var row=details.Rows[i];
                row.Tag=(x.Shared?"S":"L")+x.Name;
                if(anchor==(string)row.Tag)details.CurrentCell=row.Cells[1];
            }
            if(top>0 && top<details.Rows.Count)details.FirstDisplayedScrollingRowIndex=top;
        }
        void ClearReport(string message)
        {
            report=null;details.Rows.Clear();panel.AccessibleDescription="";panel.Invalidate();
            status.Text=message;reading.Text=coverage.Text="";
        }
        void Reload(){Reload(false);}
        async void AuditSharing()
        {
            var shown=report;
            polling=true;
            bool allowed=false;
            try{allowed=await Task.Run(()=>CheckSharing(shown));}
            catch{ }
            finally{polling=false;}
            if(!allowed && !IsDisposed && shown==report && !busy){
                ClearReport("共有の許可や記録を確認できません。「再集計」で確認してください。");
                SetBusy(false);
            }
        }
        async void Reload(bool automatic)
        {
            if(busy || IsDisposed)return;
            if(automatic)polling=true;
            else{SetBusy(true);ClearReport("記録を集計しています…");}
            int current=revision;
            try{
                if(demo.Checked){Display(UsageReport.Demo());return;}
                var data=snapshot();var month=period.Value;bool team=scope.SelectedIndex==1;
                if(data==null || (data.Loaded==DateTime.MinValue && data.Rows.Count==0 && data.Errors==0)){
                    renderedRevision=-1;ClearReport("読み込み中です。自動で再集計します。");return;
                }
                renderedRevision=data.UsageRevision;
                var next=await Task.Run(()=>ReadReport(data,month,team));
                if(!IsDisposed && current==revision)Display(next);
            }catch{if(!IsDisposed && current==revision)ClearReport("集計できませんでした。接続や共有の状態を確認してください。"+(Continuous?"自動で再試行します。":"「再集計」で再試行できます。"));}
            finally{
                if(automatic)polling=false;
                if(!IsDisposed && current==revision)SetBusy(false);
            }
        }
        async void Consult()
        {
            if(busy || report==null)return;
            var shown=report;
            if(shown.Team && !shown.Sample){
                SetBusy(true);
                try{
                    var data=snapshot();
                    var latest=await Task.Run(()=>UsageReport.Load(data,shown.Month,true));
                    if(IsDisposed)return;
                    if(latest.Csv()!=shown.Csv()){
                        Display(latest);Warn("集計が変わりました。新しい内容を確認してください。");return;
                    }
                }catch{if(!IsDisposed)Warn("共有状況を確認できません。再集計してください。");return;}
                finally{if(!IsDisposed)SetBusy(false);}
            }
            WorkConsult.ShowFor(this,WorkConsult.Summary(shown),WorkAi.Current.Default!=WorkAi.Gemini);
        }
        async void Save(string extension)
        {
            if(busy || report==null)return;
            var shown=report;
            bool asHtml=extension=="html",asPdf=extension=="pdf";
            if(!shown.Sample && !Confirm((shown.Team?"自分と許可された共有分":"自分のみ")+"の会話数・契約プラン・支払額などを暗号化せずに保存します。\n"+
                "少人数の集計から個人が推測されることがあります。共有を停止しても保存済みのファイルは残ります。\n保存しますか？"))return;
            using(var picker=new SaveFileDialog{Title="新しいファイル名を指定",DefaultExt=extension,AddExtension=true,
                FileName=(shown.Sample?"SAMPLE-":"")+ "AI-usage-"+Activity.Period(shown.Month)+(shown.Team?"-team":"-self")+"."+extension,
                Filter=asPdf?"PDF (*.pdf)|*.pdf":asHtml?"HTML (*.html)|*.html":"CSV UTF-8 (*.csv)|*.csv",RestoreDirectory=true,OverwritePrompt=false})
            {
                if(Inside.Show(picker,this)!=DialogResult.OK || IsDisposed)return;
                SetBusy(true);
                try{
                    if(!String.Equals(Path.GetExtension(picker.FileName),"."+extension,StringComparison.OrdinalIgnoreCase))throw new IOException();
                    byte[] document=null;
                    if(asPdf){
                        pdf.Text="PDF 作成中…";
                        try{document=await UsagePdf.Render(shown);}
                        catch{
                            if(!IsDisposed)Warn("PDF を作成できませんでした。WebView2 を確認してください。HTML を保存してブラウザーの印刷から PDF にすることもできます。");
                            return;
                        }
                        if(IsDisposed)return;
                    }
                    // Recheck consent and totals after rendering, just before writing.
                    if(shown.Team && !shown.Sample){
                        var data=snapshot();
                        var latest=await Task.Run(()=>UsageReport.Load(data,shown.Month,true));
                        if(IsDisposed)return;
                        if(latest.Csv()!=shown.Csv()){
                            Display(latest);Warn("集計が変わったので、保存を止めました。新しい内容を確認してください。");return;
                        }
                    }
                    if(asPdf)FinanceExport.SaveReport(picker.FileName,document);
                    else WriteReport(picker.FileName,shown,asHtml);
                    Warn("保存しました。\n"+picker.FileName+(asHtml?"\nブラウザーの印刷で PDF にもできます。":""));
                }catch{if(!IsDisposed)Warn("保存できませんでした。共有の状態を確認し、PC 内の新しいファイル名で保存してください。");}
                finally{if(!IsDisposed){pdf.Text="PDF を保存";SetBusy(false);}}
            }
        }
        internal static void WriteReport(string path,UsageReport r,bool html)
        {
            if(!String.Equals(Path.GetExtension(path),html?".html":".csv",StringComparison.OrdinalIgnoreCase))throw new IOException();
            var utf8=new UTF8Encoding(true);
            var bytes=utf8.GetPreamble().Concat(utf8.GetBytes(html?UsageHtml.Render(r):r.Csv())).ToArray();
            FinanceExport.SaveReport(path,bytes);
        }

    }
    internal abstract class ReportCanvasForm:ShareForm
    {
        protected ReportCanvasForm(string title,int width,int height):base(title,width,height){}
        protected static string Number(long value){return value<=0?"—":value.ToString("N0",Activity.Iso);}
        void T(Graphics g,string text,Font font,Color color,int x,int y,int w,int h,TextFormatFlags align=TextFormatFlags.Left)
        {
            TextRenderer.DrawText(g,text,font,new Rectangle(D(x),D(y),D(w),D(h)),color,align|TextFormatFlags.NoPrefix|
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
        }
        void Box(Graphics g,int x,int y,int w,int h,Color color,int radius=5)
        {
            PaintKit.Box(g,new RectangleF(D(x),D(y),D(w),D(h)),D(radius),color,Color.Transparent);
        }
        protected void Draw(Graphics g,UsageReport r)
        {
            if(r==null)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            string[] names={"会話・作業の記録","記録のある AI",r.Team?"記録のある集計元":"前月の記録"};
            long[] numbers={r.Current.Count,r.Current.Tools,r.Team?r.Current.People:r.Trend[4].Count};
            for(int i=0;i<3;i++){
                int x=i*269;
                Box(g,x,0,262,76,i==0?PaintKit.Night:PaintKit.Pale,10);
                T(g,names[i],Strong,i==0?Paper:Muted,x+15,6,232,25);
                string value=numbers[i]<=0?"記録を確認できず":Number(numbers[i])+(i==1?"  種類":"  件");
                T(g,value,Heading,i==0?Paper:Ink,x+15,30,232,38);
            }
            T(g,"6 か月の推移",Strong,Ink,4,88,170,30);
            T(g,"単位は件",Small,Muted,210,88,94,30,TextFormatFlags.Right);
            long top=r.Trend.Max(m=>m.Count);
            Box(g,2,278,306,2,Line);
            for(int i=0;i<6;i++){
                var m=r.Trend[i];int x=i*51,h=top<=0 || m.Count==0?0:Math.Max(3,(int)(128.0*m.Count/top));
                if(h>0)Box(g,x+10,277-h,31,h,i==5?Teal:Color.FromArgb(174,174,237));
                T(g,Number(m.Count),Small,i==5?Teal:Ink,x,250-h,51,24,TextFormatFlags.HorizontalCenter);
                T(g,m.Month.ToString("M月"),Small,Muted,x,285,51,23,TextFormatFlags.HorizontalCenter);
            }
            Box(g,325,97,1,213,Line);
            T(g,"AI 別の内訳",Strong,Ink,345,88,181,30);
            T(g,"件数",Small,Muted,527,88,87,30,TextFormatFlags.Right);
            T(g,"全体の何％？",Small,Muted,616,88,91,30,TextFormatFlags.Right);
            T(g,r.Team?"集計元":"更新日数",Small,Muted,708,88,88,30,TextFormatFlags.Right);
            if(r.Providers.Count==0){
                T(g,"この月の記録を確認できませんでした。",Strong,Ink,346,176,450,26);
                T(g,"上の「見本」にチェックを入れると、練習用のグラフが出ます。",Small,Muted,346,204,450,29);
            }
            int y=119,step=r.Providers.Count<=7?28:r.Providers.Count==8?25:r.Providers.Count==9?22:19;
            foreach(var item in r.Providers){
                double percent=100.0*item.Count/r.Current.Count;
                T(g,item.Name==WorkAi.Copilot?"M365 Copilot":item.Name,Font,Ink,345,y,102,26);
                Box(g,452,y+10,94,7,PaintKit.Pale);
                Box(g,452,y+10,Math.Max(2,(int)Math.Round(percent*.94)),7,Teal);
                T(g,Number(item.Count),Strong,Ink,548,y,66,26,TextFormatFlags.Right);
                T(g,percent<0.1?"<0.1%":percent>99.9 && percent<100?">99.9%":percent.ToString("0.0",Activity.Iso)+"%",Small,Teal,616,y,91,26,TextFormatFlags.Right);
                T(g,r.Team?Number(item.People)+" 件":Number(item.Days)+" 日",Small,Muted,708,y,88,26,TextFormatFlags.Right);
                y+=step;
            }
        }
    }
}
