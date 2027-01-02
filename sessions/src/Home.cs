using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Collections.Generic;
namespace UsageSessions {
 internal sealed partial class Window {
    readonly DeskPanel home=new DeskPanel{BackColor=PaintKit.Pale}, rail=new DeskPanel{BackColor=PaintKit.Night};
    readonly List<PaintedButton> railItems=new List<PaintedButton>();
    readonly string[] navIds={"new","home","search","results","files","forecast","money","team","history","connect","edit","notice","guide","feedback"};
    readonly string[] navTitles={"AI に頼む","ホーム","会話を探す","届いた回答","作ったファイル","残り時間","料金とプラン","メンバー","共有した記録","AI をつなぐ","AI を追加・編集","通知と表示","使い方を探す","感想を送る"};
    readonly string[] navIcons={"plus","home","search","receipt","files","meter","money","team","history","link","edit","bell","help","chat"};
    readonly List<Button> tabs=new List<Button>();
    readonly List<Button> workFilters=new List<Button>(),companyFilters=new List<Button>();
    readonly List<Button> agButtons=new List<Button>();
    readonly Dictionary<string,int> agCounts=new Dictionary<string,int>();
    Button[] agBar=new Button[0];
    string agFilter="";
    readonly Dictionary<string,int> stateCounts=new Dictionary<string,int>(),aiCounts=new Dictionary<string,int>();
    readonly string[] states={"","作業中","要確認","待機","完了"};
    readonly Font sectionFace=new Font("Yu Gothic UI",12,FontStyle.Bold),navFace=new Font("Yu Gothic UI",10.3f,FontStyle.Bold),
        brandFace=new Font("Segoe UI",14.2f,FontStyle.Bold),capFace=new Font("Yu Gothic UI",9,FontStyle.Bold);
    Button more,refine,detail,quickHelp,usageReport,sakanaFolder,sakanaForget;
    bool filterShown;
    int side,separator1,separator2,listStart;
    string currentSection="home";
    PaintedButton PaperButton(string text,string icon,Action run){
        var b=new PaintedButton{Text=text,Symbol=icon,AccessibleName=text,BackColor=Color.White,ForeColor=ink,Font=bold};
        b.FlatAppearance.BorderColor=line;b.FlatAppearance.BorderSize=1;b.Click+=(s,e)=>run();return b;
    }
    Button Extra(string text,string icon,Action onClick){
        var b=PaperButton(text,icon,onClick);home.Controls.Add(b);return b;
    }
    void BuildHome(){
        Inside.Shell=this;
        SuspendLayout();home.SuspendLayout();
        foreach(var c in Controls.Cast<Control>().Reverse().ToArray())home.Controls.Add(c);
        Controls.Add(home);Controls.Add(rail);
        empty.BringToFront();
        for(int i=0;i<navIds.Length;i++){
            string id=navIds[i];
            var btn=new PaintedButton{Text=navTitles[i],Symbol=navIcons[i],AccessibleName=navTitles[i],
                Rail=true,Main=i==0,Font=navFace,TabIndex=i,Active=id=="home",Tag=id};
            btn.Click+=delegate{GoTo(id);};
            railItems.Add(btn);rail.Controls.Add(btn);tips.SetToolTip(btn,navTitles[i]);
        }
        tips.SetToolTip(railItems.Last(),"ログイン不要の任意フォームを開きます。改善のため非公開で保存されます。");
        tips.SetToolTip(railItems[0],"仕事の依頼や、このアプリの設定を頼めます。Ctrl + N");
        rail.Paint+=PaintRail;home.Paint+=PaintHome;
        title.Text="ホーム";title.Font=big;
        title.ForeColor=ink;title.BackColor=subtitle.BackColor=mask.BackColor=pale;
        subtitle.ForeColor=muted;subtitle.AutoEllipsis=true;
        mask.Text="内容を隠す";mask.ForeColor=ink;
        mask.AccessibleDescription="会話名やメンバー情報を隠します。自動共有の停止はメンバー管理で行います。";
        refresh.BackColor=Color.White;refresh.ForeColor=ink;((PaintedButton)refresh).Symbol="refresh";
        ((PaintedButton)memberAdd).Symbol="add";memberAdd.Text="メンバーを招待";memberAdd.AccessibleName=memberAdd.Text;
        usageReport=Extra("活用レポート","report",()=>GoTo("report"));
        tips.SetToolTip(usageReport,"6 か月の推移と AI 別の記録数を見ます。見本と保存もここから。");
        quickHelp=Extra("はじめてガイド","help",()=>GoTo("guide"));
        teamTitle.Text="AI の利用状況";teamTitle.Font=sectionFace;
        ((PaintedButton)low).Quiet=false;
        toolbarTitle.Text="作業一覧";toolbarTitle.Font=sectionFace;
        refine=Extra("絞り込み","filter",()=>{filterShown=!filterShown;LayoutUi();});
        more=Extra("ほかの操作","more",()=>GoTo("actions"));
        detail=Extra("詳細を見る","receipt",ShowSelected);
        tips.SetToolTip(detail,"作業の内容や状態を読みます。Enter キーでも開けます。");
        foreach(var key in states){
            var value=key;
            var b=Extra(key==""?"すべて":key,"",()=>{
                if(value==""){state.SelectedIndex=0;return;}
                int i=state.Items.IndexOf(value);state.SelectedIndex=state.SelectedIndex==i?0:i;
            });
            b.AccessibleName=value==""?"すべての状態を表示":value+"の作業だけ表示";tabs.Add(b);
        }
        foreach(string key in new[]{""}.Concat(Feeds.QuotaSources).Concat(new[]{WorkAi.Copilot,WorkAi.Gemini})){
            string ai=key;
            var b=Extra(ai==""?"全AI":ai,"",()=>FilterWorkProvider(ai));
            b.Tag=ai;b.AccessibleName=ai==""?"すべての AI の作業":ai+" の作業";
            if(WorkAi.Known(ai))companyFilters.Add(b);else workFilters.Add(b);
        }
        foreach(string family in new[]{"","Gemini Neon","Gemini Carbon","Gemini Hydrogen","Gemini Helium","Gemini 3.8 Flash","その他"}){
            string key=family;
            var b=Extra(key,"",()=>{agFilter=key==agFilter?"":key;Filter();});
            b.Tag=key;b.Visible=false;agButtons.Add(b);
        }
        tips.SetToolTip(toolbarTitle,"作業中・要確認・待機を優先し、それぞれ更新の新しい順に表示します。ホームでこの順に戻ります。");
        sakanaFolder=Extra("履歴フォルダーを選ぶ","",()=>SakanaFolder(false));
        sakanaForget=Extra("解除","",()=>SakanaFolder(true));
        sakanaFolder.Font=sakanaForget.Font=small;
        tips.SetToolTip(sakanaFolder,"Sakana Code の作業フォルダーを 1 つ追加します。追加した記録はこの PC だけに表示します。");
        tips.SetToolTip(sakanaForget,"追加した履歴フォルダーの参照をやめます。元のファイルは残ります。");
        foreach(var c in new[]{provider,scope,state,mode}){
            c.FlatStyle=FlatStyle.Flat;c.BackColor=Color.White;c.ForeColor=ink;
        }
        query.BorderStyle=BorderStyle.None;
        query.HandleCreated+=delegate{SendMessage(query.Handle,0x1501,(IntPtr)1,"この一覧で探す");};
        if(query.IsHandleCreated)SendMessage(query.Handle,0x1501,(IntPtr)1,"この一覧で探す");
        query.ForeColor=ink;query.BackColor=Color.White;
        grid.KeyDown+=delegate(object o,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;ShowSelected();}};
        grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(235,235,255);
        grid.DefaultCellStyle.SelectionForeColor=ink;grid.GridColor=Color.FromArgb(234,237,245);
        grid.ColumnHeadersDefaultCellStyle.BackColor=grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=Color.FromArgb(234,238,248);
        grid.ColumnHeadersDefaultCellStyle.ForeColor=muted;
        grid.AlternatingRowsDefaultCellStyle.BackColor=Color.White;
        grid.Columns[0].HeaderText="AI";grid.Columns[1].HeaderText="モデル";grid.Columns[2].HeaderText="状態";
        grid.Columns[3].HeaderText="作業内容";grid.Columns[4].HeaderText="くわしい状態";grid.Columns[5].HeaderText="更新";
        grid.Columns[UpdatedColumn].ToolTipText="作業中 → 要確認 → 待機 → その他の順です。押すと各グループ内の新しい順と古い順を切り替えます。";
        grid.Columns[7].HeaderText="確認ポイント";
        grid.Columns[3].DisplayIndex=1;grid.Columns[2].DisplayIndex=2;grid.Columns[1].DisplayIndex=3;
        grid.Columns[8].DisplayIndex=4;
        grid.Columns[1].ToolTipText=grid.Columns[8].ToolTipText="直近の記録を表示します。※ は保存された設定、— は記録なし。行の詳細で出所を確認できます。";
        grid.CellPainting+=PaintState;
        selectedCount.ForeColor=ink;note.ForeColor=muted;
        grid.RowTemplate.Height=D(40);
        ((PaintedButton)markDone).Symbol="check";((PaintedButton)makeMemo).Symbol="edit";
        ((PaintedButton)handOver).Symbol="next";
        summary.Visible=false;
        foreach(var btn in new[]{markDone,makeMemo,detail,more}){
            btn.ForeColor=ink;btn.BackColor=Color.White;
        }
        tips.SetToolTip(quickHelp,"自分がやりたいことから操作を探せます。");
        tips.SetToolTip(railItems[8],"許可された記録の確認とファイル共有を行います。");
        tips.SetToolTip(railItems[5],"すべての利用枠と回復予定を一覧で確認できます。");
        tips.SetToolTip(railItems[9],"Claude Code や Kimi などの自動取得を設定できます。");
        home.ResumeLayout(false);ResumeLayout(false);RefreshTabs();UpdateActions();
    }
    void PaintState(object sender,DataGridViewCellPaintingEventArgs e){
        if(e.RowIndex<0 || e.ColumnIndex!=2 || e.RowIndex>=view.Count)return;
        string s=view[e.RowIndex].State;
        e.Paint(e.ClipBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|DataGridViewPaintParts.Border);
        Color fill=s=="作業中"?Color.FromArgb(218,246,237):s=="要確認"||s=="中断"?Color.FromArgb(255,237,215):
            s=="完了"?Color.FromArgb(229,235,255):Color.FromArgb(238,241,246);
        Color text=s=="作業中"?Color.FromArgb(0,110,85):s=="要確認"||s=="中断"?Color.FromArgb(148,65,10):s=="完了"?Color.FromArgb(65,74,179):muted;
        var z=e.CellBounds;var area=new Rectangle(z.X+D(6),z.Y+(z.Height-D(24))/2,z.Width-D(12),D(24));
        var stateG=e.Graphics.Save();e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        PaintKit.Box(e.Graphics,area,D(9),fill,Color.Transparent);
        TextRenderer.DrawText(e.Graphics,s,capFace,area,text,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
        e.Graphics.Restore(stateG);e.Handled=true;
    }
    void PaintRail(object o,PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        PaintKit.Icon(g,"brand",D(15),D(19),D(31),Color.White);
        if(side>65)TextRenderer.DrawText(g,side>=160?"AI Usage Bar":"AI Usage",side>=160?brandFace:navFace,
            new Rectangle(D(51),D(12),rail.Width-D(51),D(42)),Color.White,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        using(var pen=new Pen(Color.FromArgb(54,61,91))){
            foreach(var y in new[]{separator1,separator2})g.DrawLine(pen,D(17),D(y),rail.Width-D(17),D(y));
        }
    }
    void PaintHome(object o,PaintEventArgs e){
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        if(listStart<=0)return;
        using(var pen=new Pen(line))g.DrawLine(pen,D(17),D(listStart-9),home.Width-D(17),D(listStart-9));
        var r=query.Bounds;
        PaintKit.Box(g,new RectangleF(r.X-D(30),r.Y-D(7),r.Width+D(41),r.Height+D(14)),D(8),Color.White,
            query.Focused?teal:line);
        PaintKit.Icon(g,"search",r.X-D(23),r.Y+(r.Height-D(16))/2,D(16),muted);
    }
    void ShowSelected(){
        if(mask.Checked || grid.CurrentCell==null || grid.CurrentCell.RowIndex>=view.Count)return;
        var r=view[grid.CurrentCell.RowIndex];
        Inside.Say(this,Details(r),"作業の詳細");
    }
    void SakanaFolder(bool remove){
        if(mask.Checked || InPage || SelectedProvider!="Sakana")return;
        try{
            string path="";
            if(remove){
                if(Inside.Say(this,"追加したフォルダーの表示を解除しますか？ 元の作業履歴は残ります。","Sakana Code",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            }else using(var picker=new FolderBrowserDialog{Description="Sakana Code で使ったプロジェクト、またはその中の .sakana フォルダーを選びます。",ShowNewFolderButton=false}){
                if(Inside.Show(picker,this)!=DialogResult.OK || String.IsNullOrEmpty(picker.SelectedPath))return;
                path=picker.SelectedPath;
            }
            SakanaSessions.SetExtraFolder(path);
            ResetFilters();FilterWorkProvider("Sakana");Scan();
        }catch(Exception){
            Inside.Say(this,"この PC で .sakana フォルダー内に sessions があるプロジェクトを選んでください。ネットワークやリンク先は対象外です。","履歴フォルダーを確認してください");
        }
    }
    void FilterWorkProvider(string ai){
        int index=provider.Items.IndexOf(ai);
        provider.SelectedIndex=index<0 || SelectedProvider==ai?0:index;
    }
    static void Tally(Dictionary<string,int> counts,string key){
        int n;counts.TryGetValue(key,out n);counts[key]=n+1;
    }
    // Count each choice under the other active filters. This also keeps
    // search, child-task visibility and time ranges consistent with the grid.
    List<Row> SelectWork(IEnumerable<Row> source,string ai,string status){
        stateCounts.Clear();aiCounts.Clear();agCounts.Clear();
        bool ag=ai=="Antigravity" && !mask.Checked;
        if(!ag)agFilter="";
        var result=new List<Row>();
        foreach(var r in source){
            string workAI=r.WorkProvider;
            bool providerOk=ai=="" || workAI==ai, stateOk=status=="" || r.State==status;
            if(ag && providerOk){
                string model=Antigravity.Family(r);
                if(model=="")model="その他";
                if(stateOk){Tally(agCounts,"");Tally(agCounts,model);}
                if(agFilter!="" && agFilter!=model)providerOk=false;
            }
            if(providerOk){
                Tally(stateCounts,"");
                if(!String.IsNullOrEmpty(r.State))Tally(stateCounts,r.State);
            }
            if(stateOk){
                Tally(aiCounts,"");
                if(!String.IsNullOrEmpty(workAI))Tally(aiCounts,workAI);
            }
            if(providerOk && stateOk)result.Add(r);
        }
        return result;
    }
    void RefreshAgModels(){
        var bar=new List<Button>();
        bool show=agFilter!="" || agCounts.Keys.Any(k=>k!="" && k!="その他");
        foreach(var b in agButtons){
            string key=(string)b.Tag;
            int count;agCounts.TryGetValue(key,out count);
            if(!show || count==0 && key!="" && agFilter!=key){b.Visible=false;continue;}
            bool selected=agFilter==key;
            string label=key==""?"全モデル":key;
            b.AccessibleName=label+" "+count.ToString("N0")+" 件";
            b.AccessibleDescription=selected?"選択中":"このモデルの作業を表示";
            b.BackColor=selected?PaintKit.Soft:Color.White;
            b.ForeColor=selected?teal:ink;
            b.FlatAppearance.BorderColor=selected?teal:line;
            bar.Add(b);
        }
        bool changed=!agBar.SequenceEqual(bar);
        agBar=bar.ToArray();
        if(changed)LayoutUi();
        else if(agBar.Length>0)LabelAgButtons();
    }
    void LabelAgButtons(){
        foreach(var b in agBar){
            string key=(string)b.Tag;
            int count;agCounts.TryGetValue(key,out count);
            string name=key==""?"全モデル":key;
            if(b.Width<D(158))name=name.Replace("Gemini ","");
            b.Text=name+"  "+count.ToString("N0");
        }
    }
    void RefreshTabs(){
        if(tabs.Count==0)return;
        RefreshAgModels();
        for(int i=0;i<tabs.Count;i++){
            var b=tabs[i];string key=states[i];bool chosen=state.SelectedIndex==0?i==0:key==state.Text;
            int count;stateCounts.TryGetValue(key,out count);
            string label=(i==0?"すべて":key)+" "+count.ToString("N0");
            if(b.Text!=label)b.Text=label;
            b.AccessibleDescription=chosen?"選択中":"選択して一覧を絞り込みます";
            b.BackColor=chosen?PaintKit.Soft:pale;
            b.ForeColor=chosen?teal:muted;
            b.FlatAppearance.BorderSize=0;
        }
        foreach(var b in workFilters.Concat(companyFilters)){
            var ai=(string)b.Tag;bool selected=SelectedProvider==ai;
            int count;aiCounts.TryGetValue(ai,out count);
            string label=(ai==""?"全AI":TeamGrid.HomeName(ai))+"  "+(loading?"…":count.ToString("N0"));
            if(b.Text!=label)b.Text=label;
            b.AccessibleDescription=(selected?"選択中  ":"")+label+" 件";
            b.BackColor=selected?teal:Color.White;
            b.ForeColor=selected?Color.White:count==0?muted:ink;
            b.FlatAppearance.BorderColor=selected?teal:line;
            string tip=ai==""?"AI の絞り込みを解除":ai=="Muse"?"Muse デスクトップの直近の作業を 1 行で表示":
                ai=="Sakana"?"Sakana Code、Claude Code・Codex 経由の Fugu、このアプリで実行した依頼":
                ai=="Antigravity"?"Antigravity の作業を表示し、使用した Gemini モデルごとに絞り込みます":
                ai=="Grok"?"Grok Build の会話と Grok Bot の PC 操作":ai+" だけを表示";
            if(tips.GetToolTip(b)!=tip)tips.SetToolTip(b,tip);
        }
        int filters=(scope.SelectedIndex>0?1:0)+(provider.SelectedIndex>0?1:0)+(mode.SelectedIndex>0?1:0)+
            (children.Checked?0:1)+(state.SelectedIndex>0&&!states.Contains(state.Text)?1:0);
        refine.Text=filters>0?"条件 "+filters:"絞り込み";
        refine.BackColor=filters>0||filterShown?PaintKit.Soft:Color.White;
        refine.ForeColor=filters>0?teal:ink;
        string suffix=SelectedProvider==""?"":SelectedProvider+"  ・  ";
        summary.Text=loading?"読み込み中…":suffix+view.Count.ToString("N0")+" 件を表示"+
            (mask.Checked || view.Count==0?"":"    ※ 保存設定");
        summary.Font=small;summary.ForeColor=muted;summary.AutoEllipsis=true;
        bool sakana=!mask.Checked && SelectedProvider=="Sakana";
        summary.Visible=!sakana;
        sakanaFolder.Visible=sakana;
        sakanaForget.Visible=sakana && SakanaSessions.HasExtraFolder;
        if(!loading){
            string selectedAI=SelectedProvider;
            bool noHistory=selectedAI!="" && view.Count==0 && !data.WorkRows.Any(r=>r.WorkProvider==selectedAI);
            empty.Text=noHistory && SelectedProvider=="Sakana"?
                "この PC に Sakana の作業記録が見つかりません。\n"+(mask.Checked?"Sakana Code や Fugu の作業を検出すると表示します。":"下の「履歴フォルダーを選ぶ」で Sakana Code のプロジェクトを追加できます。"):
                noHistory && SelectedProvider=="Muse"?"この PC に Muse の作業記録がまだありません。デスクトップでの応答や操作待ちを確認すると表示します。":
                !data.WorkRows.Any()?"まだ作業はありません。「AI をつなぐ」で準備するか、「AI に頼む」で最初の依頼を作れます。":
                "この条件に合う作業がありません。「ホーム」を押すと絞り込みをすべて解除できます。";
        }
    }
    void UpdateNavigation(){
        foreach(var b in railItems){
            bool stateNow=(string)b.Tag==currentSection;
            if(b.Active!=stateNow){b.Active=stateNow;b.Invalidate();}
        }
    }
    void LaunchMonthly(){
        string person=null,ai=null,month=null;
        using(var p=new MonthlyView(()=>data,null,true)){
            if(Inside.Show(p,this)!=DialogResult.OK)return;
            person=p.ShowPerson;ai=p.ShowAI;month=p.ShowMonth;
        }
        using(var p=new PromptCenter(()=>data,false,false,person,ai,month))Inside.Show(p,this);
    }
    void GoTo(string id){
        if(id=="new" && InPage && pages.Peek().Editor is GettingStarted){
            ((GettingStarted)pages.Peek().Editor).AskHere();return;
        }
        if(InPage){if(id==currentSection && id!="home")return;ReturnThen(()=>GoTo(id));return;}
        if(id=="home"){filterShown=false;ResetFilters();LayoutUi();return;}
        if(mask.Checked && id!="guide" && id!="feedback" && id!="connect" && id!="forecast" && id!="notice"){
            Inside.Say(this,"作業名やメンバーが見える操作です。ホームの「内容を隠す」を外すと使えます。","今は内容を隠しています");return;
        }
        currentSection=id;UpdateNavigation();
        try{
            switch(id){
              case "invite":StartMember();break;
              case "history":ShowHistory();break;
              case "edit":Edit();break;
              case "connect":Configure();break;
              case "forecast":using(var p=new QuotaReport(()=>data))Inside.Show(p,this);break;
              case "actions":ChooseAction();break;
              case "report":using(var p=new UsageReportForm(()=>data))Inside.Show(p,this);break;
              case "guide":OpenGuide();break;
              case "feedback":Open(Feedback);break;
              case "manual":Open(Guide);break;
              case "monthly":LaunchMonthly();break;
              case "receipt":using(var p=new ReceiptSetup())Inside.Show(p,this);break;
              case "tray":Conceal();break;
              case "mini":Quick();break;
              default:Navigate(id);break;
            }
        }finally{currentSection="home";UpdateNavigation();}
    }
    void LayoutShell(){
        int w=Math.Max(905,(int)(ClientSize.Width/scale)),h=Math.Max(578,(int)(ClientSize.Height/scale));
        side=w>=1160?181:w>=1060?157:138;
        if(InPage){
            int spare=w-(int)Math.Ceiling(pages.Peek().Editor.Width/scale)-(pages.Peek().Editor.Height>D(h-66)?21:2);
            if(spare<side)side=spare>=65?65:0;
        }
        rail.Visible=side>0;
        var offset=AutoScrollPosition;
        rail.SetBounds(offset.X,offset.Y,D(side),D(h));
        int pad=side<165?6:12;
        int y=h<680?60:71;
        int step=Math.Max(34,Math.Min(48,(h-y-79)/13));
        for(int i=0;i<railItems.Count;i++){
            var b=railItems[i];
            b.Compact=side<=65;
            if(i==1)y+=h<640?7:13;
            if(i==5||i==9){
                if(i==5)separator1=y+5;else separator2=y+5;
                y+=h<640?10:14;
            }
            if(i==12)y=Math.Max(y,h-2*step-12);
            int height=i==0?Math.Min(45,step+5):step-3;
            b.Font=side<165?capFace:navFace;
            b.SetBounds(D(pad),D(y),D(Math.Max(1,side-2*pad)),D(height));
            y+=i==0?height:step;
        }
        rail.Invalidate();
        int width=w-side;
        if(!InPage)home.SetBounds(offset.X+D(side),offset.Y,D(width),D(h));
        if(InPage){
            var page=pages.Peek();
            if(!page.Container.IsDisposed){
                page.Container.SetBounds(offset.X+D(side),offset.Y,D(width),D(h));
                PageLayout(page);
            }
        }
        if(!InPage)LayoutDashboard(width,h);
    }
    void LayoutDashboard(int w,int h){
        bool shortView=h<717,narrow=w<984;
        int left=w<900?10:w<1010?15:21,width=w-left*2,gap=narrow?5:8;
        int top=shortView?9:15,head=shortView?34:38;
        Place(title,left,top,86,head);
        int end=w-left;
        int inviteW=narrow?147:162;
        memberAdd.Enabled=!mask.Checked;
        memberAdd.Font=bold;
        Place(memberAdd,end-inviteW,top,inviteW,head);end-=inviteW+gap;
        Place(refresh,end-92,top,92,head);end-=92+gap;
        quickHelp.Font=narrow?small:bold;Place(quickHelp,end-147,top,147,head);end-=147+gap;
        usageReport.Font=narrow?small:bold;usageReport.Enabled=!mask.Checked;
        Place(usageReport,end-134,top,134,head);end-=134+gap;
        Place(mask,end-112,top,110,head);end-=112;
        Place(subtitle,left+94,top+2,Math.Max(1,end-left-100),head-2);
        int y=TeamLayout(w,h,top+head+(shortView?9:17),left,gap,shortView,narrow);
        listStart=y+(shortView?6:10);y=listStart;
        int row=shortView?31:34;
        Place(toolbarTitle,left,y,narrow?88:97,row);
        int x=left+(narrow?91:103);
        int qwidth=Math.Max(113,Math.Min(270,width-(narrow?581:675)));
        int refineW=narrow?90:98;int tabW=w-left-refineW-gap-qwidth-9-x;
        int total=Math.Min(narrow?402:510,tabW);
        PlaceButtons(tabs.ToArray(),new[]{108,91,87,78,89},x,x+total,y,row,2,narrow?capFace:bold);
        Place(refine,w-left-refineW,y,refineW,row);
        Place(query,w-left-refineW-gap-qwidth+30,y+(row-19)/2,qwidth-41,23);
        y+=row+(shortView?7:11);
        int filterSpace=filterShown?(shortView?35:41):0;
        int bottom=h-(shortView?69:82);
        bool showAI=bottom-y-filterSpace>=125;
        var company=companyFilters.Where(b=>provider.Items.Contains(b.Tag)).ToArray();
        foreach(var b in companyFilters)b.Visible=showAI && company.Contains(b);
        foreach(var b in workFilters)b.Visible=showAI;
        if(showAI){
            var sizes=new[]{95,103,136,82,80,132,93,82}.Concat(company.Select(b=>101)).ToArray();
            bool dense=narrow || (company.Length>0 && width<1200);
            PlaceButtons(workFilters.Concat(company).ToArray(),sizes,left,w-left,y,shortView?26:29,dense?3:6,dense?capFace:bold);
            y+=shortView?32:37;
        }
        if(agBar.Length>0){
            int step=shortView?31:35;
            bool fits=bottom-y-filterSpace>=step+76;
            foreach(var b in agBar)b.Visible=fits;
            if(fits){
                PlaceButtons(agBar,agBar.Select(b=>(string)b.Tag==""?110:160).ToArray(),left,w-left,y,step-6,narrow?3:6,capFace);
                LabelAgButtons();
                y+=step;
            }
        }
        var selectors=new[]{provider,scope,state,mode};
        foreach(var c in selectors)c.Visible=filterShown;
        clear.Visible=children.Visible=filterShown;
        if(filterShown){
            var sizes=new[]{157,136,119,153};int available=width-(narrow?185:224)-gap*5;
            x=left;
            for(int i=0;i<4;i++){
                int size=available*sizes[i]/565;
                selectors[i].Font=narrow?small:Font;
                Place(selectors[i],x,y+3,size,27);x+=size+gap;
            }
            children.Font=narrow?small:Font;
            Place(children,x,y,narrow?112:134,30);Place(clear,w-left-(narrow?73:90),y,narrow?73:90,30);
            clear.Text="リセット";clear.Font=narrow?small:Font;
            y+=shortView?35:41;
        }
        int space=Math.Max(70,bottom-y-(shortView?7:12));
        grid.ColumnHeadersHeight=D(shortView?29:34);
        grid.DefaultCellStyle.Font=narrow?small:Font;grid.ColumnHeadersDefaultCellStyle.Font=capFace;
        int[] widths={narrow?102:115,width<765?165:width<860?198:216,87,160,145,narrow?98:119,112,126,narrow?88:99};
        for(int i=0;i<widths.Length;i++){
            var c=grid.Columns[i];bool show=i==4?width>=1390:i==6?width>=1140:i==7?width>=960:true;
            if(c.Visible!=show)c.Visible=show;
            if(i!=3 && c.Width!=D(widths[i]))c.Width=D(widths[i]);
        }
        Place(grid,left,y,width,space);
        Place(empty,left+1,y+(shortView?30:35),width-2,Math.Max(24,space-37));
        int bar=shortView?33:37;
        var ops=new[]{detail,makeMemo,markDone,more,handOver};
        int block=Math.Min(680,width-(narrow?104:158));
        Place(selectedCount,left,bottom,width-block-2,bar);
        PlaceButtons(ops,new[]{112,104,126,132,163},w-left-block,w-left,bottom,bar,gap,narrow?capFace:bold);
        int footer=bottom+bar+2;
        Place(sakanaFolder,left,footer,172,h-footer-2);
        Place(sakanaForget,left+176,footer,62,h-footer-2);
        note.TextAlign=ContentAlignment.MiddleRight;
        Place(summary,left,footer,239,h-footer-1);Place(note,left+246,footer,width-247,h-footer-1);
        home.Invalidate();
    }
 }
}
