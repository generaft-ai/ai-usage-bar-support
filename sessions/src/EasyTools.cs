using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
namespace UsageSessions {
 internal sealed class GettingStarted:ShareForm {
    readonly TextBox filter;
    readonly Panel results;
    readonly Label empty;
    readonly List<Button> choices=new List<Button>();
    internal string Destination="";
    internal GettingStarted():base("はじめてガイド",808,514){
        L("何をしたいですか？",24,14,520,40,Heading);
        L("下から選ぶと、その機能が開きます。迷ったら左上の「戻る」で戻れます。",25,55,749,28);
        L("機能を探す",25,92,107,33,Strong);
        filter=Add(new TextBox{MaxLength=48},141,96,485,29,"機能や目的を入力");
        B("全部見る",638,91,143,()=>{filter.Clear();filter.Focus();});
        results=Add(new Panel{AutoScroll=true,BackColor=Paper},18,142,774,334);
        AddOption("connect","最初に AI をつなぐ","使っている AI を選んで「保存して再確認」を押します。","連携 ログイン 残量 接続","link");
        AddOption("new","AI に仕事を頼む","例文から始められます。送る前に内容を確認します。","依頼 共同 タスク 新規 テンプレート","plus");
        AddOption("forecast","あとどのくらい使えるか見る","残りの割合と次の回復予定を AI ごとに確認します。","制限 使用量 予測 Claude Fable","meter");
        AddOption("invite","友だちや仲間を招待する","Gmail の招待、届いたリンクの確認、共有の停止ができます。","メール グループ メンバー 許諾 解除","add");
        AddOption("search","前の会話を見つける","AI の名前がわからなくても、言葉で検索できます。","履歴 指示 プロンプト 横断","search");
        AddOption("results","AI からの回答を読む","このアプリから頼んだ仕事の結果と進み具合を見ます。","実行 続き 結果 保存","receipt");
        AddOption("files","作ったファイルを探す","作業で見つかった文書や画像などを一覧にします。","成果物 PDF Excel","files");
        AddOption("money","料金や契約を調べる","プラン、支払い、更新日を確認して表に保存できます。","CSV Excel 為替 費用 カレンダー","money");
        AddOption("team","みんなの様子を見る","相手が許可した範囲で、利用状況を比べます。","チーム メンバー","team");
        AddOption("monthly","月ごとに利用を比べる","使った日数や会話の数を月ごとに振り返ります。","履歴 料金 使用日数","history");
        AddOption("receipt","領収書を取り込む","支払い記録を集める方法と必要な許可を確認します。","請求 メール Gmail","receipt");
        AddOption("history","共有した内容を見る","許可された送信文や共有ファイルを確認します。","記録 同期 フォルダー","chat");
        AddOption("edit","別の AI を追加する","自動で見つからない AI や残量を自分で登録できます。","手入力 編集","edit");
        AddOption("notice","通知の時間を決める","静かにする時間や通知する内容を選べます。","おやすみ 夜 設定","bell");
        AddOption("alert","気になる作業だけを見る","止まっているかもしれない作業を一覧で確認します。","フリーズ エラー 異常 確認","filter");
        AddOption("how","引き継ぎ・整理の方法","メモ、完了、プロジェクト、やり直しの使い方を見ます。","案内 停止 中止 再開 選択","check");
        AddOption("mini","小さく表示する","作業中に残量だけをコンパクトに見られます。","常に手前 ミニ 通知領域","hide");
        AddOption("tray","タスクバーにしまう","画面を閉じても、パソコン上で自動更新が続きます。","常駐 トレイ 終了 閉じる","hide");
        AddOption("manual","詳しい説明を読む","ブラウザーで使い方と注意事項を開きます。","ヘルプ 公式 GitHub","help");
        AddOption("feedback","感想を送る","任意のフォームをブラウザーで開きます。ログイン不要です。","改善 要望 バグ","chat");
        empty=new Label{Text="見つかりません。「全部見る」を押してみてください。",ForeColor=Muted,TextAlign=ContentAlignment.MiddleCenter};
        empty.SetBounds(0,D(40),D(740),D(64));results.Controls.Add(empty);
        filter.TextChanged+=delegate{FindItems();};
        L("AI を使うと、各サービスの利用枠を消費したり、料金がかかったりすることがあります。",25,480,753,26);
        FindItems();
    }
    void AddOption(string id,string text,string hint,string tags,string icon){
        var button=new PaintedButton{Text=text,ForeColor=Ink,BackColor=PaintKit.Pale,Symbol=icon,Font=Strong,
            AccessibleName=text,AccessibleDescription=hint,Tag=new[]{id,text,hint,tags}};
        var info=new Label{Text=hint,Font=Small,ForeColor=Muted,TextAlign=ContentAlignment.MiddleLeft,Cursor=Cursors.Hand};
        button.Click+=delegate{Destination=id;DialogResult=DialogResult.OK;};
        info.Click+=delegate{button.PerformClick();};
        choices.Add(button);results.Controls.Add(button);results.Controls.Add(info);
    }
    void FindItems(){
        results.SuspendLayout();results.AutoScrollPosition=Point.Empty;
        int n=0;
        for(int i=0;i<choices.Count;i++){
            var b=choices[i];var note=results.Controls[i*2+1];
            bool hit=String.Join(" ",(string[])b.Tag).IndexOf(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
            b.Visible=note.Visible=hit;
            if(hit){
                b.SetBounds(D(5),D(n*54+3),D(265),D(46));
                note.SetBounds(D(287),D(n*54+4),D(454),D(44));n++;
            }
        }
        empty.Visible=n==0;results.AutoScrollMinSize=new Size(0,D(n*54));results.ResumeLayout(true);
    }
 }
 internal sealed class MoreTaskActions:ShareForm {
    internal string Choice="";
    internal string ProjectName="";
    internal MoreTaskActions(List<Row> rows):base("ほかの操作",772,490) {
        L(rows.Count.ToString("N0")+" 件の作業を選んでいます",23,13,720,40,Heading);
        L("このアプリでの表示を整理する",24,62,715,26,Strong);
        var field=Add(new TextBox{MaxLength=50},25,107,459,30,"プロジェクト名を入力");
        if(rows.Count==1)field.Text=Desk.Project(rows[0]);
        B("プロジェクト名を保存",499,101,247,()=>{ProjectName=field.Text.Trim();Pick("project");},true);
        L("例　自由研究、営業、アプリ開発。空欄で保存するとグループから外れます。",25,139,719,25);
        B("中止した作業を片づける",25,181,224,()=>Pick("cancel"));
        B("自動の状態に戻す",261,181,229,()=>Pick("undo"));
        B("選んだ作業だけを表示",502,181,244,()=>Pick("selected"));
        L("「片づける」は表示を完了にします。AI の動作は止まりません。",25,222,722,27);
        L("",25,264,720,1).BackColor=Line;
        L("このアプリから送った仕事を操作する",24,278,719,29,Strong);
        B("実行を止める",25,327,219,()=>Pick("stop"));
        B("確認してやり直す",260,327,229,()=>Pick("retry"));
        B("回答を確認する",502,327,244,()=>Pick("results"));
        L("ほかのアプリから始めた作業は、もとのアプリで止めてください。",25,376,722,26);
        CancelButton=B("戻る",591,430,154,Close);
    }
    void Pick(string v){Choice=v;DialogResult=DialogResult.OK;}
 }
 internal sealed partial class Window {
    void OpenGuide(){
        string target;
        using(var p=new GettingStarted()){
            if(Inside.Show(p,this)!=DialogResult.OK)return;
            target=p.Destination;
        }
        if(target=="how"){
            Inside.Say(this,"1. ホームで作業を選びます。複数選ぶときは Ctrl を押しながらクリックします。\n\n2. 下の「メモする」で続きを書けます。「別の AI に渡す」を押すと、引き継ぎの下書きができます。\n\n3. 整理するには「完了にする」か「ほかの操作」を押します。元の会話は消えません。","作業を整理する");return;
        }
        if(target=="alert" && !mask.Checked){ResetFilters();mode.SelectedIndex=1;filterShown=true;LayoutUi();return;}
        if(target!="")GoTo(target);
    }
    void ChooseAction(){
        var selected=SelectedTasks();if(selected.Count==0)return;
        using(var p=new MoreTaskActions(selected)){
            if(Inside.Show(p,this)!=DialogResult.OK)return;
            if(!new HashSet<string>(selected.Select(r=>r.Key)).SetEquals(SelectedTasks().Select(r=>r.Key))){
                Warn("更新で選択が変わりました。一覧から作業を選び直してください。");return;
            }
            switch(p.Choice){
              case "project":EditTasks("project",p.ProjectName);break;
              case "undo":case "cancel":EditTasks(p.Choice);break;
              case "stop":StopTasks();break;
              case "retry":ResumeTasks();break;
              case "selected":filterShown=true;mode.SelectedIndex=4;LayoutUi();break;
              case "results":Navigate("results");break;
            }
        }
    }
 }
}
