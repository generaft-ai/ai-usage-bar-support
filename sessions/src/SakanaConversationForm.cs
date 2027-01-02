using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class SakanaConversationForm:ShareForm
    {
        const int MaxTurns=8,MaxQuestion=2000,MaxAnswer=8000;
        readonly TextBox history,draft;
        readonly Label progress,length,status;
        readonly CheckBox verification;
        readonly Button send,restart;
        SakanaConversation chat=new SakanaConversation();
        bool busy,closed;
        string unconfirmed;

        internal SakanaConversationForm():base("Sakana 01 で会話",800,568)
        {
            SuspendLayout();
            L("Sakana 01　Fugu と会話",22,12,375,38,Heading);
            progress=L("",405,16,190,31,Strong);
            progress.TextAlign=ContentAlignment.MiddleRight;
            restart=B("新しい会話",613,14,165,NewConversation);
            L("通常の会話は回答が届くと活用レポートに 1 件として記録します。続けて質問しても 1 件です。",23,55,755,23);
            L("このアプリは本文を保存しません。戻るか、新しい会話を始めると、この画面の内容は消えます。",23,79,755,23);
            history=BodyBox("この会話の質問と回答",22,111,756,194);
            history.MaxLength=2*MaxTurns*(MaxQuestion+MaxAnswer+100);
            history.Text="下の欄に質問を書いて「送信内容を確認」を押してください。回答はここに表示されます。";
            history.ForeColor=Muted;
            L("質問",22,315,68,26,Strong);
            L("個人情報・機密情報・API キーは入力しないでください。",90,315,485,26);
            length=L("",579,315,199,26);
            length.TextAlign=ContentAlignment.MiddleRight;
            draft=BodyBox("Fugu に送る質問",22,348,756,76,true);
            draft.MaxLength=MaxQuestion;
            verification=Add(new CheckBox{Text="動作確認として記録",Font=Strong},23,431,198,30);
            L("動作確認も合計に含め、内訳に件数を明記します。最初の送信前に選びます。",226,431,552,30);
            status=L("",23,462,755,43);
            B("外部アプリの連携",22,515,205,delegate{
                using(var help=new SakanaExternalHelp())Inside.Show(help,this);
            });
            B("戻る",457,515,120,Close);
            send=B("送信内容を確認",588,515,190,SendQuestion,true);
            draft.TextChanged+=delegate{UpdateControls();};
            verification.CheckedChanged+=delegate{ShowMode();};
            FormClosed+=delegate{closed=true;chat=null;unconfirmed=null;};
            ShowMode();
            UpdateControls();
            ActiveControl=draft;
            ResumeLayout(true);
        }

        bool Open {get{return !closed && !IsDisposed && !Disposing;}}

        void Note(string message,bool warning=false)
        {
            status.Text=message;
            status.ForeColor=warning?Color.SaddleBrown:Teal;
        }

        void ShowMode()
        {
            Note((verification.Checked?"動作確認でも契約枠を使います。":"送信すると契約枠を使います。")+
                "契約によっては料金がかかります。毎回、確認後に送信します。");
        }

        void UpdateControls()
        {
            if(!Open)return;
            length.Text=draft.TextLength.ToString("N0")+" / 2,000 文字";
            // Do not inspect the conversation while the worker is updating it.
            if(busy){
                send.Enabled=restart.Enabled=draft.Enabled=verification.Enabled=false;
                return;
            }
            int turns=chat.Turns;
            progress.Text=turns+" / "+MaxTurns+" 往復";
            verification.Enabled=turns==0;
            restart.Enabled=turns>0 || draft.TextLength>0 || unconfirmed!=null;
            draft.Enabled=turns<MaxTurns;
            send.Enabled=draft.Enabled && !String.IsNullOrWhiteSpace(draft.Text);
        }

        void NewConversation()
        {
            if(!Open || busy)return;
            if(!Confirm("質問と回答、入力中の文章を消して、新しい会話を始めますか？\n記録済みの件数は変わりません。") || !Open)return;
            chat=new SakanaConversation();
            unconfirmed=null;
            history.Clear();history.ClearUndo();
            draft.Clear();draft.ClearUndo();
            verification.Checked=false;
            ShowMode();
            UpdateControls();
            draft.Focus();
        }

        bool Approve(string question,bool test,int turns)
        {
            string message="今回の送信に限り、Sakana 01 の登録済みキーを使います。\n"+
                "今回の質問（"+question.Length.ToString("N0")+" 文字）"+
                (turns==0?"":"と、この会話のこれまでの質問・回答（"+turns+" 往復）")+
                "を Sakana AI の公式 API で Fugu に送ります。\n"+
                "契約枠を使い、契約によっては料金がかかります。\n\n"+
                "このアプリが本文を保持するのは、この会話の間だけです。"+
                "この PC には連携先と会話を区別する ID、件数、日時、動作確認かどうかだけを記録します。\n"+
                (test?"動作確認として合計に含め、内訳にも件数を表示します。":
                    "回答を受け取ると、この会話を 1 件として自動集計します。")+
                (question==unconfirmed?"\n前回と同じ質問です。前回分も契約枠を使った可能性があります。":"")+
                "\n\n送信しますか？";
            return Inside.Say(this,message,"Sakana 01 から Fugu に送信",MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        void AppendTurn(string question,string answer,int turn)
        {
            if(turn==1){history.Clear();history.ForeColor=Ink;}
            bool shortened=answer.Length>MaxAnswer;
            if(shortened)answer=answer.Substring(0,Char.IsHighSurrogate(answer[MaxAnswer-1])?MaxAnswer-1:MaxAnswer);
            history.AppendText((turn==1?"":"\r\n\r\n")+"あなた　"+turn+"\r\n"+question+"\r\n\r\nFugu\r\n");
            int start=history.TextLength;
            history.AppendText(answer.Replace("\r\n","\n").Replace("\n","\r\n")+
                (shortened?"\r\n（回答は先頭 8,000 文字まで表示しています）":""));
            history.Select(start,0);
            history.ScrollToCaret();
        }

        async void SendQuestion()
        {
            if(!Open || busy || chat.Turns>=MaxTurns)return;
            string question=draft.Text.Trim();
            if(question.Length==0 || question.Length>MaxQuestion)return;
            string warning=Route.Guard(question);
            if(!String.IsNullOrEmpty(warning)){Note(warning,true);draft.Focus();return;}
            // Inside.Say runs a nested UI loop. Lock the controls before asking.
            busy=true;
            var current=chat;
            bool test=verification.Checked;
            UpdateControls();
            try{
                if(!current.Ready()){
                    Note("送信前に Sakana 01 の設定を確認してください。",true);
                    Warn(current.Error);
                    return;
                }
                if(!Approve(question,test,current.Turns) || !Open)return;
                Note("Fugu の回答を待っています。画面を閉じても送信は取り消せません。");
                unconfirmed=question;
                string answer=await Task.Run(()=>current.Send(question,test));
                if(!Open)return;
                if(answer==null){
                    Note("回答を確認できませんでした。自動で再送することはありません。",true);
                    Warn(current.Error);
                    return;
                }
                unconfirmed=null;
                draft.Clear();draft.ClearUndo();
                AppendTurn(question,answer,current.Turns);
                if(!String.IsNullOrEmpty(current.Error)){
                    Note("回答は届きましたが、集計の記録に問題があります。再送は不要です。",true);
                    Warn(current.Error);
                }else if(current.Turns>=MaxTurns){
                    Note("8 往復に達しました。別の質問は「新しい会話」から始めてください。");
                }else{
                    Note((test?"動作確認として記録しました。":"この会話は 1 件として集計されます。")+
                        "続けて質問する場合は、この会話の内容も送ります。");
                }
            }catch(Exception){
                if(Open)Note("処理を完了できませんでした。再送する前に Sakana 側の利用状況をご確認ください。",true);
            }finally{
                busy=false;
                if(Open){
                    UpdateControls();
                    if(draft.Enabled)draft.Focus();else restart.Focus();
                }
            }
        }
    }
}
