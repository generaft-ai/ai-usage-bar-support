using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class OrgDashboard : ShareForm
    {
        readonly ComboBox service;
        readonly CheckBox sample;
        readonly Button login,refresh,members,forget,save,consult;
        readonly Label scope,when,status,metrics,hint;
        readonly Label[] counts=new Label[3];
        readonly Timer timer=new Timer{Interval=500};
        OrgView view;
        bool Ms{get{return service.SelectedIndex==0;}}
        OrgSync Sync{get{return OrgSync.For(Ms);}}
        internal OrgDashboard(bool ms,bool demo):base("組織の使用量",808,508){
            SuspendLayout();
            L("組織の使用量",22,12,176,37,Heading);
            service=Combo("会社で使う AI",201,17,289);
            service.Items.AddRange(new[]{"Microsoft 365 Copilot","Google Workspace • Gemini"});
            service.SelectedIndex=ms?0:1;
            sample=Add(new CheckBox{Text="見本",Checked=demo,ForeColor=Teal,Font=Strong},514,14,88,34);
            B("CSV で集計",616,12,170,delegate{using(var f=new WorkAdmin(Ms,sample.Checked))Inside.Show(f,this);});
            scope=L("",23,57,760,44);
            login=B("管理者で接続",22,112,188,Connect,true);
            refresh=B("今すぐ更新",220,112,169,RefreshNow);
            members=B("メンバーを見る",399,112,186,Details);
            forget=B("連携を解除",595,112,191,Disconnect);
            when=L("",23,161,760,33,Strong);
            for(int i=0;i<3;i++){
                int x=22+i*258;
                var title=L(i==0?"  対象アカウント":i==1?"  利用アカウント":"",x,204,248,34,Strong);
                title.BackColor=PaintKit.Pale;
                if(i==2)metrics=title;
                counts[i]=L("—",x,238,248,52,Heading);
                counts[i].TextAlign=ContentAlignment.MiddleCenter;
                counts[i].BackColor=PaintKit.Pale;counts[i].ForeColor=Teal;
            }
            hint=L("",23,299,763,46);
            status=L("",23,350,763,73,Strong);
            L("個別の明細は相談文や出力に含めません。",22,437,307,36);
            consult=B("AI に相談",332,437,120,Consult);
            save=B("集計 CSV を保存",462,437,188,Save);
            B("閉じる",660,437,126,Close);
            service.SelectedIndexChanged+=delegate{ShowState();};
            sample.CheckedChanged+=delegate{ShowState();};
            timer.Tick+=delegate{if(!sample.Checked && view!=Sync.Current)ShowState();};
            Shown+=delegate{ShowState();timer.Start();};
            ResumeLayout(true);
        }
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
        internal static OrgView Example(bool ms){
            var day=new DateTime(2026,9,30,0,0,0,DateTimeKind.Utc);
            var list=new List<OrgMember>();
            foreach(int count in ms?new[]{22,0,16,4}:new[]{9,0,8}){
                list.Add(new OrgMember{Name="見本メンバー "+(char)('A'+list.Count),Count=count,Active=count>0,
                    Latest=count==0?(DateTime?)null:day.AddDays(-list.Count)});
            }
            return new OrgView{ReadUtc=day,Report=new OrgReport{Members=list,Summary=new WorkUsageSummary{
                AsOf=day,Latest=day,PeriodDays=28,Active=list.Count(x=>x.Active==true),Rows=list.Count,Interactions=list.Sum(x=>x.Count)}}};
        }
        static string N(object n){return n==null?"—":String.Format(Activity.Iso,"{0:N0}",n);}
        static string Stamp(DateTime utc){return utc.ToLocalTime().ToString("MM/dd HH:mm");}
        void ShowState(){
            bool demo=sample.Checked;
            view=demo?Example(Ms):Sync.Current;
            var s=view.Report==null?null:view.Report.Summary;
            scope.Text=Ms?
                "Microsoft Graph から、Microsoft 365 Copilot のライセンス保有者を集計します。\nライセンスのない Copilot Chat は対象外です。組織の設定によりアカウント名が伏せられます。":
                "Google Workspace の名簿と Gemini の利用イベントを照合します。停止中のアカウントも含みます。\n利用イベントには Workspace アプリの機能も含まれ、質問数とは異なります。";
            metrics.Text=Ms?"  プロンプト数":"  利用イベント数";
            counts[0].Text=s==null?"—":N(s.Rows);
            counts[1].Text=s==null?"—":N(s.Active)+(s!=null && s.Rows!=0 && s.Active.HasValue?"   ("+(100m*s.Active.Value/s.Rows).ToString("0.#")+"%)":"");
            counts[2].Text=s==null?"—":N(s.Interactions);
            when.Text=demo?"見本　／　直近 28 日間の架空データ":s==null?
                (view.Busy?"確認中":view.Reauth?"再接続が必要です":view.Connected?"取得待ち":"未接続　／　管理者の許可が必要です"):
                "直近 28 日　　"+(Ms?"レポート更新日":"集計基準日（UTC）")+"　"+(s.AsOf.HasValue?s.AsOf.Value.ToString("yyyy/MM/dd"):"—")+
                "　　　取得　"+Stamp(view.ReadUtc);
            hint.Text=demo?"「メンバーを見る」で 1 人ずつの利用状況を確認できます。見本を外すと管理者の接続に戻ります。":
                "「—」は未確認です。公式レポートの反映には時間がかかる場合があります。\nアプリ起動時と起動中は 6 時間ごとに更新します。"+(view.Connected && !view.Busy && !view.Reauth && view.DueUtc>DateTime.UtcNow?"  次回　"+Stamp(view.DueUtc):"");
            status.ForeColor=!demo && !view.Busy && view.Message!=""?Color.SaddleBrown:Teal;
            status.Text=demo?"見本は保存されません。どちらの AI でも、集計をもとに相談文を作れます。":
                view.Message!=""?view.Message:
                s!=null?"自動更新中です。メンバーの一覧はこの PC のメモリ内でのみ扱います。":
                "「管理者で接続」から会社のアカウントでログインし、読み取りを許可します。初回のみ、会社の IT 担当者によるアプリ登録が必要です。";
            login.Text=view.Busy?"取得を中止":view.Reauth?"再接続":view.Connected?"接続済み":"管理者で接続";
            login.Enabled=!demo && (view.Busy || !view.Connected || view.Reauth);
            refresh.Enabled=!demo && view.Connected && !view.Busy && !view.Reauth;
            forget.Enabled=!demo && view.Connected && !view.Busy;
            members.Enabled=s!=null && s.Rows>0 && !view.Busy && (demo || view.Message=="");
            consult.Enabled=s!=null && (demo || view.Message=="") && !view.Busy;
            save.Enabled=!demo && consult.Enabled;
        }
        void Connect(){
            if(sample.Checked)return;
            var job=Sync;
            if(view.Busy){job.Cancel();return;}
            OrgCredential credential;
            try{credential=OrgCredential.Provisioned(Ms)??job.Registered();}
            catch{Warn("会社のアプリ設定を読み込めません。IT 担当者に配布設定を確認してください。");return;}
            if(credential==null){
                using(var setup=new OrgSetup(Ms)){
                    if(Inside.Show(setup,this)!=DialogResult.OK)return;
                    credential=setup.Credential;
                }
            }else if(!Confirm(OrgSetup.Notice(Ms)+"\n登録済みのアプリで接続しますか？\n"+credential.Client))return;
            if(credential!=null)job.Start(credential,view);
            ShowState();
        }
        void RefreshNow(){if(!sample.Checked)Sync.Start(null,view);ShowState();}
        void Disconnect(){
            if(sample.Checked || !Confirm("この PC で自動更新を止めて、この AI のログイン情報と取得結果を消しますか？\n会社側の許可、CSV の設定と保存済みファイルは残ります。"))return;
            try{if(!Sync.Forget())Warn("先に取得を中止してから解除してください。");}
            catch{Warn("接続情報を消せませんでした。保存先を確認してください。");}
            ShowState();
        }
        void Details(){
            if(view.Report==null)return;
            using(var form=new OrgMembers(Ms,view,sample.Checked))Inside.Show(form,this);
        }
        internal static string Aggregate(bool ms,OrgView current){
            var item=new WorkImport{Summary=current.Report.Summary,ReadUtc=current.ReadUtc.Ticks};
            return WorkAi.AdminCsv(ms,item).Replace("管理者CSVの集計",ms?
                "Microsoft Graph のライセンス保有者に限る":"Google Workspace の名簿と利用イベントの照合。質問数とは異なる")
                .Replace("利用回数","利用イベント数").Replace("レポート更新日",ms?"レポート更新日":"集計基準日（UTC）");
        }
        void Consult(){
            if(view.Report!=null && (sample.Checked || view==Sync.Current))
                WorkConsult.ShowFor(this,(sample.Checked?"見本（架空データ）\r\n":"")+Aggregate(Ms,view),Ms);
        }
        void Save(){
            var current=view;
            if(sample.Checked || current.Report==null || !Confirm("個別の明細を除いた集計だけを暗号化せずに保存します。少人数の集計から個人が推測される場合があります。保存しますか？"))return;
            using(var f=new SaveFileDialog{Filter="CSV UTF-8 (*.csv)|*.csv",FileName=(Ms?"Copilot":"Gemini")+"-28days-"+DateTime.Today.ToString("yyyyMMdd")+".csv",AddExtension=true,OverwritePrompt=false}){
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                if(current!=Sync.Current){Warn("集計が更新されました。内容を確認してもう一度保存してください。");return;}
                try{
                    if(!String.Equals(Path.GetExtension(f.FileName),".csv",StringComparison.OrdinalIgnoreCase))throw new IOException();
                    var enc=new UTF8Encoding(true);
                    FinanceExport.SaveReport(f.FileName,enc.GetPreamble().Concat(enc.GetBytes(Aggregate(Ms,current))).ToArray());
                    status.Text="集計 CSV を保存しました。";
                }catch{Warn("PC 内の新しいファイル名を選んでください。");}
            }
        }
    }
}
