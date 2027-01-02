using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
namespace UsageSessions
{
    internal sealed class SakanaExternalHelp:ShareForm
    {
        internal SakanaExternalHelp():base("Sakana の外部アプリ連携",792,654)
        {
            L("Sakana を外部アプリで使う",20,12,745,40,Heading);
            L("この PC の OpenAI 互換チャットから 1 問だけ試せます。\n質問を確認して許可するまで、Sakana には送りません。",22,55,480,53);
            B("他のアプリで 01 を使う",522,63,244,delegate{
                using(var pair=new SakanaPairForm())Inside.Show(pair,this);
            },true);
            L("Claude Code・Codex・Hermes Agent・OpenCode",22,130,742,29,Strong).ForeColor=Teal;
            L("対応する履歴がこの PC にあれば、フォルダーの設定は不要です。Sakana の会話を終えたあと、活用レポートで「今月」→「再集計」を押します。残量だけでは会話を復元できません。",22,161,742,54);
            L("Python アプリで 01 の会話を記録する",22,224,742,28,Strong).ForeColor=Teal;
            L("Python の開発者向けです。Sakana の公式 API を使うアプリで、01 と同じキーを使ってください。下の例は既存の client を使用します。発行したキーや本文を本ツールへ送りません。",22,256,742,53);
            var code=BodyBox("Python 連携例",22,318,744,134);
            var location=Path.GetDirectoryName(Application.ExecutablePath);
            code.Text="import sys\r\nsys.path.append("+new JavaScriptSerializer().Serialize(location)+")\r\n"+
                "from sakana_sessions import Conversation\r\nchat = Conversation(client)\r\n"+
                "# 既存の client.chat.completions.create(...) を chat.chat(...) に変更\r\n"+
                "# client.responses.create(...) の場合は chat.respond(...) に変更";
            L("同じ会話では同じ chat を使い、新しい会話では新しく作ります。同期・非ストリーミング専用です。成功後に chat.recorded が True なら記録済みです。False でも質問を送り直さないでください。",22,462,742,55);
            L("質問は外部アプリから Sakana へ届き、契約枠や料金が発生します。履歴を自動取得するアプリでは Python 連携を併用しないでください。二重に数えることがあります。",22,524,742,48);
            B("例をコピー",22,595,176,delegate{
                try{Clipboard.SetText(code.Text);Warn("連携例をコピーしました。API キーは含みません。");}
                catch{Warn("コピーできませんでした。連携例を選択してコピーしてください。");}
            });
            B("戻る",633,595,133,Close);
        }
    }

    internal sealed class SakanaPairForm:ShareForm
    {
        readonly TextBox url,code,prompt;
        readonly Button start,copyUrl,copyCode,cancel,send;
        readonly CheckBox verification;
        readonly Label status;
        readonly Timer expiry=new Timer{Interval=1000};
        SakanaPair pair;
        bool sending;

        internal SakanaPairForm():base("他のアプリで 01 を使う",800,696)
        {
            L("他のアプリで 01 を使う",22,12,510,40,Heading);
            start=B("1 回の接続を開始",553,16,225,BeginPair,true);
            L("1　この PC の信頼できるアプリで、OpenAI 互換の Chat Completions を設定します。",22,61,756,28,Strong);
            L("ベース URL",22,104,127,30,Strong);
            url=Add(new TextBox{ReadOnly=true,BackColor=Paper,ForeColor=Ink},155,106,448,30,"ベース URL");
            copyUrl=B("URL をコピー",619,100,159,()=>Copy(url));
            L("API キー欄",22,151,127,39,Strong);
            code=Add(new TextBox{ReadOnly=true,Multiline=true,WordWrap=true,ShortcutsEnabled=false,
                BackColor=Paper,ForeColor=Ink,Font=Small},155,147,448,49,"API キー欄用の接続コード");
            copyCode=B("コードをコピー",619,153,159,()=>Copy(code));
            L("API キー欄には 5 分間だけ使える接続コードを貼り付けます。01 の本物のキーは入力しないでください。\nコードは外部アプリやクリップボードに残る場合があります。他の人に渡さないでください。",22,199,756,48);
            L("2　外部アプリで model=fugu、stream=false を指定し、新しいチャットを開きます。",22,255,756,29,Strong);
            L("user の質問 1 つだけを送ります（2,000 文字以内）。システム指示、ツール、追加の設定は外してください。\n個人情報や秘密は入力しないでください。質問はまず下の欄に届きます。",22,286,756,45);
            L("3　届いた質問の全文を確認してください。身に覚えがなければキャンセルします。",22,342,756,30,Strong);
            prompt=BodyBox("届いた質問の全文（読み取り専用）",22,379,756,107);
            verification=Add(new CheckBox{Text="動作確認として記録",Font=Strong},22,491,210,31);
            L("動作確認分も会話数の合計に含め、内訳に件数を表示します。",239,491,539,31);
            L("送信すると 01 の契約枠を使い、契約によっては料金がかかります。回答は外部アプリに返します。\nこのアプリの履歴には日時と識別情報のみを記録します。外部アプリには質問や回答が残る場合があります。",22,526,756,50);
            status=L("「1 回の接続を開始」を押すと、URL と接続コードが表示されます。",22,580,756,51,Strong);
            status.ForeColor=Teal;
            cancel=B("キャンセル",22,641,149,delegate{Finish("接続を終了しました。Sakana には送信していません。");});
            B("戻る",432,641,121,Close);
            send=B("この質問を送る",565,641,213,SendQuestion,true);
            copyUrl.Enabled=copyCode.Enabled=cancel.Enabled=send.Enabled=verification.Enabled=false;
            expiry.Tick+=delegate{
                if(pair!=null && !sending && String.IsNullOrEmpty(pair.Code))
                    Finish("5 分が経過したため接続を終了しました。Sakana には送信していません。");
            };
            FormClosed+=delegate{Release();};
            Disposed+=delegate{Release();expiry.Dispose();};
        }

        bool Current(SakanaPair active){
            return active!=null && active==pair && !Disposing && !IsDisposed;
        }
        void Release(){
            expiry.Stop();
            var active=pair;
            pair=null;
            if(active!=null)active.Dispose();
        }
        void ClearConnection(){
            copyUrl.Enabled=copyCode.Enabled=false;
            url.Clear();code.Clear();code.ClearUndo();
        }
        void Finish(string message){
            Release();
            ClearConnection();
            sending=false;
            cancel.Enabled=verification.Enabled=send.Enabled=false;
            verification.Checked=false;
            prompt.Clear();prompt.ClearUndo();
            status.Text=message;
            start.Enabled=true;
        }
        async void BeginPair(){
            if(pair!=null || sending)return;
            start.Enabled=false;
            SakanaPair active;
            try{active=pair=new SakanaPair();}
            catch(Exception){
                Finish("接続を開始できませんでした。Sakana には送信していません。");
                return;
            }
            try{
                url.Text=active.BaseUrl;code.Text=active.Code;
                cancel.Enabled=copyUrl.Enabled=copyCode.Enabled=true;
                status.Text="外部アプリからの質問を待っています。接続開始から 5 分以内に送信を許可してください。";
                expiry.Start();
                string question=await active.Receive();
                if(!Current(active))return;
                if(String.IsNullOrWhiteSpace(question))throw new InvalidDataException();
                ClearConnection();
                string text=question.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\r\n");
                prompt.Text=text;
                if(prompt.Text!=text)throw new InvalidDataException();
                prompt.Select(0,0);prompt.ScrollToCaret();
                verification.Enabled=send.Enabled=true;
                status.Text="質問が届きました。内容を確認し、Sakana に送信するか選んでください。";
            }catch(Exception){
                if(Current(active))Finish("質問を受け取れませんでした。接続期限、アプリの設定、01 の登録を確認してください。Sakana には送信していません。");
            }
        }
        void Copy(TextBox field){
            if(pair==null || sending || field.TextLength==0 || String.IsNullOrEmpty(pair.Code))return;
            try{
                var data=new DataObject();
                data.SetText(field.Text,TextDataFormat.UnicodeText);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new MemoryStream(new byte[4]));
                data.SetData("CanIncludeInClipboardHistory",false,new MemoryStream(new byte[4]));
                data.SetData("CanUploadToCloudClipboard",false,new MemoryStream(new byte[4]));
                Clipboard.SetDataObject(data,true);
                status.Text=field==url?"ベース URL をコピーしました。":"接続コードをコピーしました。外部アプリの API キー欄に貼り付けてください。";
            }catch(Exception){status.Text="コピーできませんでした。クリップボードを確認してください。";}
        }
        async void SendQuestion(){
            var active=pair;
            if(!Current(active) || sending || !send.Enabled || prompt.TextLength==0)return;
            bool test=verification.Checked;
            send.Enabled=cancel.Enabled=verification.Enabled=false;
            try{
                bool allowed=Confirm("今回の 1 問だけ、Sakana 01 に現在登録されているキーを使い、確認した質問を Sakana AI の公式 API で Fugu に送ります。\n"+
                    "契約枠を消費し、契約によっては料金がかかります。送信後は取り消せません。\n"+
                    "回答は接続元の外部アプリに渡ります。外部アプリには質問や回答が残る場合があります。\n"+
                    "このアプリの履歴には日時と識別情報のみを記録します。動作確認分も合計に含みます。\n"+
                    (test?"今回は動作確認として記録します。":"今回は通常の会話として記録します。")+"\n\nこの質問を送信しますか？");
                if(!Current(active))return;
                if(!allowed){Finish("接続を終了しました。Sakana には送信していません。");return;}
                sending=true;
                expiry.Stop();
                status.Text="回答を待っています。画面を閉じても送信は取り消せません。";
                string result=await Task.Run(()=>active.Send(test));
                if(Current(active))Finish(String.IsNullOrWhiteSpace(result)?"結果を確認できませんでした。自動再送はしません。":result);
            }catch(Exception){
                if(Current(active))Finish("処理を完了できませんでした。自動再送はしません。Sakana 側の利用状況を確認してください。");
            }
        }
    }
}
