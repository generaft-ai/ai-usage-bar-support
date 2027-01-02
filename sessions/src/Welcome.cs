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
        public Welcome():base("AI Usage Bar Sessions   /   1.4.24",848,552)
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
            Step(0,"report","1　まずは「見本を見る」",
                "練習用のグラフが出ます。「説明に戻る」でいつでもこの画面に戻れます。");
            Step(1,"help","2　自分の記録を見るときは「この PC で始める」",
                "「はじめてガイド」が開きます。「AI を選ぶ」で、ふだん使っている AI を探しましょう。");
            Step(2,"team","3　「活用レポートを見る」で会話や作業の件数を確認",
                "初めは記録がなくても大丈夫です。ガイドの「ホーム」を押すと、AI の一覧に戻れます。");
            var sample=UsageReport.Demo();
            chart=Add(new DeskPanel{AccessibleRole=AccessibleRole.Chart,Visible=false},24,85,800,322,"活用レポートの見本・架空データ");
            chart.AccessibleDescription="2026 年 9 月 "+Number(sample.Current.Count)+" 件。"+
                String.Join("、",sample.Trend.Select(m=>m.Month.ToString("M月")+" "+Number(m.Count)))+"。"+
                String.Join("、",sample.Providers.Select(x=>x.Name+" "+Number(x.Count)));
            chart.Paint+=(s,e)=>Draw(e.Graphics,sample);
            L("画面をほかの人に見せているときは、画面共有を止めてから始めてください。",24,417,800,27,Strong);
            L("「この PC で始める」で履歴を読み、各 AI と通信します。担当者への共有には別の許可が必要です。",24,445,800,27);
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
            title.Text=show?"活用レポートの見本":"はじめて使う方へ";
            note.Text=show?"2026 年 9 月の架空のデータです。次は「この PC で始める」で設定に進めます。":
                "見本だけなら、ログインは不要です。このパソコンの記録も読みません。";
            overview.Visible=!show;
            chart.Visible=show;
            preview.Text=show?"説明に戻る":"見本を見る";
        }
    }
}
