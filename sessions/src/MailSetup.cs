using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class MailSetup : MailGuide
    {
        const string CreateUrl="https://script.google.com/home/projects/create";
        const string GuideUrl="https://github.com/generaft-ai/ai-usage-bar-support/blob/main/MAIL-LINK.md";
        readonly TextBox deployment,key;
        readonly CheckBox own;
        readonly Label status;
        readonly Button connect,disconnect,copy,create,guide,close;
        bool busy;

        internal MailSetup() : base("Gmail 招待の初期設定  |  AI Usage Bar Sessions")
        {
            Copy("Gmail で招待を送る準備",24,7,485,39,Heading);
            guide=ActionButton("詳しい手順を開く",603,12,183,()=>OpenPage(GuideUrl));
            Copy("設定するのは招待を送る人だけです。一度設定すれば、次からは相手の名前とメールアドレスだけで招待できます。",24,47,762,25);
            Rule(78);
            Step("1","自分の Google アカウントに、招待専用のプログラムを用意する",88,720);
            Copy("下のボタンでコードをコピーし、Apps Script を開きます。最初のコードをすべて消して貼り付け、保存してください。\n他の人が編集できない、自分専用のプロジェクトを使います。",62,117,724,44);
            copy=ActionButton("同梱コードをコピー",62,165,199,CopyScript);
            create=ActionButton("Apps Script で新規作成",272,165,223,()=>OpenPage(CreateUrl));
            Step("2","Google の画面で setup を選び、「実行」を押す",213,720);
            Copy("メールの送信と、期限が切れたデータの定期削除について、権限を確かめて許可します。\n歯車の「プロジェクトの設定」→「スクリプト プロパティ」に、管理キー AUB_ADMIN ができます。",62,241,724,46);
            Step("3","「デプロイ」→「新しいデプロイ」→「ウェブアプリ」を選ぶ",296,720);
            Copy("実行ユーザーを「自分」、アクセスできる人を「全員」にして公開します。招待の受付 URL が公開されます。\n利用状況は暗号化して保存します。管理キーは誰にも教えず、自分で作成した URL と組み合わせてください。",62,324,724,46);
            Rule(378);
            Copy("ウェブアプリの URL",24,387,178,28,Strong);
            deployment=Add(new TextBox{MaxLength=280},210,389,576,28,"末尾が /exec の URL またはデプロイ ID");
            Copy("管理キー  AUB_ADMIN",24,423,181,28,Strong);
            key=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=128},210,425,576,28,"管理キー AUB_ADMIN");
            own=Add(new CheckBox{Text="この URL が自分で作成し、管理しているウェブアプリのものだと確認しました。",ForeColor=TextInk},
                24,461,762,27);
            status=Band("",496,48);
            SetStatus("末尾が /exec の URL またはデプロイ ID を使います。「接続を確認して保存」で指定先に管理キーを送ります。\n送信元を確認するだけで、招待メールは送りません。",false);
            disconnect=ActionButton("この PC の送信設定を解除",24,557,224,Disconnect);
            close=ActionButton("閉じる",445,557,121,Close);
            CancelButton=close;
            connect=ActionButton("接続を確認して保存",577,557,209,Connect,true);
            deployment.TextChanged+=InputsChanged;
            key.TextChanged+=InputsChanged;
            own.CheckedChanged+=delegate{EnableActions();};
            EnableActions();
        }

        void SetStatus(string message,bool error)
        {
            status.Text=message;
            status.ForeColor=error?Problem:Dim;
            status.BackColor=error?Color.FromArgb(255,240,234):Tint;
        }

        void InputsChanged(object sender,EventArgs args)
        {
            own.Checked=false;
            EnableActions();
        }

        void EnableActions()
        {
            create.Enabled=copy.Enabled=guide.Enabled=disconnect.Enabled=close.Enabled=!busy;
            deployment.Enabled=key.Enabled=!busy;
            own.Enabled=!busy && deployment.TextLength!=0 && key.TextLength!=0;
            connect.Enabled=own.Enabled && own.Checked;
        }

        void OpenPage(string url)
        {
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch{SetStatus("ブラウザーを開けませんでした。既定のブラウザーの設定を確認してください。",true);}
        }

        void CopyScript()
        {
            // Copy only the bundled public code on an explicit button click.
            try{
                using(var stream=typeof(MailSetup).Assembly.GetManifestResourceStream("InviteRelay.gs"))
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true),true)){
                    string script=reader.ReadToEnd();
                    if(String.IsNullOrWhiteSpace(script))throw new InvalidDataException();
                    Clipboard.SetText(script.Replace("\r\n","\n").Replace("\n","\r\n"),TextDataFormat.UnicodeText);
                }
                SetStatus("同梱コードをコピーしました。新しい Apps Script プロジェクトに貼り付けて保存してください。",false);
            }catch{
                SetStatus("コードをコピーできません。配布 ZIP 内の relay フォルダーから Code.gs を開いてください。",true);
            }
        }

        async void Connect()
        {
            if(busy || !own.Checked || !connect.Enabled)return;
            string deploy;
            try{deploy=RelayHttp.Deployment(deployment.Text.Trim());}
            catch{
                SetStatus("ウェブアプリの実行 URL またはデプロイ ID を確認してください。編集画面の URL は使えません。",true);
                deployment.Focus();return;
            }
            string secret=key.Text.Trim();
            if(!Regex.IsMatch(secret,@"\A[a-f0-9]{64}\z")){
                SetStatus("管理キーは 0～9 と a～f の 64 文字です。AUB_ADMIN の値だけをコピーしてください。",true);
                key.Focus();return;
            }
            busy=true;key.Clear();EnableActions();
            SetStatus("送信元の Google アカウントを確認しています…",false);
            try{
                string owner=await Task.Run(()=>MailRelay.Local.Configure(deploy,secret));
                if(IsDisposed || Disposing)return;
                Warn("Gmail 招待の送信元を登録しました。\n\n"+owner+"\n\nこの設定で招待メールは送っていません。");
                busy=false;
                DialogResult=DialogResult.OK;
                Close();
            }catch{
                if(IsDisposed || Disposing)return;
                SetStatus("接続を確認できません。URL の末尾が /exec か、公開範囲が「全員」か確認し、管理キーをもう一度入力してください。",true);
            }finally{
                secret=null;
                busy=false;
                if(!IsDisposed && !Disposing)EnableActions();
            }
        }

        void Disconnect()
        {
            if(busy || !Confirm("この PC から招待用の管理キーと送信元の設定を削除しますか？\n\n既存の共有、Google 側のウェブアプリや権限は残ります。"))return;
            try{
                MailRelay.Local.Disconnect();
                key.Clear();
                DialogResult=DialogResult.OK;
                Close();
            }catch{SetStatus("設定を解除できません。保存先を確認してから、もう一度お試しください。",true);}
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
            if(!e.Cancel)key.Clear();
            base.OnFormClosing(e);
        }
    }
}
