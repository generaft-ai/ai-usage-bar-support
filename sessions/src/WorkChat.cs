using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    // Web mode uses the customer's managed browser. An open page is not proof
    // of login or submission and cannot be counted as usage.
    internal sealed class WorkChat:ShareForm
    {
        readonly bool ms;
        readonly Action refresh;
        readonly TextBox draft;
        readonly Label note,counts;
        readonly CheckBox favorite;
        readonly Button record,copy,undo;
        bool pending,writing;
        string Service{get{return ms?WorkAi.Copilot:WorkAi.Gemini;}}
        internal static void ShowFor(IWin32Window parent,bool microsoft,string seed,Action changed)
        {
            using(var w=new WorkChat(microsoft,seed,changed))Inside.Show(w,parent);
        }
        internal WorkChat(bool microsoft,string seed,Action changed):base("会社の AI に頼む",790,513)
        {
            SuspendLayout();ms=microsoft;refresh=changed;
            L(Service,22,11,345,42,Heading);
            favorite=Add(new CheckBox{Text="次から「AI に頼む」で最初に開く",Checked=WorkAi.Current.Default==Service,Font=Strong},401,15,365,35);
            favorite.CheckedChanged+=delegate{SetDefault();};
            L("会社で使うブラウザーのアカウントを使います。パスワードや認証コードは公式サイトだけに入力してください。",23,56,752,30);
            StudioGuide.Number(L("1",23,101,26,26,Strong));
            L("会社のアカウントを確かめる",61,98,293,32,Strong);
            B("公式サイトを開く",551,95,215,Open);
            L(WorkAi.Site(ms),62,130,589,23);
            StudioGuide.Number(L("2",23,168,26,26,Strong));
            L("質問を書く",61,164,150,32,Strong);
            L("質問はクリップボードの履歴や同期先にも残る場合があります。",231,165,529,32);
            draft=BodyBox("公式サイトに貼り付ける質問",62,201,704,79,true);
            draft.MaxLength=8000;draft.Text=seed??"";draft.Modified=false;
            note=L("質問をコピーして公式サイトに貼り付け、内容を確認してから送信します。",62,285,432,46);
            copy=B("質問をコピーして公式サイトを開く",496,290,270,CopyAndOpen,true);
            StudioGuide.Number(L("3",23,345,26,26,Strong));
            L("送信後にこの画面に戻り、右のボタンで 1 件記録",61,341,434,33,Strong);
            L("任意です。質問と回答は残さず、活用レポートに 1 件加えます。",62,373,477,26);
            record=B("送信したので記録する",551,343,215,Record);record.Enabled=false;
            counts=L("",23,404,579,38,Small);
            undo=B("直近の記録を消す",607,405,159,Undo);UpdateCount();
            B("組織の使用量を見る",22,454,188,delegate{WorkAdmin.ShowFor(this,ms);});
            if(!ms)B("Gemini API で直接頼む",222,454,200,delegate{
                using(var f=new WorkGeminiForm(draft.Text,refresh))Inside.Show(f,this);
                UpdateCount();
            });
            B("ほかの AI を選ぶ",437,454,168,()=>{DialogResult=DialogResult.Retry;});
            B("閉じる",617,454,149,Close);
            draft.TextChanged+=delegate{
                pending=false;record.Enabled=false;
                note.Text="自動送信はしません。社内情報・個人情報は入力しないでください。";
                note.ForeColor=Muted;
            };
            FormClosing+=(s,e)=>{
                if(writing){e.Cancel=true;DialogResult=DialogResult.None;return;}
                if(draft.Modified && draft.TextLength>0 && !Confirm("編集中の質問を閉じますか？ ここで書いた内容は残りません。")){
                    e.Cancel=true;DialogResult=DialogResult.None;
                }
            };
            ActiveControl=draft;draft.Select(0,0);ResumeLayout(true);
        }
        void Open(){
            if(!WorkAi.Open(ms))Warn("ブラウザーを開けませんでした。会社のブラウザーで "+WorkAi.Site(ms)+" を開いてください。");
        }
        void CopyAndOpen(){
            string warning=WorkAi.Guard(draft.Text);
            if(warning!=""){note.ForeColor=Color.SaddleBrown;note.Text=warning;draft.Focus();return;}
            try{Clipboard.SetText(draft.Text);}
            catch{Warn("コピーできませんでした。他のアプリでクリップボードを使っていないか確認してください。");return;}
            pending=true;record.Enabled=true;note.ForeColor=Teal;
            note.Text="公式サイトで Ctrl + V で貼り付け、確認して送信します。送信後はここに戻り、下の手順 3 へ進みます。";
            Open();
        }
        async void Undo(){
            if(writing)return;
            var item=WorkAi.Current.Entries.LastOrDefault(x=>x.Service==Service);
            if(item==null || !Confirm(Service+" の "+new DateTime(item.Utc,DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm")+
                " の記録 1 件をこの PC から消しますか？ 公式サイトの履歴は変わりません。"))return;
            writing=true;undo.Enabled=false;
            try{
                await Task.Run(()=>WorkAi.Update(d=>d.Entries.RemoveAll(x=>x.Id==item.Id)));
                if(refresh!=null)refresh();note.Text="この PC の直近の記録を消しました。";
            }catch{Warn("記録を消せませんでした。");}
            finally{writing=false;UpdateCount();}
        }
        void UpdateCount(){
            undo.Enabled=WorkAi.Current.Entries.Any(x=>x.Service==Service);
            var month=Activity.Period(DateTime.Today);
            int n=WorkAi.Current.Entries.Count(x=>x.Service==Service && Activity.Period(new DateTime(x.Utc,DateTimeKind.Utc).ToLocalTime())==month);
            counts.Text=WorkAi.Failed?"設定を読み込めません。新しい記録は保存できません。":
                "今月の依頼記録　"+n+" 件　／　公式の残量や、ほかの画面での送信は未取得です。";
        }
        async void SetDefault(){
            if(writing)return;
            bool on=favorite.Checked;
            writing=true;favorite.Enabled=record.Enabled=false;
            try{await Task.Run(()=>WorkAi.Update(d=>d.Default=on?Service:""));}
            catch{favorite.Checked=!on;Warn("最初に開く AI を保存できませんでした。");}
            finally{writing=false;favorite.Enabled=true;record.Enabled=pending;}
        }
        async void Record(){
            if(!pending || writing)return;
            writing=true;copy.Enabled=record.Enabled=favorite.Enabled=draft.Enabled=false;
            try{
                await Task.Run(()=>WorkAi.Record(ms,false,null));pending=false;
                note.Text="送信を 1 件記録しました。ホームの「活用レポート」に反映します。";note.ForeColor=Teal;
                draft.Modified=false;UpdateCount();if(refresh!=null)refresh();
            }catch{Warn("記録できませんでした。保存先と空き容量を確認してください。");}
            finally{writing=false;record.Enabled=pending;copy.Enabled=favorite.Enabled=draft.Enabled=true;}
        }
    }
}
