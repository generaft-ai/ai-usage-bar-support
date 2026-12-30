using System;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class WorkConsult:ShareForm
    {
        internal static string Summary(UsageReport r)
        {
            return (r.Sample?"見本（架空データ）":r.Team?"自分＋許諾済みの共有分":"自分のみ")+
                (r.Partial?"・一部未集計":"")+(r.InProgress?"・当月は途中":"")+"\r\n"+
                "最終更新月ごとに会話と作業を集計。手入力と依頼記録を含む。再開で集計月が変わる。未確認はゼロとみなさない。"+
                (r.Team?"共有範囲は月ごとに異なり、Gmail 共有は当月のみ。":"")+"\r\n"+
                String.Join("\r\n",r.Trend.Select(m=>Activity.Period(m.Month)+"　"+(m.Count<=0?"未確認":m.Count+" 件")))+
                "\r\n対象月の内訳　"+String.Join("、",r.Providers.Select(p=>UsageReport.Category(p.Name)+" "+p.Count+" 件"));
        }
        internal static void ShowFor(IWin32Window owner,string aggregate,bool ms){
            using(var f=new WorkConsult(aggregate,ms))Inside.Show(f,owner);
        }
        WorkConsult(string aggregate,bool ms):base("集計について AI に相談",735,444)
        {
            L("集計から次の一歩を考える",21,14,645,40,Heading);
            L("氏名や会話の内容を除いた下書きです。少人数でも人が特定されないか、社外に出せる内容か確認してください。",22,62,693,44);
            var box=BodyBox("相談の下書き",22,115,689,193,true);
            ShowText(box,"次の AI 活用記録から読み取れる事実と、まだ分からないことを分けてください。"+
                "利用率や生産性を推測せず、次の面談で聞く質問を 3 つ、来月試す改善策を 1 つ提案してください。\r\n\r\n"+aggregate);
            L("相談先",22,325,80,30,Strong);
            var ai=Combo("相談先",108,326,269);ai.Items.AddRange(new[]{WorkAi.Copilot,WorkAi.Gemini});ai.SelectedIndex=ms?0:1;
            L("ここではコピーや送信は行いません。",22,383,315,35);
            B("閉じる",380,381,129,Close);
            B("質問画面へ",519,381,192,delegate{
                string issue=WorkAi.Guard(box.Text);
                if(issue!=""){Warn(issue);return;}
                WorkChat.ShowFor(this,ai.SelectedIndex==0,box.Text,Inside.Shell==null?null:(Action)Inside.Shell.Scan);
            },true);
        }
    }
}
