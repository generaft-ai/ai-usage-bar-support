using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class OrgSetup : ShareForm
    {
        readonly TextBox tenant,client;
        readonly Label chosen;
        readonly bool microsoft;
        internal OrgCredential Credential{get;private set;}
        internal static string Notice(bool ms){
            return (ms?"ライセンス保有者の利用レポートを読み取ります。":"名簿と Gemini の利用イベントを読み取ります。")+
                "\n自動更新用の認証情報はこの Windows ユーザー用に暗号化して保存し、明細はメモリ内だけで扱います。";
        }
        internal OrgSetup(bool ms):base("自社の設定を使う",782,510){
            microsoft=ms;
            SuspendLayout();
            L(ms?"Microsoft 365 Copilot をつなぐ":"Google Workspace の Gemini をつなぐ",22,12,716,41,Heading);
            L("1　会社の IT 担当者が一度だけ準備します",23,63,464,30,Strong);
            B(ms?"Microsoft Entra を開く":"Google Cloud を開く",501,60,254,Open);
            L(ms?
                "Microsoft Entra ID の「アプリの登録」で、この組織用のアプリを登録します。モバイルとデスクトップのリダイレクト URI は http://localhost です。Microsoft Graph の委任されたアクセス許可 Reports.Read.All に管理者が同意します。":
                "社内プロジェクトで Admin SDK API を有効にし、Google Auth Platform で社内用デスクトップアプリを登録します。ユーザー名簿と監査レポートの読み取り権限が必要です。ダウンロードした OAuth クライアントの JSON は外部に送らないでください。",23,102,728,74);
            L(ms?"2　アプリの「概要」にある 2 つの ID を貼り付けます":"2　会社が用意した OAuth クライアントのファイルを選びます",23,178,729,33,Strong);
            if(ms){
                L("ディレクトリ（テナント）ID",23,217,220,31);
                tenant=Add(new TextBox{MaxLength=36},248,218,506,31,"テナント ID");
                L("アプリケーション（クライアント）ID",23,255,225,31);
                client=Add(new TextBox{MaxLength=36},248,256,506,31,"アプリケーション ID");
                L("複数テナント用の登録ではテナント ID を空欄にできます。シークレットは不要です。",23,287,720,24);
            }else{
                B("JSON を選ぶ",23,222,176,Pick);
                chosen=L("まだ選択していません",208,221,537,35,Strong);
                L("デスクトップ用の設定だけを使用します。サービスアカウント用の秘密鍵や Gemini API キーは使いません。",23,261,726,47);
            }
            L("3　ブラウザーで会社の管理者アカウントを選び、許可の内容を確認します",23,316,738,34,Strong);
            L(Notice(ms),23,351,727,69);
            B("登録手順を読む",23,443,184,Manual);
            B("戻る",380,443,127,Close);
            B("この設定を使う",519,443,236,Connect,true);
            ResumeLayout(true);
        }
        void Open(){
            Launch(microsoft?"https://entra.microsoft.com/":"https://console.cloud.google.com/auth/clients");
        }
        void Manual(){Launch("https://github.com/generaft-ai/ai-usage-bar-support/blob/sessions-v1.4.18/sessions/README.md#管理者接続の初期設定");}
        void Launch(string url){
            try{using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}}
            catch{Warn("会社のブラウザーで次のページを開いてください。\n"+url);}
        }
        void Pick(){
            using(var f=new OpenFileDialog{Title="デスクトップ用 OAuth クライアントを選択",Filter="JSON (*.json)|*.json",RestoreDirectory=true}){
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                try{
                    Credential=OrgCredential.FromGoogle(f.FileName);
                    chosen.Text="設定を確認しました　"+Credential.Client;
                }catch{Credential=null;chosen.Text="読み込みできません。PC 内のデスクトップ用 JSON を選んでください。";}
            }
        }
        void Connect(){
            try{
                if(microsoft){
                    var id=(tenant.Text.Trim()==""?"":tenant.Text.Trim()+"/")+client.Text.Trim();
                    OrgOAuth.Validate(true,id,null);
                    Credential=new OrgCredential{Microsoft=true,Client=id};
                }
                if(Credential==null){Warn("デスクトップ用の JSON を選んでください。");return;}
                DialogResult=DialogResult.OK;
            }catch(FormatException e){Warn(e.Message);}
        }
    }
}
