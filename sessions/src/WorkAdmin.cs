using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class WorkAdmin:ShareForm
    {
        readonly ComboBox service;
        readonly Label how,summary,status,period,info;
        readonly Label[] numbers=new Label[3];
        readonly CheckBox link,demo;
        readonly Button save,reload,clear,choose,site,discuss;
        bool busy,sync;
        bool Microsoft{get{return service.SelectedIndex==0;}}
        internal static void ShowFor(IWin32Window owner,bool ms=true,bool example=false){
            using(var f=new OrgDashboard(ms,example))Inside.Show(f,owner);
        }
        internal WorkAdmin(bool ms,bool example=false):base("CSV で集計",790,515)
        {
            SuspendLayout();
            L("組織の使用量",22,13,149,39,Heading);
            demo=Add(new CheckBox{Text="見本",Font=Strong,ForeColor=Teal,Checked=example},178,15,73,34);
            service=Combo("会社で使う AI",255,19,275);
            service.Items.AddRange(new[]{"Microsoft 365 Copilot","Google Workspace • Gemini"});
            service.SelectedIndex=ms?0:1;
            site=B("管理画面を開く",558,14,208,delegate{
                if(!WorkAi.Open(Microsoft,true))Warn("会社のブラウザーで "+WorkAi.Admin(Microsoft)+" を開いてください。");
            });
            how=L("",23,60,745,49);
            choose=B("CSV を選んで集計",23,119,192,Choose,true);
            link=Add(new CheckBox{Text="集計画面を開くたびに同じ CSV を読み込む",Font=Small},233,121,341,32);
            reload=B("もう一度読み込む",585,119,181,ReloadLinked);
            L("許可された担当者のみ使用してください。本人の作業記録とは別に、この PC に集計結果と連携先だけを保存します。",23,163,750,29);
            summary=L("",23,195,743,32,Strong);
            for(int i=0;i<3;i++){
                int x=23+i*251;
                var top=L(i==0?"  対象アカウント":i==1?"  利用アカウント":"  合計",x,236,240,32,Strong);
                top.BackColor=PaintKit.Pale;if(i==2)info=top;
                numbers[i]=L("—",x,268,240,48,Heading);numbers[i].ForeColor=Teal;
                numbers[i].BackColor=PaintKit.Pale;numbers[i].TextAlign=ContentAlignment.MiddleCenter;
            }
            period=L("",23,325,742,30);
            L("「—」は列がない、または未確認です。最終利用日には期間外も含まれます。契約の残量や料金は取得しません。",23,358,748,27);
            status=L("",23,389,748,54,Strong);status.ForeColor=Teal;
            clear=B("この集計と連携を消す",23,458,210,Forget);
            discuss=B("AI に相談",245,458,120,Discuss);
            save=B("集計 CSV を保存",374,458,218,Save,true);
            B("閉じる",609,458,158,Close);
            link.CheckedChanged+=delegate{
                if(sync || busy || link.Checked)return;
                var old=WorkAi.Current.Get(Microsoft);
                if(old==null || old.File==null)return;
                try{
                    WorkAi.Update(d=>d.Set(Microsoft,new WorkImport{Summary=old.Summary,ReadUtc=old.ReadUtc}));
                    Display(WorkAi.Current.Get(Microsoft));status.Text="自動の再読み込みを止めました。集計は残っています。";
                }catch{link.Checked=true;Warn("ファイル連携を止められませんでした。");}
            };
            demo.CheckedChanged+=delegate{SelectService();};
            Shown+=delegate{SelectService();};
            service.SelectedIndexChanged+=delegate{SelectService();};
            FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
            ResumeLayout(true);
        }
        void SelectService(){
            if(busy)return;
            how.Text=Microsoft?
                "Microsoft 365 管理センターの「レポート」→「使用状況」→「Microsoft Copilot」でユーザー別の表をエクスポートします。PC 内に保存した UTF-8 の CSV（1 MiB 以内）を選びます。":
                "Google 管理コンソールの「AI とエージェント」→「AI 使用状況レポート」→「ユーザーレベルの AI 使用状況」で概要テーブルを出力し、PC に保存した CSV（UTF-8・1 MiB 以内）を選びます。";
            info.Text=Microsoft?"  プロンプト数":"  利用回数";
            link.Enabled=choose.Enabled=site.Enabled=!demo.Checked;
            if(demo.Checked){
                sync=true;link.Checked=false;sync=false;
                Display(Example());
                period.Text="見本　／　すべて架空のデータです。実際の利用記録や連携先には保存しません。";
                status.Text="「AI に相談」から、数値を使った面談の質問を準備できます。実際の CSV を集計するには見本を外してください。";
                save.Enabled=clear.Enabled=false;
                return;
            }
            var cached=WorkAi.Current.Get(Microsoft);
            sync=true;link.Checked=cached!=null && cached.File!=null;sync=false;
            Display(cached);ReloadLinked();
        }
        static string N(object n){return n==null?"—":String.Format(Activity.Iso,"{0:N0}",n);}
        void Display(WorkImport item){
            var d=item==null?null:item.Summary;
            numbers[0].Text=d==null?"—":N(d.Rows);numbers[1].Text=d==null?"—":N(d.Active);
            numbers[2].Text=d==null?"—":N(d.Interactions);
            summary.Text=d==null?"まだ取り込んでいません":("集計日数　"+(d.PeriodDays.HasValue?d.PeriodDays+" 日":"元の表で確認")+
                "　　　レポート更新日　"+(d.AsOf.HasValue?d.AsOf.Value.ToString("yyyy/MM/dd"):"不明")+
                (d.Active.HasValue && d.Rows>0?"　　　対象内の利用割合　"+(100m*d.Active.Value/d.Rows).ToString("0.#")+"%":""));
            period.Text=d==null?"表の中の氏名、メールアドレス、個別の明細は記録しません。":
                "読み込み　"+new DateTime(item.ReadUtc,DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm")+
                "　　　最終利用日　"+(d.Latest.HasValue?d.Latest.Value.ToString("yyyy/MM/dd"):"不明")+
                (item.File!=null?"　　　ファイル連携中":"");
            status.ForeColor=Teal;status.Text=WorkAi.Failed?"保存した設定が読めません。":d==null?
                "元の CSV はこの PC でのみ読み込みます。自動で読み直すには、先にチェックを入れてから CSV を選んでください。":
                "集計には選んだファイルだけを使用します。会社や対象期間が違う場合は、新しいファイルを選んでください。";
            reload.Enabled=d!=null && item.File!=null;
            discuss.Enabled=save.Enabled=clear.Enabled=d!=null;
        }
        WorkImport Example(){
            var s=Microsoft?
                "User name,Prompts submitted (any app),Active Days,Report Period\nA,22,8,30\nB,0,0,30\nC,16,5,30\nD,4,2,30":
                "Email,Overall usage,Active days,Gemini app\nA,High,9,High\nB,No usage,0,None\nC,High,8,High";
            return new WorkImport{ReadUtc=new DateTime(2026,10,1).Ticks,Summary=WorkUsageCsv.Parse(s,Microsoft)};
        }
        void Choose(){
            using(var f=new OpenFileDialog{Title="ユーザー別の CSV を選ぶ",Filter="CSV (*.csv)|*.csv",Multiselect=false,RestoreDirectory=true}){
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                if(WorkAi.Current.Get(Microsoft)!=null && !Confirm("この AI の前回の集計とファイル連携を入れ替えますか？\n元のファイルは変更しません。"))return;
                LoadCsv(f.FileName,link.Checked);
            }
        }
        void ReloadLinked(){
            var prior=WorkAi.Current.Get(Microsoft);
            if(!busy && prior!=null && prior.File!=null)LoadCsv(prior.File,true);
        }
        void Busy(bool value){
            busy=value;demo.Enabled=service.Enabled=choose.Enabled=site.Enabled=link.Enabled=!value;
            if(value){clear.Enabled=reload.Enabled=discuss.Enabled=save.Enabled=false;status.Text="確認しています…";}
        }
        async void LoadCsv(string path,bool watch){
            bool ms=Microsoft;
            Busy(true);
            string problem=null;
            try{
                await Task.Run(()=>{
                    var record=new WorkImport{Summary=WorkUsageCsv.Read(path,ms),ReadUtc=DateTime.UtcNow.Ticks,File=watch?path:null};
                    WorkAi.Update(d=>d.Set(ms,record));
                });
            }
            catch(FormatException e){problem=e.Message;}
            catch{problem="保存先か連携ファイルを確認してください。";}
            finally{
                Busy(false);
                var next=WorkAi.Current.Get(ms);Display(next);sync=true;link.Checked=next!=null && next.File!=null;sync=false;
                if(problem!=null){
                    status.ForeColor=Color.SaddleBrown;
                    status.Text=(next==null?"読み込めません。":"更新できません。前回の集計を表示しています。")+problem;
                    discuss.Enabled=save.Enabled=false;
                }
            }
        }
        void Forget(){
            if(!Confirm("この AI の集計と連携先をこの PC から消しますか？ 元の CSV は消しません。"))return;
            try{WorkAi.Update(d=>d.Set(Microsoft,null));SelectService();}
            catch{Warn("集計を消せませんでした。");}
        }
        void Discuss(){
            var item=demo.Checked?Example():WorkAi.Current.Get(Microsoft);
            if(item==null || busy)return;
            WorkConsult.ShowFor(this,(demo.Checked?"見本（架空データ）\r\n":"")+WorkAi.AdminCsv(Microsoft,item),Microsoft);
        }
        void Save(){
            var item=WorkAi.Current.Get(Microsoft);
            if(item==null || !Confirm("個別の明細を含まない集計 CSV を暗号化せずに保存します。\n少人数の集計から個人が推測される場合があります。保存しますか？"))return;
            using(var f=new SaveFileDialog{Filter="CSV UTF-8 (*.csv)|*.csv",FileName=(Microsoft?"Copilot":"Gemini")+"-usage-"+DateTime.Today.ToString("yyyyMMdd")+".csv",AddExtension=true,OverwritePrompt=false}){
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                try{
                    if(!String.Equals(Path.GetExtension(f.FileName),".csv",StringComparison.OrdinalIgnoreCase))throw new IOException();
                    var utf8=new UTF8Encoding(true);
                    FinanceExport.SaveReport(f.FileName,utf8.GetPreamble().Concat(utf8.GetBytes(WorkAi.AdminCsv(Microsoft,item))).ToArray());
                    status.Text="集計 CSV を保存しました。";
                }catch{Warn("保存できませんでした。PC 内の新しいファイル名を選んでください。");}
            }
        }
    }
}
