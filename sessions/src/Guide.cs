using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions {
 internal sealed partial class GettingStarted {
    readonly Window shell;
    readonly GuideProgress progress=GuideProgress.Load();
    readonly Button[] tabs=new Button[3],lessons=new Button[GuideLesson.All.Length];
    readonly Panel[] pages=new Panel[3];
    Label summary,number,mission,hint,check,saveInfo;
    Button open,complete,later;
    Panel bar,results;
    TextBox filter,request;
    Label empty,response,description,change;
    Button apply,undo,ask,alternate;
    ComboBox provider;
    CheckBox local;
    GuideChange proposed,previous;
    string action="";
    volatile int generation;
    internal GettingStarted(Window parent,bool assistant=false,string initial=""):base("はじめてガイド",840,504){
        shell=parent;
        var labels=new[]{"順番にやってみる","AI に頼む","機能を探す"};
        var icons=new[]{"check","help","search"};
        for(int i=0;i<3;i++){
            int tab=i;
            var b=tabs[i]=B(labels[i],21+i*187,13,178,()=>ShowTab(tab));
            ((PaintedButton)b).Symbol=icons[i];b.Font=Strong;b.Height=D(39);
        }
        summary=L("",596,13,220,39,Strong);summary.TextAlign=ContentAlignment.MiddleRight;
        summary.ForeColor=Teal;
        Add(new Panel{BackColor=Line},22,61,794,1);
        pages[0]=BuildPage(BuildCourse);
        pages[1]=BuildPage(BuildAssistant);
        pages[2]=BuildPage(BuildDirectory);
        DrawStep();
        ShowTab(assistant?1:0);
        if(assistant && initial!=""){request.Text=initial;Resolve();}
        FormClosing+=delegate{generation++;};
    }
    Panel BuildPage(Action build){
        int n=Controls.Count;
        build();
        var controls=Controls.Cast<Control>().Skip(n).ToArray();
        var panel=Add(new DeskPanel{Visible=false,BackColor=Paper},0,64,840,440);
        foreach(var c in controls){c.Top-=D(64);panel.Controls.Add(c);}
        return panel;
    }
    void ShowTab(int index){
        generation++;
        if(ask.Tag!=null)Blank();
        if(index==1 && proposed!=null && !proposed.Matches(false))Blank();
        Busy(false);
        SuspendLayout();
        for(int i=0;i<tabs.Length;i++){
            bool on=i==index;
            tabs[i].BackColor=on?Teal:Paper;tabs[i].ForeColor=on?Paper:Teal;
            tabs[i].FlatAppearance.BorderColor=on?Teal:Line;
            tabs[i].AccessibleDescription=on?"選択中":"";
            pages[i].Visible=on;
        }
        ResumeLayout(true);
        if(index==1){if(Visible)request.Focus();else ActiveControl=pages[1];}
        else if(index==2)filter.Focus();
    }
    void BuildCourse(){
        for(int i=0;i<lessons.Length;i++){
            int step=i;
            var b=lessons[i]=B("",21,77+i*40,253,()=>MoveTo(step));
            b.Height=D(35);b.Font=Small;
            b.AccessibleName=(step+1)+"  "+GuideLesson.All[step].Title;
        }
        number=L("",304,77,206,30,Strong);number.ForeColor=Teal;
        var track=Add(new Panel{BackColor=PaintKit.Soft},545,89,265,8);
        bar=new Panel{BackColor=Teal,Height=track.Height};track.Controls.Add(bar);
        mission=L("",303,114,510,45,Heading);
        hint=L("",305,163,507,74,Font);hint.ForeColor=Ink;
        open=B("",305,247,245,LaunchLesson,true);open.Font=Strong;open.Height=D(43);
        var assistant=B("わからない？  AI に頼む",561,247,251,LessonHelp);
        assistant.Height=D(43);((PaintedButton)assistant).Symbol="help";
        L("記録がなくても「見本」で試せるよ →",305,309,296,30,Strong).ForeColor=Teal;
        B("活用レポートを見る",612,303,200,()=>Launch("report"));
        check=L("",305,341,509,50,Font);
        complete=B("",305,403,245,Complete,true);
        later=B("あとでやる",561,403,119,()=>MoveTo((progress.Step+1)%lessons.Length));
        B("最初の手順へ",690,403,122,()=>MoveTo(0));
        saveInfo=L("「できた！」は自分でつける印です。後から続きを開けます。",305,449,510,34);
    }
    void MoveTo(int step){
        progress.Step=step;
        bool saved=progress.Save();
        DrawStep();
        saveInfo.Text=!saved?"進み具合を保存できませんでした。今回はこのまま続けられます。":
            progress.Done.All(x=>x)?"ぜんぶできました！ 何度でも練習できます。":"ここまでの進み具合をこのパソコンに保存しました。";
    }
    void Complete(){
        int i=progress.Step;
        progress.Done[i]=!progress.Done[i];
        if(progress.Done[i])for(int n=1;n<lessons.Length;n++){
            int next=(i+n)%lessons.Length;
            if(!progress.Done[next]){i=next;break;}
        }
        MoveTo(i);
    }
    void DrawStep(){
        int done=progress.Done.Count(x=>x),i=progress.Step;
        summary.Text=done==lessons.Length?"すべてできました！":done+" / "+lessons.Length+"  できた";
        number.Text="ステップ "+(i+1)+"  /  "+lessons.Length;
        bar.Width=bar.Parent.Width*done/lessons.Length;
        for(int j=0;j<lessons.Length;j++){
            var b=lessons[j];
            b.Text=(progress.Done[j]?"✓  ":(j+1).ToString("00")+"  ")+GuideLesson.All[j].Title;
            b.ForeColor=j==i?Teal:progress.Done[j]?Color.FromArgb(14,111,91):Ink;
            b.BackColor=j==i?PaintKit.Soft:PaintKit.Pale;
            b.FlatAppearance.BorderColor=j==i?Teal:b.BackColor;
            b.AccessibleDescription=(progress.Done[j]?"できた  ":"")+(j==i?"選択中":"");
        }
        var item=GuideLesson.All[i];
        mission.Text=item.Title;hint.Text=item.Hint;open.Text=item.Button;
        check.Text=item.Check;
        complete.Text=progress.Done[i]?"できた印をはずす":done==lessons.Length-1?"できた！":"できた！  次へ";
        later.Enabled=done!=lessons.Length;
    }
    void LaunchLesson(){Launch(GuideLesson.All[progress.Step].Action);}
    void Launch(string id){
        if(shell==null || IsDisposed)return;
        try{
            if(shell.GuideAction(id)){Destination=id;DialogResult=DialogResult.OK;}
        }catch{Warn("画面を開けませんでした。入力や設定を確かめて、もう一度試してください。");}
    }
    internal void AskHere(){ShowTab(1);}
    void LessonHelp(){
        var item=GuideLesson.All[progress.Step];
        ShowTab(1);
        if(request.TextLength>0 && !Confirm("前に入力したお願いを、この手順の例に入れ替えますか？"))return;
        request.Clear();
        if(item.Action=="notice"){Example("夜は静かにして","quiet");return;}
        if(item.Action=="connect"){
            ClearOffer("どの AI を使いたい？","上の「自動で調べる AI」で選び「設定を見る」を押そう。リストにない AI は、下の「AI をつなぐ」で確認しよう。");
            alternate.Text="AI をつなぐ";alternate.Tag="connect";
            provider.Focus();return;
        }
        Offer(item.Action,false);
    }

    void BuildAssistant(){
        L("このアプリに、何をしてほしい？",23,72,604,39,Heading);
        L("短い言葉でひとつだけ書くか、下の例を押してね。名前やパスワードは書かないでね。",24,112,790,27);
        request=Add(new TextBox{MaxLength=120,Font=new Font(Font.FontFamily,12)},25,149,612,34,"このアプリにしてほしいこと");
        ask=B("AI に頼む",650,143,164,Resolve,true);ask.Height=D(41);ask.Font=Strong;
        var examples=new[]{"夜は静かにして","終わったら教えて","残りが少ないときに通知","作業中だけ見せて","ミニ表示を手前に"};
        var ids=new[]{"quiet","finish","low","active","pin"};
        int[] edges={24,170,319,512,665,826};
        for(int i=0;i<examples.Length;i++){
            int j=i;var b=B(examples[i],edges[i],194,edges[i+1]-edges[i]-10,()=>Example(examples[j],ids[j]));
            b.Font=Small;b.BackColor=PaintKit.Soft;b.FlatAppearance.BorderColor=PaintKit.Soft;
        }
        L("自動で調べる AI",25,241,129,32,Strong);
        provider=Combo("残りを自動で調べる AI",158,244,176);
        provider.Items.AddRange(new object[]{"Claude Code","Grok","Kimi","Antigravity","Sakana","Muse"});
        provider.SelectedIndex=0;
        B("設定を見る",346,240,124,()=>Example(provider.Text+" をつないで",GuideChange.LinkIds[provider.SelectedIndex]));
        local=Add(new CheckBox{Text="迷ったら、この PC の AI も使う",Checked=true,Font=Small},490,240,323,34);
        Add(new Panel{BackColor=Line},25,287,788,1);
        response=L("",25,296,787,30,Strong);response.ForeColor=Teal;
        description=L("",25,326,787,47,Font);description.ForeColor=Ink;
        change=L("",25,373,787,27,Strong);
        apply=B("設定する",25,407,234,Execute,true);
        alternate=B("機能を探す",270,407,193,()=>{
            if(alternate.Tag is string){
                Launch((string)alternate.Tag);
                if(!IsDisposed && proposed!=null && !proposed.Matches(false))Blank();
            }else ShowTab(2);
        });
        undo=B("直前の設定を元に戻す",576,407,238,Undo);undo.Enabled=false;
        L("この欄の言葉はアプリに保存しません。AI を使うときはこの PC の Ollama にだけ渡します。",25,451,790,36);
        request.TextChanged+=delegate{generation++;Busy(false);Blank();};
        request.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Resolve();}};
        local.CheckedChanged+=delegate{generation++;Busy(false);Blank();};
        provider.SelectedIndexChanged+=delegate{if(proposed!=null && proposed.IsConnection){request.Clear();Blank();}};
        Blank();
    }
    void Blank(){ClearOffer("候補はここに出るよ","「夜9時から朝7時まで静かにして」「残り20%で教えて」のように数字も使えるよ。");}
    void ClearOffer(string title,string details){
        proposed=null;action="";response.Text=title;description.Text=details;change.Text="";
        apply.Text="設定する";apply.Enabled=false;alternate.Tag=null;alternate.Text="機能を探す";
    }
    void Busy(bool waiting){
        ask.Text=waiting?"やめる":"AI に頼む";
        ask.Tag=waiting?(object)true:null;
        undo.Enabled=!waiting && previous!=null;
    }
    void Example(string text,string id){
        generation++;Busy(false);request.Text=text;Offer(id,false);
    }
    async void Resolve(){
        if(ask.Tag!=null){generation++;Busy(false);Blank();return;}
        string text=request.Text.Trim();
        if(text.Length==0){ClearOffer("例を押してみよう","「夜9時から朝7時まで静かにして」など、やりたいことをひとつ書いてね。");return;}
        if(Route.Guard(text)!=""){ClearOffer("このままでは使えません","個人情報や秘密の言葉は書かずに、やりたいことだけを書いてね。");return;}
        var custom=GuideChange.Custom(text);
        if(custom!=null){Offer("custom",false,custom);return;}
        string id=GuideIntent.Resolve(text);
        if(id!="" || !local.Checked){Offer(id,false);return;}
        int ticket=++generation;
        Busy(true);
        ClearOffer("この PC の AI が考えています…","「やめる」を押すと中止できます。設定はまだ変わりません。");
        try{id=await Task.Run(()=>GuideLocalAI.Suggest(text,()=>ticket!=generation));}catch{id="";}
        if(IsDisposed || Disposing || generation!=ticket)return;
        Busy(false);Offer(id,true);
    }
    void Offer(string id,bool fromAI,GuideChange custom=null){
        ClearOffer("うまく選べませんでした","例を押すか、短く言いかえてね。");
        if(String.IsNullOrEmpty(id)){if(fromAI)description.Text+=" AI が準備中なら、少し待ってもう一度試してね。";return;}
        string prefix=fromAI?"AI の候補  ・  ":"";
        proposed=custom??shell.SuggestChange(id);
        if(proposed!=null){
            response.Text=prefix+proposed.Title;
            description.Text=proposed.Effect;
            change.Text=proposed.Same?"今はこの設定だよ　"+proposed.After:"今　"+proposed.Before+"　　→　　"+proposed.After;
            apply.Text=proposed.Same?"すでに設定済み":"この設定にする";
            apply.Enabled=!proposed.Same;
            alternate.Tag=proposed.IsConnection?"connect":"notice";
            alternate.Text=proposed.IsConnection?"AI をつなぐ":"通知と表示を開く";
            return;
        }
        var entry=choices.Select(b=>(string[])b.Tag).FirstOrDefault(a=>a[0]==id);
        if(id=="practice")entry=new[]{id,"質問を作ってみよう","例文を入れます。練習なので質問は送信されません。"};
        if(id=="active")entry=new[]{id,"作業中だけを表示する","今の検索や絞り込みを解除して、作業中の行だけを見せます。"};
        if(id=="reset")entry=new[]{id,"すべての作業を表示する","検索や絞り込みを解除します。作業の記録は消えません。"};
        if(id=="refresh")entry=new[]{id,"作業一覧を読み直す","今の作業状況をもう一度確認します。"};
        if(id=="hide")entry=new[]{id,"ホームの内容を隠す","会話名やメンバーを隠します。共有は止まりません。ホームで元に戻せます。"};
        if(entry==null)return;
        response.Text=prefix+entry[1];description.Text=entry[2];
        action=id;
        apply.Text=id=="refresh"?"更新する":id=="active" || id=="reset" || id=="alert"?"一覧を変える":id=="hide"?"内容を隠す":id=="tray"?"タスクバーにしまう":id=="manual" || id=="feedback"?"ブラウザーで開く":"この画面を開く";
        apply.Enabled=true;
        if(id=="new" || id=="invite" || id=="history")change.Text="開くだけで送信や共有は始まりません。";
    }
    void Execute(){
        if(proposed==null){
            if(action=="refresh"){Launch(action);ClearOffer("作業一覧を更新中です","ホームで新しい作業を確認できます。");}
            else if(action!="")Launch(action);
            return;
        }
        var next=proposed;
        try{
            next.Commit(false);previous=next;undo.Enabled=true;
            response.Text="設定しました  ・  "+next.Title;
            description.Text=next.NextStep??(next.IsConnection?"自動確認をオンにしました。残りが出ないときは「AI をつなぐ」でログインを確かめよう。":"今の設定　"+next.After+"　　この画面を閉じるまでは元に戻せます。");
            change.Text="";apply.Enabled=false;apply.Text="設定済み";proposed=null;
        }catch{ClearOffer("設定を確認してください","保存できないか、設定が変わりました。もう一度、候補を選び直してください。");}
    }
    void Undo(){
        if(previous==null)return;
        try{
            previous.Commit(true);ClearOffer("元に戻しました",previous.Title+"　／　"+previous.Before);
            previous=null;undo.Enabled=false;
        }catch{ClearOffer("元に戻せませんでした","今の設定を確かめてください。あとから変更した設定は上書きしません。");}
    }
 }
}
