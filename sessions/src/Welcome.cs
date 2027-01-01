using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    // Keep the real window, collectors, invitation registration and background
    // jobs out of the first-run preview. The normal window saves view.json.
    internal sealed class Welcome:ReportCanvasForm
    {
        internal static bool Required(){return !File.Exists(Prefs.PathName);}
        readonly Label title,note;
        readonly DeskPanel overview,chart;
        readonly Button preview;
        public Welcome():base("AI Usage Bar Sessions   /   1.4.15",848,552)
        {
            ShowInTaskbar=true;
            StartPosition=FormStartPosition.CenterScreen;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var logo=Add(new DeskPanel(),24,22,42,42,"AI Usage Bar Sessions");
            logo.Paint+=(s,e)=>{
                PaintKit.Box(e.Graphics,new RectangleF(0,0,D(41),D(41)),D(11),PaintKit.Night,Color.Transparent);
                PaintKit.Icon(e.Graphics,"brand",D(8),D(8),D(25),Paper);
            };
            title=L("",80,8,740,38,Heading);
            note=L("",81,44,738,27);
            note.ForeColor=Teal;
            overview=Add(new DeskPanel(),24,85,800,322,"使い方");
            Step(0,"report","どの AI を、どれくらい使った？",
                "「活用レポート」で、会話や作業の記録を直近 6 か月のグラフと AI 別の表で確認できます。");
            Step(1,"team","面談で見せるのは、集計結果だけで大丈夫です",
                "氏名や会話の本文を含まないレポートを保存できます。コンサルタントへの自動送信はありません。");
            Step(2,"help","困ったら「はじめてガイド」を開きましょう",
                "ホームから、使いたい AI の接続や、メンバーと共有する範囲の設定を順番に進められます。");
            var sample=UsageReport.Demo();
            chart=Add(new DeskPanel{AccessibleRole=AccessibleRole.Chart,Visible=false},24,85,800,322,"活用レポートの見本・架空データ");
            chart.AccessibleDescription="2026 年 9 月 "+Number(sample.Current.Count)+" 件。"+
                String.Join("、",sample.Trend.Select(m=>m.Month.ToString("M月")+" "+Number(m.Count)))+"。"+
                String.Join("、",sample.Providers.Select(x=>x.Name+" "+Number(x.Count)));
            chart.Paint+=(s,e)=>Draw(e.Graphics,sample);
            L("「この PC で始める」を押す前に、画面共有を止めてください。",24,417,800,27,Strong);
            L("対応する AI の履歴を読み込み、作業名などをホームに表示します。利用状況の取得には各サービスへの通信を伴います。",24,445,800,27);
            preview=B("見本を見る",24,492,170,()=>ShowSample(!chart.Visible));
            CancelButton=B("閉じる",481,492,124,Close);
            B("この PC で始める",617,492,207,()=>{started=true;Close();},true);
            ShowSample(false);
        }
        bool started;
        internal void Run(Func<Form> open)
        {
            using(var context=new ApplicationContext(this)){
                FormClosed+=delegate{
                    if(!started)return;
                    // Transfer the main message loop before this handle is destroyed.
                    // No collector exists while the preview is on screen.
                    Hide();
                    context.MainForm=open();
                    context.MainForm.Show();
                };
                Application.Run(context);
            }
        }
        void Step(int row,string icon,string heading,string detail)
        {
            int y=row*108;
            var card=new DeskPanel{Bounds=new Rectangle(0,D(y),D(800),D(98))};
            overview.Controls.Add(card);
            card.Paint+=(s,e)=>{
                PaintKit.Box(e.Graphics,new RectangleF(1,1,D(796),D(94)),D(12),Paper,Line);
                PaintKit.Box(e.Graphics,new RectangleF(D(21),D(26),D(44),D(44)),D(12),PaintKit.Pale,Color.Transparent);
                PaintKit.Icon(e.Graphics,icon,D(31),D(36),D(24),Teal);
            };
            card.Controls.Add(new Label{Text=heading,Font=Strong,ForeColor=Ink,Bounds=new Rectangle(D(84),D(18),D(700),D(26)),TextAlign=ContentAlignment.MiddleLeft});
            card.Controls.Add(new Label{Text=detail,Font=Small,ForeColor=Muted,Bounds=new Rectangle(D(84),D(46),D(700),D(34)),TextAlign=ContentAlignment.MiddleLeft});
        }
        void ShowSample(bool show)
        {
            title.Text=show?"活用レポートの見本":"AI の使い方を一緒に振り返りましょう";
            note.Text=show?"2026 年 9 月　｜　すべて架空のデータです。記録の件数から生産性や実人数は判断できません。":
                "「見本を見る」なら、この PC の履歴を読み込まずに試せます。ログインは不要です。";
            overview.Visible=!show;
            chart.Visible=show;
            preview.Text=show?"説明に戻る":"見本を見る";
        }
    }
}
