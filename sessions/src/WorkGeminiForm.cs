using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class WorkGeminiForm:ShareForm
    {
        readonly Action refresh;
        readonly TextBox key,prompt,answer;
        readonly ComboBox models;
        readonly Button list,forget,send,stop,copy;
        readonly Label status,usage;
        CancellationTokenSource active;
        Task stopping;
        bool closed;

        internal WorkGeminiForm(string draft,Action refresh):base("Gemini API で質問する",810,520)
        {
            this.refresh=refresh;
            L("Gemini API で質問する",20,8,330,39,Heading);
            L("会社が許可した API キーをお持ちの方向けです。",395,11,393,33);
            L("Google Workspace とは別に API 料金がかかる場合があります。キーはこの画面を閉じると入力欄から消えます。",21,49,768,27);
            L("1　API キー",20,83,180,26,Strong);
            L("2　使うモデルを選ぶ",531,83,258,26,Strong);
            key=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=512,ImeMode=ImeMode.Disable},21,114,262,29,"Gemini API キー");
            forget=B("消去",292,110,71,()=>{key.Clear();key.ClearUndo();key.Focus();});
            list=B("モデル一覧を取得",373,110,144,()=>Run(false));
            models=Combo("使う Gemini モデル",531,114,257);
            L("3　質問を書く",20,160,240,29,Strong);
            L("8,000 文字まで",278,160,112,29);
            L("今回の回答",413,160,128,29,Strong);
            usage=L("",537,158,251,33);
            usage.TextAlign=ContentAlignment.MiddleRight;
            prompt=BodyBox("Gemini への質問",21,194,374,173,true);
            answer=BodyBox("Gemini の回答",414,194,374,173);
            answer.ShortcutsEnabled=false;
            ShowText(prompt,draft??"");
            status=L("",20,376,769,43,Small);
            L("回答を受け取ると、利用日時・AI 名・取得できたトークン数をこの PC に記録します。キー・質問・回答は保存しません。",20,418,770,29);
            send=B("送信内容を確認",21,461,165,()=>Run(true),true);
            stop=B("中止",196,461,97,Stop);
            copy=B("回答をコピー",414,461,145,Copy);
            B("閉じる",678,461,110,Close);
            key.TextChanged+=delegate{
                if(closed)return;
                models.Items.Clear();answer.Clear();usage.Text="";
                Status("「モデル一覧を取得」で Google にキーを送って確認します。このとき質問は送りません。");
                Buttons();
            };
            models.SelectedIndexChanged+=delegate{
                if(models.SelectedIndex>=0)Status("送る前に個人情報や秘密が含まれていないか確認してください。毎回、質問欄の文章だけを送ります。");
                Buttons();
            };
            prompt.TextChanged+=delegate{Buttons();};
            Status("API キーを入力して「モデル一覧を取得」を押します。通常の Gemini を使う場合は前の画面に戻ってください。");
            Buttons();
            ActiveControl=key;
        }
        void Status(string message,bool warning=false)
        {
            status.ForeColor=warning?Color.SaddleBrown:Teal;
            status.Text=message;
        }
        void Buttons()
        {
            bool idle=active==null;
            key.Enabled=prompt.Enabled=idle;
            list.Enabled=forget.Enabled=idle && key.TextLength>0;
            models.Enabled=idle && models.Items.Count>0;
            send.Enabled=idle && models.SelectedIndex>=0 && prompt.TextLength>0;
            stop.Enabled=!idle && stopping==null;
            copy.Enabled=idle && answer.TextLength>0;
        }
        void Stop()
        {
            var current=active;
            if(current==null || stopping!=null)return;
            // HttpWebRequest.Abort may wait on the transport. Never block the UI while closing.
            stopping=Task.Run(()=>{try{current.Cancel();}catch(AggregateException){}});
            if(!closed){
                Status("中止しています。すでに送信した質問は取り消せず、利用料がかかる場合があります。",true);
                Buttons();
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !closed){
                closed=true;Stop();
                if(key!=null && !key.IsDisposed){key.Clear();key.ClearUndo();}
            }
            base.Dispose(disposing);
        }
        void EndRequest()
        {
            var source=active;
            active=null;
            if(stopping==null)source.Dispose();
            else{
                // Release the token source only after all Abort callbacks have finished.
                stopping.ContinueWith(t=>source.Dispose(),TaskScheduler.Default);
                stopping=null;
            }
            if(!closed)Buttons();
        }
        async void Run(bool ask)
        {
            if(active!=null || closed)return;
            string model=models.SelectedItem as string;
            string text=prompt.Text;
            if(ask){
                string error=WorkAi.Guard(text);
                if(!String.IsNullOrEmpty(error)){Status(error,true);return;}
                if(model==null || key.TextLength==0 || text.Contains(key.Text)){
                    Status("モデルを選び、質問に API キーを含めないでください。",true);return;
                }
                using(var check=new Consent(model,text)){
                    if(Inside.Show(check,this)!=DialogResult.OK || closed)return;
                }
            }else models.Items.Clear();
            var secret=key.Text;
            active=new CancellationTokenSource();
            var token=active.Token;
            if(ask){answer.Clear();usage.Text="";}
            Buttons();
            Status(ask?"Google に質問を送り、回答を待っています。中止しても料金がかかる場合があります。":"Google から文章用のモデルを取得しています…");
            try{
                if(!ask){
                    var names=await Task.Run(()=>WorkGemini.ListModels(secret,token),token);
                    if(closed)return;
                    if(stopping!=null){Status("モデルの取得を中止しました。");return;}
                    models.Items.AddRange(names);
                    Status("使うモデルを一覧から選んでください。質問はまだ送っていません。");
                    return;
                }
                bool saved=false;
                var result=await Task.Run(()=>{
                    var reply=WorkGemini.Ask(secret,model,text,token);
                    try{WorkAi.Record(false,true,reply.Tokens);saved=true;}catch{saved=false;}
                    return reply;
                },token);
                if(closed)return;
                ShowText(answer,result.Text);
                usage.Text=(result.Truncated?"途中まで　":"")+(result.Tokens.HasValue?
                    "合計 "+result.Tokens.Value.ToString("N0")+" トークン":"トークン数は未取得");
                bool updated=false;
                if(saved && refresh!=null)try{refresh();updated=true;}catch{}
                string note=!saved?"利用記録を保存できませんでした。質問を再送する必要はありません。":
                    !updated?"利用記録を保存しました。ホームを更新してください。":"利用記録を保存しました。";
                Status((result.Truncated?"出力上限のため回答は途中までです。":"回答を受け取りました。")+note,
                    !saved || !updated || result.Truncated);
            }catch(OperationCanceledException){
                if(!closed)Status(ask?"回答の受け取りを中止しました。送信済みの質問に料金がかかる場合があります。":"一覧の取得を中止しました。",true);
            }catch(WorkGeminiException e){
                if(!closed)Status(e.Message,true);
            }catch{
                if(!closed)Status("処理が完了しませんでした。再送する前に Google 側の利用状況をご確認ください。",true);
            }finally{
                secret=null;
                EndRequest();
            }
        }
        void Copy()
        {
            if(answer.TextLength==0 || active!=null)return;
            try{
                var data=new DataObject();
                data.SetText(answer.Text,TextDataFormat.UnicodeText);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new MemoryStream(new byte[4]));
                data.SetData("CanIncludeInClipboardHistory",false,new MemoryStream(new byte[4]));
                data.SetData("CanUploadToCloudClipboard",false,new MemoryStream(new byte[4]));
                Clipboard.SetDataObject(data,true);
                Status("回答をコピーしました。貼り付け先と内容を確認してください。");
            }catch{Status("コピーできませんでした。ほかのアプリがクリップボードを使っている場合があります。",true);}
        }
        sealed class Consent:ShareForm
        {
            internal Consent(string model,string prompt):base("Gemini API への送信確認",698,408)
            {
                L("この質問を Google に送りますか？",21,12,650,38,Heading);
                L("送信先　Google Gemini API　／　"+model,22,54,650,30,Strong);
                var preview=BodyBox("送信する質問の全文",22,91,654,144);
                ShowText(preview,prompt);
                L("質問を 1 回だけ送ります。Google Workspace とは別に API 料金がかかる場合があります。\r\n出力上限は 4,096 トークンです。中止後も料金がかかる場合があります。自動再送はしません。",22,243,654,52,Small);
                L("この PC に利用日時・AI 名・取得できたトークン数を記録します。質問と回答は記録しません。",22,292,654,39);
                var back=B("戻る",408,349,105,()=>{DialogResult=DialogResult.Cancel;});
                B("1 回送信する",523,349,153,()=>{DialogResult=DialogResult.OK;},true);
                CancelButton=back;
                ActiveControl=back;
            }
        }
    }
}
