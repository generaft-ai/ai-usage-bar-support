using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    // A public client may be shared by many companies. Only its ID can come
    // from the signed catalog. Credentials and report bodies stay off Pages.
    internal sealed class OrgLogin : ShareForm
    {
        internal const string Home="https://generaft-ai.github.io/ai-usage-bar-support/sessions/customer/organization/";
        internal const string Privacy="https://generaft-ai.github.io/ai-usage-bar-support/sessions/customer/privacy/";
        readonly Label state,identity;
        readonly Button proceed,local,retry;
        readonly CheckBox pilot;
        readonly bool microsoft;
        readonly Func<OrgCredential> configured;
        readonly Func<bool,CancellationToken,OrgCredential> resolve;
        readonly CancellationTokenSource source=new CancellationTokenSource();
        bool looking,closed;
        internal OrgCredential Credential{get;private set;}

        internal OrgLogin(bool ms,OrgSync job):this(ms,()=>OrgCredential.Provisioned(ms)??job.Registered(),OrgCatalog.Resolve){}
        internal OrgLogin(bool ms,Func<OrgCredential> initial,Func<bool,CancellationToken,OrgCredential> catalog)
            :base("管理者で接続",804,536){
            microsoft=ms;configured=initial;resolve=catalog;
            SuspendLayout();
            L(ms?"Microsoft 365 Copilot に接続":"Google Workspace の Gemini に接続",23,12,756,43,Heading);
            state=L("接続先を確認しています…",23,61,747,46,Strong);
            identity=L("",23,107,752,32);
            L("取得する情報と目的",23,152,736,30,Strong);
            L(ms?
                "Microsoft 365 の利用レポートを読み取る権限を求めます。Copilot のライセンス保有者のアカウント名、利用日、プロンプト数などを読み取り、直近 28 日の利用状況を表示します。":
                "ユーザー名簿と監査レポートを読み取る権限を求めます。アカウントの ID・メールアドレスと Gemini の利用日時・イベントを照合し、直近 28 日の利用状況を表示します。",23,184,755,60);
            L("この PC での扱い",23,248,752,29,Strong);
            L("AI Usage Bar Sessions は質問・回答の本文を取得しません。認証情報を Windows ユーザーごとに暗号化して保存し、"+UsageSchedule.Timing("起動時と 6 時間ごと")+"に更新します。「連携を解除」でこの PC の取得を止められます。\n明細はメモリ内で扱い、提供者に送りません。"+(ms?
                "集計は明示した場合だけ CSV 保存や AI への相談に使えます。":
                "集計は選んだ場合のみ CSV 保存できます。外部の AI には渡しません。"),23,278,754,89);
            L("会社が許可したアカウントと権限を確認してください。未確認のアプリと表示された場合は中止してください。",23,370,754,43);
            B("プライバシー",23,420,160,()=>Open(Privacy));
            B("接続の説明",194,420,144,()=>Open(Home));
            local=B("自社の設定を使う",350,420,200,Manual);
            retry=B("接続状況を更新",562,420,214,Lookup);
            pilot=Add(new CheckBox{Text="検証を許可された管理者です",Visible=false},23,478,341,40);
            B("キャンセル",372,478,151,Close);
            proceed=B("同意してログイン",534,478,242,Accept,true);
            pilot.CheckedChanged+=delegate{proceed.Enabled=Credential!=null && (!Credential.Pilot || pilot.Checked);};
            proceed.Enabled=local.Enabled=retry.Enabled=false;
            Shown+=delegate{Lookup();};
            ResumeLayout(true);
        }
        protected override void Dispose(bool disposing){
            if(disposing && !closed){closed=true;source.Cancel();source.Dispose();}
            base.Dispose(disposing);
        }
        void Open(string url){
            try{using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}}
            catch{Warn("会社のブラウザーで開いてください。\n"+url);}
        }
        async void Lookup(){
            if(looking || closed)return;
            looking=true;proceed.Enabled=retry.Enabled=local.Enabled=false;
            Credential=null;pilot.Visible=pilot.Checked=false;
            state.Text="接続先を確認しています…";identity.Text="";
            var cancel=source.Token;
            bool managed=false,allowLocal=false;
            try{
                var value=await Task.Run(()=>{
                    OrgCredential entry;
                    try{entry=configured();}
                    catch{throw new FormatException("この PC の接続設定を読み込めません。会社の IT 担当者にご確認ください。");}
                    managed=entry!=null;
                    allowLocal=!managed;
                    return entry??resolve(microsoft,cancel);
                },cancel);
                if(closed || cancel.IsCancellationRequested)return;
                if(value==null){
                    state.ForeColor=Color.SaddleBrown;
                    state.Text="提供者側で接続の準備中です。お客様側の登録は不要です。準備完了後にもう一度お試しください。";
                    identity.Text="「見本」や「CSV で集計」は接続前でも使えます。";
                    local.Enabled=true;
                }else{
                    SetClient(value,managed);
                    local.Enabled=!managed;
                }
            }catch(Exception ex){
                if(closed || cancel.IsCancellationRequested)return;
                local.Enabled=allowLocal;
                state.ForeColor=Color.SaddleBrown;
                state.Text=ex is FormatException?ex.Message:"接続先を確認できません。時間をおいてもう一度お試しください。";
            }finally{
                if(!closed){looking=false;retry.Enabled=true;}
            }
        }
        void SetClient(OrgCredential entry,bool managed){
            if(entry.Microsoft!=microsoft || entry.Refresh!=null)throw new InvalidOperationException();
            OrgOAuth.Validate(microsoft,entry.Client,entry.Secret);
            if(!managed && (!String.IsNullOrEmpty(entry.Secret) || entry.Client.Contains("/")))throw new InvalidOperationException();
            state.ForeColor=Teal;
            state.Text=managed?"登録済みの設定で接続します。ブラウザーで会社のアカウントを選んでください。":
                "AI Usage Bar Sessions の共通アプリを使用します。会社ごとのアプリ登録は不要です。";
            if(entry.Pilot){
                state.ForeColor=Color.SaddleBrown;
                state.Text="検証用の接続です。提供元の審査・動作確認は未完了です。一般のお客様は利用開始までお待ちください。";
            }
            identity.Text="アプリ ID　"+entry.Client;
            Credential=entry;pilot.Checked=false;pilot.Visible=entry.Pilot;
            proceed.Enabled=!entry.Pilot;
        }
        void Manual(){
            if(looking)return;
            using(var f=new OrgSetup(microsoft)){
                if(Inside.Show(f,this)!=DialogResult.OK || f.Credential==null)return;
                SetClient(f.Credential,true);
                local.Enabled=false;
            }
        }
        void Accept(){
            if(!closed && !looking && Credential!=null && (!Credential.Pilot || pilot.Checked))DialogResult=DialogResult.OK;
        }
    }
}
