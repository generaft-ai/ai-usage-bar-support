using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions {
 internal sealed class Corner:ShareForm {
    readonly Func<Snapshot> read;
    readonly Action<string> go;
    readonly Label[] names=new Label[Feeds.QuotaSources.Length], amounts=new Label[Feeds.QuotaSources.Length], time=new Label[Feeds.QuotaSources.Length];
    readonly Panel[] tracks=new Panel[Feeds.QuotaSources.Length], bars=new Panel[Feeds.QuotaSources.Length];
    readonly Timer timer=new Timer{Interval=4000};
    readonly Label counts,cost;
    readonly bool hidden;
    readonly Watch watch;
    DateTime due;
    internal Corner(Func<Snapshot> data,Action<string> navigate,bool masked,Watch alerts=null):base("AI Usage Bar Sessions  ・  ミニ表示",426,520){
        read=data;go=navigate;hidden=masked;watch=alerts;TopMost=Desk.Current.Pin;
        StartPosition=FormStartPosition.Manual;
        var wa=Screen.FromPoint(Cursor.Position).WorkingArea;
        Location=new Point(wa.Right-Width-D(12),wa.Bottom-Height-D(12));
        L("AI Usage Bar",18,10,215,36,Heading);
        var pin=Add(new CheckBox{Text="常に手前",Checked=TopMost},298,14,110,30);
        pin.CheckedChanged+=delegate{TopMost=pin.Checked;try{Desk.Change(s=>s.Pin=TopMost);}catch{Warn("最前面の設定を保存できませんでした。");}};
        L("利用枠の最小残量　／　枯渇の目安、Muse はリセット予定",19,49,395,24);
        for(int i=0;i<Feeds.QuotaSources.Length;i++){
            int y=78+i*(321-78)/Feeds.QuotaSources.Length;
            names[i]=L(Feeds.QuotaSources[i],19,y,116,30,Strong);
            tracks[i]=Add(new Panel{BackColor=Line},135,y+12,80,8);
            bars[i]=new Panel{BackColor=Teal,Height=D(8)};
            tracks[i].Controls.Add(bars[i]);
            amounts[i]=L("—",217,y,58,30,Strong);amounts[i].TextAlign=ContentAlignment.MiddleRight;
            time[i]=L("",284,y,135,30);
        }
        counts=L("",18,321,396,55,Strong);
        cost=L("",18,384,392,53);
        if(masked)cost.Text="内容を隠しています";

        B("全画面",18,457,87,()=>Open("main"));
        B("要確認",112,457,86,()=>Open("alert"));
        B("作業ツール",205,457,100,()=>Open("board"));
        B("新規依頼",312,457,96,()=>Open("new"),true);
        RefreshRows();timer.Tick+=delegate{RefreshRows();};timer.Start();
        KeyPreview=true;KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)Close();};
    }
    void Open(string dest){Close();go(dest);}
    void RefreshRows(){
        var s=read();
        if(!hidden && due<=DateTime.Now){due=DateTime.Now.AddMinutes(1);string paid,forecast;FinancePlus.Summary(out paid,out forecast);cost.Text="今月の支払済み　"+paid+"\n翌月の目安　　　"+forecast;}
        var now=DateTime.UtcNow;
        var quotas=TeamGrid.DisplayMeters(s.Quotas.Where(x=>x.Fresh(now)));
        for(int i=0;i<Feeds.QuotaSources.Length;i++){
            var q=quotas.Where(x=>x.Provider==Feeds.QuotaSources[i]).OrderBy(x=>x.Remaining).FirstOrDefault();
            bars[i].Width=q==null?0:(int)Math.Round(tracks[i].Width*q.Remaining/100.0);
            bars[i].BackColor=q!=null && q.Remaining<=Desk.Current.Threshold?Color.FromArgb(190,54,44):q!=null && (q.Remaining<=35 || watch!=null && watch.Risks.Contains(q.Provider))?Color.FromArgb(202,135,23):Teal;
            amounts[i].Text=q==null?"—":q.Percent;
            names[i].Text=Feeds.QuotaSources[i];
            if(q!=null && q.LocalMeter){
                string stamp=TeamGrid.ResetStamp(q);
                string previous=TeamGrid.PreviousMuse(q)?"前回値  ":"";
                string full=previous+"リセット "+stamp;
                // Move the previous-value warning next to the percentage rather than
                // showing a bare date that could be mistaken for the time of the reading.
                string text=full;
                if(TextRenderer.MeasureText(text,time[i].Font).Width>time[i].Width){
                    if(previous!="")names[i].Text="Muse（前回値）";
                    text="リセット "+stamp;
                    if(TextRenderer.MeasureText(text,time[i].Font).Width>time[i].Width)text="次回 "+stamp;
                }
                time[i].Text=text;
                time[i].AccessibleName="Muse "+full;
            }
            else{
                time[i].AccessibleName=null;
                time[i].Text=q==null?"取得待ち":Desk.Estimate(q);
            }
        }
        counts.Text="作業中 "+s.Rows.Count(r=>r.State=="作業中")+"　要確認 "+s.Rows.Count(r=>r.State=="要確認")+"　完了 "+s.Rows.Count(r=>r.State=="完了")+
            "\n承認・入力待ち "+s.Rows.Count(Watch.NeedsInput)+"　異常候補 "+(watch==null?"—":watch.Anomalies.Count.ToString());
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
 }
 internal sealed class NoticePrefs:ShareForm {
    internal NoticePrefs():base("通知とミニ表示",530,527){
        var c=Desk.Current;
        L("通知とミニ表示",20,12,400,37,Heading);
        var on=Add(new CheckBox{Checked=c.Alerts,Text="Windows 通知を有効にする"},22,64,480,29);
        L("残量のしきい値（%）",22,109,185,28);var low=N(206,109,1,99,c.Threshold);
        L("更新停止の目安（分）",22,150,185,28);var wait=N(206,150,5,300,c.Stall);
        var quiet=Add(new CheckBox{Checked=c.Quiet,Text="おやすみ時間"},22,194,160,30);
        var start=N(206,194,0,23,c.QuietStart);L("時 ～",284,191,50,30);var end=N(334,194,0,23,c.QuietEnd);L("時",413,191,50,30);
        var mini=Add(new CheckBox{Checked=c.MiniClick,Text="トレイの左クリックでミニ表示を開く（オフで従来の一覧）"},22,238,493,30);
        var inputs=Add(new CheckBox{Checked=c.NotifyApproval,Text="承認・入力待ち"},22,281,207,28);
        var errors=Add(new CheckBox{Checked=c.NotifyCheck,Text="要確認・中断"},255,281,248,28);
        var completed=Add(new CheckBox{Checked=c.NotifyDone,Text="応答終了"},22,313,207,28);
        var stalls=Add(new CheckBox{Checked=c.NotifyStall,Text="更新停止の可能性"},255,313,248,28);
        var limited=Add(new CheckBox{Checked=c.NotifyLow,Text="残量のしきい値以下"},22,345,222,28);
        var soon=Add(new CheckBox{Checked=c.NotifySoon,Text="約1時間以内に枯渇の見込み"},255,345,264,28);
        L("通知に作業名や本文は載せません。同じ開始・終了時刻は終日オフです。\nPC の現地時刻と Windows の通知設定を使用します。",21,393,488,54);
        B("キャンセル",258,464,118,Close);
        B("保存",385,464,120,delegate{
            try{Desk.Change(d=>{d.Alerts=on.Checked;d.Threshold=(int)low.Value;d.Stall=(int)wait.Value;d.Quiet=quiet.Checked;
                d.NotifyApproval=inputs.Checked;d.NotifyCheck=errors.Checked;d.NotifyDone=completed.Checked;
                d.NotifyStall=stalls.Checked;d.NotifyLow=limited.Checked;d.NotifySoon=soon.Checked;
                d.QuietStart=(int)start.Value;d.QuietEnd=(int)end.Value;d.MiniClick=mini.Checked;});Close();}
            catch{Warn("設定を保存できません。");}
        },true);
    }
    NumericUpDown N(int x,int y,int min,int max,int val){return Add(new NumericUpDown{Minimum=min,Maximum=max,Value=val},x,y,72,30);}
 }

 // One live grid is the source of selection for both session details and task actions.
 internal sealed partial class Window {
    readonly ComboBox mode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="タスクの絞り込み"};
    readonly Label toolbarTitle=new Label{Text="作業ツール",TextAlign=ContentAlignment.MiddleLeft};
    readonly Label selectedCount=new Label{TextAlign=ContentAlignment.MiddleLeft};
    readonly HashSet<string> focusKeys=new HashSet<string>();
    Button markDone,makeMemo,handOver;
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,string value);
    void Warn(string text){Inside.Say(this,text,"タスク管理",MessageBoxButtons.OK,MessageBoxIcon.Information);}
    bool Confirm(string text){return Inside.Say(this,text,"タスク管理",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
    Button ToolButton(string name,Action run,bool primary=false){
        var b=Btn(name,primary?teal:Color.White,primary?Color.White:teal,run);
        b.AccessibleName=name;b.FlatAppearance.BorderSize=1;b.FlatAppearance.BorderColor=primary?teal:line;
        if(primary)b.EnabledChanged+=delegate{b.BackColor=b.Enabled?teal:line;};
        return b;
    }
    void SetupTasks(){
        toolbarTitle.Font=selectedCount.Font=bold;
        toolbarTitle.ForeColor=ink;selectedCount.ForeColor=teal;
        mode.Items.AddRange(new[]{"すべてのタスク","要確認・異常候補","自分の共同依頼","プロジェクトあり","選択したタスク","承認・入力待ち","引き継ぎ候補","進捗メモあり","異常候補のみ"});
        mode.SelectedIndex=0;
        mode.SelectedIndexChanged+=delegate{
            if(updating)return;
            if(mode.SelectedIndex==4){
                focusKeys.Clear();foreach(var r in SelectedTasks())focusKeys.Add(r.Key);
            }
            Filter();
        };
        Controls.AddRange(new Control[]{toolbarTitle,selectedCount,mode});
        markDone=ToolButton("完了にする",()=>EditTasks("done"));
        makeMemo=ToolButton("メモする",()=>Navigate("memo"));
        handOver=ToolButton("別の AI に渡す",()=>Navigate("handoff"),true);
        tips.SetToolTip(markDone,"この PC の表示を完了にします。新しい履歴があれば自動で戻ります。");
        tips.SetToolTip(handOver,"選んだ会話とメモをもとに、別の AI に送る下書きを作ります。");
        grid.SelectionChanged+=delegate{if(!updating)UpdateActions();};
        UpdateActions();
    }
    void UpdateActions(){
        if(markDone==null || handOver==null)return;
        bool unlocked=!mask.Checked;
        mode.Enabled=unlocked;
        int count=grid.Rows.GetRowCount(DataGridViewElementStates.Selected);
        selectedCount.Text=count==0?"行を選んでください":count.ToString("N0")+" 件を選択";
        if(detail!=null){detail.Enabled=unlocked && count==1;more.Enabled=unlocked && count!=0;}
        markDone.Enabled=unlocked && count>0;
        makeMemo.Enabled=handOver.Enabled=unlocked && count==1;
    }
    void ResetFilters(){
        updating=true;
        try{
            provider.SelectedIndex=state.SelectedIndex=scope.SelectedIndex=mode.SelectedIndex=0;
            SetListOrder(UpdatedColumn,true);
            children.Checked=true;query.Clear();focusKeys.Clear();
            if(team.Page!=0){team.Page=0;team.Rebuild();}
        }finally{updating=false;}
        Filter();
        if(grid.RowCount>0)grid.FirstDisplayedScrollingRowIndex=0;
    }
    bool TaskMatch(Row r,int filter){
        switch(filter){
            case 1:return watch.Problems.ContainsKey(r.Key);
            case 2:return r.Id.StartsWith("run:");
            case 3:return !String.IsNullOrEmpty(Desk.Project(r));
            case 4:return focusKeys.Contains(r.Key);
            case 5:return Watch.NeedsInput(r);
            case 6:return watch.Risks.Contains(r.Provider) && r.State!="完了" && r.State!="不明";
            case 7:return Desk.Current.Notes.ContainsKey(r.Key);
            case 8:return watch.Anomalies.Contains(r.Key);
            default:return true;
        }
    }
    string Attention(Row r){
        if(mask.Checked)return "—";
        string issue;watch.Problems.TryGetValue(r.Key,out issue);
        bool memo=Desk.Current.Notes.ContainsKey(r.Key);
        if(String.IsNullOrEmpty(issue))return memo?"メモあり":"—";
        return (memo?"メモ有 ・ ":"")+issue;
    }
    void PlaceButtons(Button[] buttons,int[] sizes,int start,int right,int y,int height,int gap,Font font){
        int usable=right-start-gap*(buttons.Length-1), total=sizes.Sum(),step=0;
        for(int i=0;i<buttons.Length;i++){
            var b=buttons[i];b.Font=font;
            int l=usable*step/total;step+=sizes[i];
            Place(b,start+l+i*gap,y,usable*step/total-l,height);
        }
    }
    void EditTasks(string modeName,string name=""){
        if(mask.Checked)return;
        var a=SelectedTasks();if(a.Count==0){Warn("タスクを選択してください。");return;}
        bool tagging=modeName=="project";
        if(!tagging && modeName!="undo" && a.Any(r=>r.State=="作業中" || data.Live.Contains(r.Key) || r.Id.StartsWith("run:")&&r.State=="待機")){
            Warn("実行中のタスクを含んでいます。実行停止または終了を確認してください。");return;
        }
        if(!Confirm(a.Count+" 件の"+(tagging?(name==""?"プロジェクトを解除":"プロジェクトを「"+name+"」に変更"):modeName=="undo"?"表示を自動に変更":modeName=="cancel"?"表示を完了（本人が中止）に変更":"表示を完了に変更")+"しますか？\n元の会話は変更しません。"))return;
        try{
            Desk.Change(c=>Desk.MarkRows(c,a,tagging?null:modeName=="undo"?"":"完了",tagging?name:null,modeName=="cancel"?"終了（中止）":"完了として整理"));
            Scan();
        }catch{Warn("変更を保存できませんでした。");}
    }
    void StopTasks(){
        if(mask.Checked)return;
        var keys=new HashSet<string>(SelectedTasks().Select(r=>r.Key));
        var targets=Dispatch.Items().Where(x=>keys.Contains(x.Key)&&(x.State=="作業中" || x.State=="待機")).ToArray();
        if(targets.Length!=keys.Count || keys.Count==0){Warn("このアプリで実行中・待機中の共同依頼だけを選択してください。");return;}
        if(Confirm(targets.Length+" 件のローカル実行を停止しますか？ 既に送信した依頼は相手側で続く場合があります。"))Dispatch.Stop(targets.Select(x=>x.Id));
    }
    void ResumeTasks(){
        if(mask.Checked)return;
        var keys=new HashSet<string>(SelectedTasks().Select(r=>r.Key));
        var a=Dispatch.Items().Where(x=>keys.Contains(x.Key)&&(x.State=="中断" || x.State=="要確認")).ToList();
        if(a.Count==0 || a.Count!=keys.Count || a.Count>12){Warn("共同依頼のうち、中断・要確認のものを1～12件選択してください。外部のタスクは「別の AI に渡す」から続けられます。");return;}
        var group=a.Select(x=>x.Batch).Distinct().ToDictionary(x=>x,x=>Guid.NewGuid().ToString("N"));
        try{Studio.Review(this,a.Select(x=>Dispatch.Prepare(x.Provider,x.Role,x.Project,x.Input,group[x.Batch])).ToList(),OnQuota,true);}catch{Warn("依頼の内容と送信先を確認してください。");}
    }

 }
 internal sealed class QuotaReport:ShareForm {
    readonly Func<Snapshot> read;
    readonly DataGridView meters;
    readonly Timer timer=new Timer{Interval=5000};
    internal QuotaReport(Func<Snapshot> source):base("利用枠の見通し",1030,594){
        read=source;
        L("すべての利用枠",20,10,290,38,Heading);
        L("15分以上で3回以上の観測から予測します。手入力や更新時刻が不明の画面値などを除きます。",20,52,989,29);
        meters=Table("残量と予測",20,90,990,423,new[]{"AI","利用枠","残量","枯渇の目安","リセット・更新予定","観測"},new[]{140,0,97,172,141,141});
        meters.ShowCellToolTips=true;
        CancelButton=B("閉じる",874,534,136,Close);
        LoadRows();timer.Tick+=delegate{if(Enabled)LoadRows();};timer.Start();
    }
    void LoadRows(){
        int top=meters.FirstDisplayedScrollingRowIndex;
        var s=read();meters.Rows.Clear();
        foreach(var p in s.QuotaProviders){
            var qs=TeamGrid.DisplayMeters(s.Quotas.Where(q=>q.Provider==p && q.Fresh(DateTime.UtcNow)));
            if(qs.Count==0)meters.Rows.Add(p,"連携待ち","—","—","—","—");
            foreach(var q in qs){
                string scope=TeamGrid.ReportScope(q);
                if(q.LocalMeter)scope=(TeamGrid.PreviousMuse(q)?"前回 ":"")+scope+"  "+TeamGrid.TokenBalance(q);
                string reset=q.LocalMeter || q.GrokResetClock!="" || q.ResetUtc!=DateTime.MinValue ||
                    TeamGrid.MissingOfficialReset(q)?TeamGrid.ResetStamp(q):"—";
                int n=meters.Rows.Add(p,scope,q.DisplayPercent(false),Desk.Estimate(q),reset,q.Utc.ToLocalTime().ToString("M/d HH:mm"));
                meters.Rows[n].Cells[1].ToolTipText=q.Info;
            }
            if(p=="Claude Code" && s.ShowDuet){
                var d=s.Duet;
                if(d==null || !d.Visible(DateTime.UtcNow))meters.Rows.Add("Duet","Claude アプリの「設定 → 使用量」","—","取得待ち","—","—");
                else{
                    Credit("週間",d.Used,d.Limit,d.Reset,d);
                    Credit("24時間",d.DayUsed,d.DayLimit,d.DayReset,d);
                }
            }
        }
        if(top>0 && top<meters.RowCount)meters.FirstDisplayedScrollingRowIndex=top;
    }
    void Credit(string period,decimal used,decimal limit,string reset,DuetCredits d){
        int index=meters.Rows.Add("Duet",period+"  "+DuetCredits.Amount(used)+" / "+DuetCredits.Amount(limit)+" 使用",
            DuetCredits.Amount(limit-used),d.Previous?"前回値":d.Source+" 表示",reset,d.Seen.ToLocalTime().ToString("M/d HH:mm"));
        meters.Rows[index].Cells[1].ToolTipText=(d.Desktop?"Claude アプリ":"Claude Web")+" の表示値です。追加料金・支払い・メンバー共有の対象外です。";
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
 }
}
