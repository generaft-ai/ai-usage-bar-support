using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace UsageSessions {
 // Progress is self-reported. Only a step index and check marks are persisted.
 internal sealed class GuideProgress {
    internal int Step;
    internal readonly bool[] Done=new bool[GuideLesson.All.Length];
    static string FileName {get{return Path.Combine(Feeds.Root,"guide-v1.txt");}}
    internal static GuideProgress Load(){
        var progress=new GuideProgress();
        try{
            var file=new FileInfo(FileName);
            if(!file.Exists || file.Length>128 || (file.Attributes&FileAttributes.ReparsePoint)!=0)return progress;
            var parts=File.ReadAllText(file.FullName).Split('|');
            int index;
            if(parts.Length!=2 || !int.TryParse(parts[0],out index) || index<0 || index>=progress.Done.Length ||
                parts[1].Length!=progress.Done.Length || parts[1].Any(c=>c!='1' && c!='0'))return progress;
            progress.Step=index;
            for(int i=0;i<progress.Done.Length;i++)progress.Done[i]=parts[1][i]=='1';
        }catch{}
        return progress;
    }
    internal bool Save(){
        try{
            var text=Step+"|"+new string(Done.Select(x=>x?'1':'0').ToArray());
            Desk.Write(FileName,Encoding.ASCII.GetBytes(text));return true;
        }catch{return false;}
    }
 }

 // Treat both the matcher and the optional model as untrusted suggestions.
 // Only the explicitly previewed fields may change, even on undo.
 internal sealed class GuideChange {
    internal string Title,Effect,Before,After,NextStep;
    internal bool IsConnection;
    Func<string> current;
    Action<bool> write;
    internal bool Same {get{return Before==After;}}
    internal bool Matches(bool applied){return current()==(applied?After:Before);}
    internal void Commit(bool undo){
        if(Same || !Matches(undo))throw new InvalidOperationException();
        write(undo);
        if(!Matches(!undo))throw new InvalidOperationException();
    }
    static string Yes(bool on){return on?"オン":"オフ";}
    static GuideChange Setting(string title,string effect,Func<DeskConfig,string> read,Action<DeskConfig,DeskConfig> restore,Action<DeskConfig> apply){
        var prior=Desk.Current;
        var proposed=new DeskConfig();
        apply(proposed);
        var change=new GuideChange{Title=title,Effect=effect,Before=read(prior),After=read(proposed),current=()=>read(Desk.Current)};
        change.write=undo=>Desk.Change(d=>{
            if(read(d)!=(undo?change.After:change.Before))throw new InvalidOperationException();
            if(undo)restore(d,prior);else apply(d);
        });
        return change;
    }
    internal static readonly string[] LinkIds={"link-claude","link-grok","link-kimi","link-antigravity","link-sakana","link-muse"};
    internal static GuideChange Create(string id,AutoQuota links,Action onQuota){
        switch(id){
          case "quiet":return Quiet(22,8);
          case "finish":return Setting("作業が終わったら知らせる","通知全体もオンになります。ほかに選んであるお知らせも届きます。",
            d=>"通知 "+Yes(d.Alerts)+"  ／  完了 "+Yes(d.NotifyDone),
            (d,b)=>{d.Alerts=b.Alerts;d.NotifyDone=b.NotifyDone;},d=>{d.Alerts=true;d.NotifyDone=true;});
          case "low":return Low(15);
          case "pin":return Setting("ミニ表示を前に出す","次にミニ表示を開いたとき、ほかの画面より手前に置きます。",
            d=>Yes(d.Pin),(d,b)=>d.Pin=b.Pin,d=>d.Pin=true);
        }
        return Link(id,links,onQuota);
    }
    // Only user-entered digits in a fully matched request can supply values.
    // Model responses carry no numbers, commands, recipients or arbitrary arguments.
    internal static GuideChange Custom(string input){
        if(String.IsNullOrWhiteSpace(input) || input.Length>120)return null;
        string text;
        try{text=input.Normalize(NormalizationForm.FormKC).Replace(" ","").TrimEnd('。','!','?');}catch(ArgumentException){return null;}
        var hours=Regex.Match(text,@"\A(?:毎日|毎晩)?(夜|午後)?([0-9]{1,2})時(?:から|〜|~)(朝|午前)?([0-9]{1,2})時まで(?:は)?(?:通知|お知らせ)?(?:を|は)?(?:休んで|止めて|とめて|オフにして|静かにして|しずかにして|おやすみ|いらない)(?:ください)?\z");
        if(hours.Success){
            int start=int.Parse(hours.Groups[2].Value),end=int.Parse(hours.Groups[4].Value);
            if(hours.Groups[1].Success){
                if(start<1 || start>12)return null;
                start=start==12?(hours.Groups[1].Value=="夜"?0:12):start+12;
            }
            if(hours.Groups[3].Success && end>11)return null;
            if(start<24 && end<24 && start!=end)return Quiet(start,end);
        }
        var percent=Regex.Match(text,@"\A(?:AIの)?(?:残り|残量|のこり)(?:が)?([0-9]{1,2})(?:%|パーセント)(?:以下)?(?:で|になったら|のときに?)(?:教えて|知らせて|通知して|おしえて|お知らせして)(?:ください)?\z");
        if(percent.Success && int.Parse(percent.Groups[1].Value)>0)return Low(int.Parse(percent.Groups[1].Value));
        return null;
    }
    static GuideChange Quiet(int start,int end){
        return Setting("お知らせを休む時間を決める","毎日 "+start+" 時から "+end+" 時まで、このアプリのお知らせを休みます。",
            d=>d.Quiet?d.QuietStart+" 時 〜 "+d.QuietEnd+" 時":"お休みなし",
            (d,b)=>{d.Quiet=b.Quiet;d.QuietStart=b.QuietStart;d.QuietEnd=b.QuietEnd;},
            d=>{d.Quiet=true;d.QuietStart=start;d.QuietEnd=end;});
    }
    static GuideChange Low(int percent){
        return Setting("残り "+percent+"% 以下で知らせる","通知全体もオンになります。この割合は残りが少ないときの色や引き継ぎの目安にも使います。",
            d=>"通知 "+Yes(d.Alerts)+"  ／  残り "+d.Threshold+"% "+Yes(d.NotifyLow),
            (d,b)=>{d.Alerts=b.Alerts;d.NotifyLow=b.NotifyLow;d.Threshold=b.Threshold;},
            d=>{d.Alerts=true;d.NotifyLow=true;d.Threshold=percent;});
    }
    static GuideChange Link(string id,AutoQuota links,Action onQuota){
        int index=Array.IndexOf(LinkIds,id);
        if(index<0 || links==null)return null;
        bool muse=id=="link-muse";
        var source=muse?links.MuseSource:links.All[index];
        var flags=links.Flags();
        var desired=(bool[])flags.Clone();
        if(!muse)desired[index]=true;
        return new GuideChange{
            Title=source.Name+(muse?" 01":"")+" の残りを自動で調べる",IsConnection=true,
            Effect=muse?"01 の残量とリセット日時を"+UsageSchedule.Timing("約 4 分ごと")+"に確認します。未連携なら Muse の「設定 → 一般」を文字認識で読みます。02〜10 の設定は変わりません。":"この PC の連携を使って利用状況を確認します。ログインや許可が必要なら「AI をつなぐ」で進めてください。",
            NextStep=muse?"01 の自動確認をオンにしたよ。初回はホームの「残量」→「全枠」で Muse 列の「＋ ログイン」を押そう。01〜10 の行に 1 つずつ追加できるよ。":null,
            Before=Yes(source.Enabled),After=Yes(true),current=()=>Yes(source.Enabled),
            write=undo=>{
                if(!links.Flags().SequenceEqual(undo?desired:flags))throw new InvalidOperationException();
                links.Set(undo?flags:desired,muse:muse?(bool?)!undo:null);
                if(!undo && onQuota!=null)source.Schedule(true,onQuota);
                if(onQuota!=null)onQuota();
            }
        };
    }
 }

 internal sealed partial class Window {
    internal GuideChange SuggestChange(string id){return GuideChange.Create(id,links,OnQuota);}
    internal void OpenGuide(bool assistant=false,string initial=""){
        if(pages.Any(p=>p.Editor is GettingStarted)){
            Inside.Say(this,"「戻る」でガイドに戻り、「AI に頼む」を選んでください。");return;
        }
        using(var p=new GettingStarted(this,assistant,initial)){
            if(Inside.Show(p,this)!=DialogResult.OK || p.Destination=="")return;
            string action=p.Destination;
            ReturnThen(()=>HomeAction(action));
        }
    }
    void HomeAction(string action){
        switch(action){
          case "active":ResetFilters();state.SelectedIndex=state.Items.IndexOf("作業中");break;
          case "reset":ResetFilters();break;
          case "hide":mask.Checked=true;Remember();break;
          case "alert":if(!mask.Checked){ResetFilters();mode.SelectedIndex=1;filterShown=true;LayoutUi();}break;
          case "mini":Quick();break;
          case "tray":Conceal();break;
        }
    }
    internal bool GuideAction(string action){
        if(quit || IsDisposed || !InPage || !(pages.Peek().Editor is GettingStarted))return false;
        if(mask.Checked && !new[]{"notice","forecast","connect","how","manual","feedback","refresh","hide","reset","active","tray","mini"}.Contains(action)){
            Inside.Say(this,"作業の中身を隠しています。自分だけが見られる場所で、ホームの「内容を隠す」を外してください。");
            return false;
        }
        switch(action){
          case "active":case "reset":case "hide":case "alert":case "mini":case "tray":return true;
          case "connect":Configure();break;
          case "report":case "sample-report":
            using(var f=new UsageReportForm(()=>data,action=="sample-report"))Inside.Show(f,this);
            break;
          case "copilot-web":case "gemini-web":
            WorkChat.ShowFor(this,action=="copilot-web","",OnQuota);break;
          case "forecast":using(var f=new QuotaReport(()=>data))Inside.Show(f,this);break;
          case "invite":StartMember();break;
          case "monthly":LaunchMonthly();break;
          case "receipt":using(var f=new ReceiptSetup())Inside.Show(f,this);break;
          case "edit":Edit();break;
          case "history":ShowHistory();break;
          case "manual":Open(Guide);break;
          case "feedback":Open(Feedback);break;
          case "refresh":RefreshAll();break;
          case "how":Inside.Say(this,"1. ホームで作業をひとつ選びます。\n\n2. 「メモする」で次にやることを書きます。「別の AI に渡す」なら、続きのお願いを書いた下書きができます。\n\n3. 片づけるときは「完了にする」か「ほかの操作」を選びます。元の会話は消えません。","作業を整理する");break;
          case "practice":using(var f=new Studio(()=>data,OnQuota,null,GuideLesson.PracticePrompt,true))Inside.Show(f,this);break;
          case "new":case "notice":case "results":case "search":case "money":case "team":case "files":
            OpenTaskPage(action);break;
        }
        return false;
    }
 }
}
