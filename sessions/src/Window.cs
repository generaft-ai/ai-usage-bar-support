using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Reflection;
[assembly: AssemblyTitle("AI Usage Bar Sessions")]
[assembly: AssemblyProduct("AI Usage Bar Sessions")]
[assembly: AssemblyCompany("Generaft")]
[assembly: AssemblyVersion("1.4.31.0")]
[assembly: AssemblyFileVersion("1.4.31.0")]
[assembly: AssemblyInformationalVersion("1.4.31")]
namespace UsageSessions
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if(args.Length==1 && args[0]=="--sakana-receipt-v1"){
                Environment.ExitCode=SakanaReceipt.Run();
                return;
            }
            if(args.Length>0 && !(args.Length==1 && args[0]=="--tray")){
                var url=InviteLink.Argument(args);if(url=="")return;
                InviteLink.Queue(url);
            }
            bool first;
            using(var ev=new EventWaitHandle(false, EventResetMode.AutoReset,@"Local\AIUsageBar.Sessions.Show.02",out first))
            {
                if(!first) { ev.Set(); return; }
                MuseLink.ResumeCleanup();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool tray=args.Contains("--tray");
                bool firstUse=Welcome.Required();
                Func<Form> open=delegate{
                    InviteLink.Register();
                    var window=new Window(ev,tray);
                    if(firstUse)window.Shown+=(s,e)=>window.BeginInvoke((Action)window.StartSetup);
                    return window;
                };
                if(!firstUse){
                    using(var window=open())Application.Run(window);
                }else if(!tray){
                    using(var welcome=new Welcome())welcome.Run(open);
                }
            }
        }
    }
    internal sealed class Sheet:DataGridView {
        internal Sheet(){DoubleBuffered=true;}
        // VirtualMode does not virtualize the legacy accessibility tree. Reading
        // that tree can otherwise create a COM proxy for every off-screen cell.
        // Keep the framework's full tree for screen readers and small lists.
        [DllImport("user32.dll",EntryPoint="SystemParametersInfoW")]
        static extern bool ScreenReaderStatus(uint action,uint unused,out int enabled,uint flags);
        static bool ScreenReader(){
            const uint SPI_GETSCREENREADER=0x0046;
            int enabled;
            return !ScreenReaderStatus(SPI_GETSCREENREADER,0,out enabled,0) || enabled!=0;
        }
        internal bool FullRowTree=ScreenReader();
        bool queried,viewportChanged;
        internal void Moved(){
            if(queried && !FullRowTree && RowCount>250)viewportChanged=true;
        }
        internal bool PendingViewport {get{return viewportChanged;}}
        internal void AnnounceViewport(){
            if(!viewportChanged)return;
            viewportChanged=false;
            if(IsHandleCreated && Visible)AccessibilityNotifyClients(AccessibleEvents.Reorder,-1);
        }
        internal void UseFullTree(bool full){
            FullRowTree=full;
            viewportChanged=true;
            AnnounceViewport();
        }
        protected override AccessibleObject CreateAccessibilityInstance(){
            queried=true;
            return new VisibleRows(this);
        }
        sealed class VisibleRows:DataGridViewAccessibleObject {
            readonly Sheet sheet;
            internal VisibleRows(Sheet owner):base(owner){sheet=owner;}
            bool Viewport(out int top,out int length){
                top=0;length=0;
                if(sheet.FullRowTree || sheet.RowCount<=250 || !sheet.IsHandleCreated || sheet.IsDisposed)return false;
                top=sheet.FirstDisplayedScrollingRowIndex;
                if(top<0)return false;
                length=Math.Min(sheet.RowCount-top,sheet.DisplayedRowCount(true));
                return length>0;
            }
            public override int GetChildCount(){
                int top,length;
                int count=base.GetChildCount();
                return Viewport(out top,out length)?count-sheet.RowCount+length:count;
            }
            public override AccessibleObject GetChild(int index){
                if(index<0)return null;
                int top,length;
                if(!Viewport(out top,out length))return base.GetChild(index);
                // SetupGrid uses uniform, unfrozen rows with no hidden rows.
                // Keep column headers and both native scroll bars in the tree.
                int header=sheet.ColumnHeadersVisible?1:0;
                if(index<header)return base.GetChild(index);
                if(index-header<length)return base.GetChild(index+top);
                if(index>=base.GetChildCount()-sheet.RowCount+length)return null;
                return base.GetChild(index+sheet.RowCount-length);
            }
        }
        internal bool Tracking {
            get {return IsHandleCreated && (VerticalScrollBar.Capture || HorizontalScrollBar.Capture || Capture);}
        }
    }
    internal sealed class Prefs
    {
        public int Width, Height, Scope, State;
        public bool Mask, NoChild, Max;
        public string Provider;
        public static string PathName {get {return Path.Combine(Feeds.Root,"view.json");}}
        public static Prefs Load()
        {
            try {
                if(new FileInfo(PathName).Length<4096)
                    return new JavaScriptSerializer().Deserialize<Prefs>(File.ReadAllText(PathName)) ?? new Prefs();
            } catch {}
            return new Prefs();
        }
        public void Save()
        {
            try { Directory.CreateDirectory(Feeds.Root); File.WriteAllText(PathName,new JavaScriptSerializer().Serialize(this)); }
            catch {}
        }
    }
    internal sealed partial class Window : Form
    {
        internal const string Feedback="https://docs.google.com/forms/d/e/1FAIpQLScucMa18bwOd0HByQKaym4i5IFk9-P_EEkQg2sbT11G-9GJpg/viewform";
        const string Guide="https://github.com/generaft-ai/ai-usage-bar-support/blob/main/SESSIONS.md";
        readonly Color ink=PaintKit.Ink, pale=PaintKit.Pale, muted=PaintKit.Muted;
        readonly Color teal=PaintKit.Accent, line=PaintKit.Stroke;
        readonly Prefs prefs=Prefs.Load();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly System.Windows.Forms.Timer periodic=new System.Windows.Forms.Timer{Interval=10000}, pulse=new System.Windows.Forms.Timer{Interval=350};
        readonly BackgroundWorker reader=new BackgroundWorker();
        readonly UsageSchedule usageSchedule=new UsageSchedule();
        int maintaining;
        DateTime requestedAt;
        readonly ToolTip tips=new ToolTip { AutoPopDelay=18000,InitialDelay=250,ReshowDelay=100 };
        readonly ComboBox provider=new ComboBox(), state=new ComboBox(), scope=new ComboBox();
        readonly CheckBox children=new CheckBox(), mask=new CheckBox();
        readonly TextBox query=new TextBox();
        readonly Sheet grid=new Sheet();
        readonly Label note=new Label(), summary=new Label(), empty=new Label(), subtitle=new Label();

        readonly Watch watch=new Watch();
        Corner mini;
        string pendingNotice="";
        DateTime nextNotice,nextInvite;
        readonly Button refresh,clear;
        Button prev,next;
        readonly AutoQuota links=new AutoQuota();
        readonly Label title;
        readonly Font bold,small,big;

        internal Snapshot data=new Snapshot();
        internal List<Row> view=new List<Row>();
        internal bool quit,loading=true,updating;
        bool again,ready,restoreMax;
        string pendingProvider;
        const int UpdatedColumn=5;
        int sort=UpdatedColumn;
        bool descending=true;
        readonly float scale;
        int D(int px) {return (int)Math.Round(scale*px);}
        static string TimeText(DateTime utc)
        {
            if(utc==DateTime.MinValue)return "—";
            var d=utc.ToLocalTime();
            return d.ToString(d.Date==DateTime.Today?"HH:mm:ss":d.Year==DateTime.Now.Year?"MM/dd  HH:mm":"yyyy/MM/dd");
        }
        static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target){UseShellExecute=true}); }
            catch { Inside.Say("開けませんでした。ブラウザーで次のページをご覧ください。\n"+target); }
        }
        Button Btn(string label,Color back,Color fg,Action click)
        {
            var b=new PaintedButton{Text=label,FlatStyle=FlatStyle.Flat,BackColor=back,ForeColor=fg,Cursor=Cursors.Hand,Font=Font,UseVisualStyleBackColor=false};
            b.FlatAppearance.BorderSize=0; b.Click+=(s,e)=>click(); Controls.Add(b);return b;
        }
        void Place(Control c,int x,int y,int w,int h) {
            var offset=Point.Empty;
            c.SetBounds(offset.X+D(x),offset.Y+D(y),D(w),D(h));
        }
        internal Window(EventWaitHandle ev,bool startHidden)
        {
            AutoScaleMode=AutoScaleMode.None;
            using(var g=CreateGraphics()) scale=g.DpiX/96f;
            DoubleBuffered=true; BackColor=pale; ForeColor=ink;
            Font=new Font("Yu Gothic UI",10);
            bold=new Font(Font,FontStyle.Bold); small=new Font(Font.FontFamily,9); big=new Font(Font.FontFamily,15,FontStyle.Bold);
            Text="AI Usage Bar Sessions  1.4.31  ·  チームの利用状況とセッション一覧"; Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition=FormStartPosition.CenterScreen;
            var wa=Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=new Size(Math.Min(wa.Width,D(930)),Math.Min(wa.Height,D(620)));
            Size=new Size(Math.Min(wa.Width,prefs.Width>0?prefs.Width:D(1250)),Math.Min(wa.Height,prefs.Height>0?prefs.Height:D(860)));
            // On very small or high-DPI displays keep every command reachable.
            if(wa.Width<D(930) || wa.Height<D(620)){
                AutoScroll=true;
                AutoScrollMinSize=new Size(D(905),D(578));
            }
            restoreMax=prefs.Max;
            title=new Label {Text="AI Usage Bar    /    チームとセッション",Font=big,BackColor=ink,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft};
            subtitle.ForeColor=Color.FromArgb(169,218,219); subtitle.BackColor=ink; subtitle.Font=small;
            subtitle.TextAlign=ContentAlignment.MiddleLeft;
            mask.Text="内容を隠す"; mask.BackColor=ink; mask.ForeColor=Color.White; mask.Checked=prefs.Mask;
            mask.CheckedChanged+=(s,e)=>{CloseMini();if(mask.Checked)mode.SelectedIndex=0;query.Clear();query.Enabled=!mask.Checked;grid.ShowCellToolTips=!mask.Checked; Filter();};
            query.Enabled=!mask.Checked;
            children.Text="子タスクを含む"; children.Checked=!prefs.NoChild;
            children.CheckedChanged+=(s,e)=>Filter();
            refresh=Btn("更新",Color.White,ink,RefreshAll);
            clear=Btn("解除",Color.White,teal,ResetFilters);
            foreach(var box in new[]{provider,state,scope})
            {
                box.DropDownStyle=ComboBoxStyle.DropDownList; box.IntegralHeight=true;
                box.SelectedIndexChanged+=(s,e)=>{if(updating)return; if(box==provider && box.SelectedIndex>0)team.Page=team.PageFor(SelectedProvider,data);Filter();};
            }
            provider.AccessibleName="AI で絞り込む"; state.AccessibleName="稼働"; scope.AccessibleName="対象";
            provider.Items.Add("すべての AI");provider.Items.AddRange(Feeds.QuotaSources);provider.SelectedIndex=0;
            state.Items.Add("全ステータス");state.Items.AddRange(Feeds.States);
            scope.Items.AddRange(new[]{"全セッション","作業中・起動中","24時間以内","7日以内","起動中のみ"});
            tips.SetToolTip(scope,"「起動中のみ」はプロセスを確認できた Claude Code と Grok のみ。");
            state.SelectedIndex=Math.Max(0,Math.Min(state.Items.Count-1,prefs.State));
            scope.SelectedIndex=Math.Max(0,Math.Min(scope.Items.Count-1,prefs.Scope));
            query.AccessibleName="作業名・モデル・思考力・プロジェクト・確認事項・ID を検索";
            query.MaxLength=120;
            query.TextChanged+=delegate{
                if(updating)return;
                searchDelay.Stop();
                if(query.TextLength==0 || data.Rows.Count<250)Filter();
                else searchDelay.Start();
            };
            searchDelay.Tick+=delegate{searchDelay.Stop();Filter();};
            grid.Scroll+=delegate{
                if(!updating)scrollQuiet.Restart();
                grid.Moved();
                if(grid.PendingViewport && !resumeList.Enabled)resumeList.Start();
            };
            resumeList.Tick+=delegate{TryPresent();};
            summary.Font=bold;summary.TextAlign=ContentAlignment.MiddleLeft;
            note.Font=small;note.ForeColor=muted;note.TextAlign=ContentAlignment.MiddleLeft;note.AutoEllipsis=true;
            empty.BackColor=Color.White;empty.TextAlign=ContentAlignment.MiddleCenter;empty.ForeColor=muted;
            empty.Text="ローカルのセッションを読み込んでいます…";
            Controls.AddRange(new Control[]{title,subtitle,mask,children,provider,state,scope,query,summary,note,empty,grid});
            SetupGrid(); empty.BringToFront();
            SetupTasks(); InitMembers();BuildHome();
            menu.Items.Add("セッション一覧を開く",null,(s,e)=>Navigate("main"));
            menu.Items.Add("Gmail 招待・共有の停止",null,(s,e)=>{if(Enabled){Reveal();GoTo("invite");}});
            menu.Items.Add("チームの利用状況",null,(s,e)=>Navigate("team"));
            menu.Items.Add("ミニ表示",null,(s,e)=>Quick());
            menu.Items.Add("作業ツール",null,(s,e)=>Navigate("board"));
            menu.Items.Add("新規・共同依頼",null,(s,e)=>Navigate("new"));
            menu.Items.Add("実行結果",null,(s,e)=>Navigate("results"));
            menu.Items.Add("費用と契約",null,(s,e)=>Navigate("money"));
            menu.Items.Add("通知とミニ表示",null,(s,e)=>{if(!Enabled||InPage)return;Reveal();using(var f=new NoticePrefs())Inside.Show(f,this);});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("AI・残量を編集",null,(s,e)=>{Reveal();GoTo("edit");});
            menu.Items.Add("送信履歴・共有",null,(s,e)=>{Reveal();GoTo("history");});
            menu.Items.Add("自動共有の設定・停止",null,(s,e)=>{
                Reveal();
                if(!Enabled||InPage)return;
                if(mask.Checked){Inside.Say(this,"自動共有の設定を開くには「内容を隠す」を解除してください。");return;}
                using(var f=new AutoShareForm(()=>data))Inside.Show(f,this);
                Scan();
            });
            menu.Items.Add("利用枠の自動取得",null,(s,e)=>{Reveal();GoTo("connect");});
            menu.Items.Add("今すぐ更新",null,(s,e)=>RefreshAll());
            menu.Items.Add("使用感を送る（任意）",null,(s,e)=>Open(Feedback));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("終了",null,(s,e)=>{
                if(!Enabled)return;
                if(InPage){Reveal();ReturnThen(()=>ExitFromTray());return;}
                ExitFromTray();
            });
            tray.Icon=Icon;tray.Text="AI Usage Bar Sessions";tray.ContextMenuStrip=menu;
            tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left){if(Desk.Current.MiniClick)Quick();else Navigate("main");}};
            tray.BalloonTipClicked+=(s,e)=>Navigate("board");
            System.Threading.Tasks.Task delivery=null;
            reader.DoWork+=(s,e)=>{
                var pass=(UsageSchedule.Pass)e.Argument;
                var snap=Snapshot.Load();
                links.Merge(snap,pass.Probe,UsageSchedule.Continuous?null:(Action)OnQuota);
                WorkAi.Current.Merge(snap);
                bool freshUsage=pass.Share && !UsageSchedule.Continuous;
                if(freshUsage)accounts.WaitForWorkFiles(2500);
                WorkMeters.Merge(snap,accounts,DateTime.UtcNow);
                Dispatch.Merge(snap);
                Desk.Observe(snap);
                snap.PrepareList();
                PlanCache.RefreshCodex();teamAccounts=LocalAccounts();
                if(pass.Share){
                    AutoShare.Tick(snap,freshUsage);
                    var relay=MailRelay.Local.Tick(snap,freshUsage:freshUsage);
                    if(freshUsage)delivery=relay;
                    else Interlocked.Increment(ref usageRevision);
                }
                e.Result=snap;
            };
            reader.RunWorkerCompleted+=(s,e)=>{
                if(IsDisposed || Disposing)return;
                refresh.Enabled=true; refresh.Text="更新";
                var result=e.Error==null?(Snapshot)e.Result:new Snapshot {Errors=1,Loaded=DateTime.Now};
                result.UsageRevision=usageRevision;
                queued=result;
                TryPresent();
                // Even an already completed relay must notify the report only
                // after its corresponding local snapshot has been queued.
                if(delivery!=null){
                    delivery.ContinueWith(done=>SharedReadFinished());
                    delivery=null;
                }
                if(again){again=false; Scan();}
            };
            periodic.Tick+=(s,e)=>PeriodicUsage();
            pulse.Tick+=(s,e)=>{
                if(ev.WaitOne(0) && Enabled){Reveal();nextInvite=DateTime.MinValue;}
                if(!Enabled || loading || !Visible || quit || DateTime.UtcNow<nextInvite)return;
                nextInvite=DateTime.UtcNow.AddSeconds(2);
                CheckInvitation(false);
            };
            Shown+=(s,e)=>{
                tray.Visible=true; pulse.Start(); periodic.Start();
                if(startHidden) Conceal();else if(restoreMax)WindowState=FormWindowState.Maximized;
                if(UsageSchedule.Continuous || usageSchedule.Take(DateTime.Now))RefreshAll();
                else Scan(); // Show local history at startup without contacting providers.
            };
            KeyPreview=true;
            KeyDown+=(s,e)=>{
                if(InPage)return;
                if(e.KeyCode==Keys.F5)RefreshAll();
                if(e.KeyCode==Keys.F1){e.SuppressKeyPress=true;GoTo("guide");return;}
                if(e.Control && (e.KeyCode==Keys.J || e.KeyCode==Keys.N || e.Shift && e.KeyCode==Keys.F)){
                    e.SuppressKeyPress=true; Navigate(e.KeyCode==Keys.J?"board":e.KeyCode==Keys.N?"new":"search"); return;
                }
                if(e.Control && e.KeyCode==Keys.F){if(mask.Checked)return;query.Focus();query.SelectAll();e.SuppressKeyPress=true;}
                if(e.KeyCode==Keys.Escape){if(query.Text!="")query.Clear();else Conceal();e.SuppressKeyPress=true;}
            };
            ready=true;LayoutUi();SyncTeam();
        }

        // A first launch via an invitation should go straight to its consent
        // screen. Never cover an editor the user has already opened.
        internal void StartSetup(){
            if(quit || IsDisposed || !Visible || !Enabled || InPage || InviteLink.HasPending)return;
            GoTo("guide");
        }

        void ExitFromTray(){
            if(Dispatch.Running)Reveal();
                if(Dispatch.Running && Inside.Say(this,"実行中の共同依頼を中断して終了しますか？ 送信後の処理がサービス側で続く場合があります。","終了",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                if(!Dispatch.Finish()){Inside.Say(this,"停止を処理中です。数秒後に終了してください。");return;}
                quit=true;Close();
        }
        void CloseMini(){
            var popup=mini;
            mini=null;
            if(popup!=null && !popup.IsDisposed)popup.Close();
        }
        void Quick()
        {
            if(!Enabled)return;
            if(InPage){Reveal();return;}
            if(mini!=null && !mini.IsDisposed){CloseMini();return;}
            bool previous=Visible;
            try{
                var popup=new Corner(()=>data,Navigate,mask.Checked,watch);
                popup.FormClosed+=(s,e)=>{if(mini==popup)mini=null;};
                mini=popup;
                if(previous)Conceal();
                popup.Show();
            }catch{CloseMini();if(previous)Reveal();}
        }
        List<Row> SelectedTasks(){
            return grid.SelectedRows.Cast<DataGridViewRow>().Where(x=>x.Index>=0 && x.Index<view.Count).OrderBy(x=>x.Index).Select(x=>view[x.Index]).ToList();
        }
        void Navigate(string pageName)
        {
            if(!Enabled)return;
            Reveal();
            if(pageName=="main")return;
            if(InPage)return;
            OpenTaskPage(pageName);
        }
        void OpenTaskPage(string pageName){
            if(pageName=="board"){if(!mask.Checked)railItems[0].Focus();else mask.Focus();return;}
            if(mask.Checked && pageName!="notice"){Inside.Say(this,"作業内容の表示には「内容を隠す」を解除してください。","作業ツール");return;}
            try{
                if((pageName=="handoff" || pageName=="memo") && SelectedTasks().Count!=1){Inside.Say(this,"タスクを1件だけ選択してください。");return;}
                if(pageName=="memo"){using(var f=new ProgressMemo(SelectedTasks().Single()))Inside.Show(f,this);}
                else if(pageName=="new" || pageName=="handoff"){
                    string first=WorkAi.Current.Default;
                    bool studio=true;
                    if(pageName=="new" && WorkAi.Known(first)){
                        using(var w=new WorkChat(first==WorkAi.Copilot,"",OnQuota))studio=Inside.Show(w,this)==DialogResult.Retry;
                    }
                    if(studio)using(var panel=new Studio(()=>data,OnQuota,pageName=="handoff"?SelectedTasks().FirstOrDefault():null,""))Inside.Show(panel,this);
                }
                else if(pageName=="money")FinancePlus.Open(this,data);
                else if(pageName=="results"){using(var panel=new Outbox(()=>data,OnQuota))Inside.Show(panel,this);}
                else if(pageName=="search")FindPrompts.Open(this,data,query.Text,(r,t)=>{using(var panel=new Studio(()=>data,OnQuota,r,t))Inside.Show(panel,this);});
                else if(pageName=="files")Artifacts.Open(this,data,query.Text.Trim());
                else if(pageName=="team")MemberDialogFlow("settings","","");
                else if(pageName=="notice"){using(var panel=new NoticePrefs())Inside.Show(panel,this);}
                else if(pageName=="alert"){ResetFilters();mode.SelectedIndex=1;return;}
                else if(pageName=="selected"){
                    if(SelectedTasks().Count==0){Warn("タスクを選択してください。");return;}
                    mode.SelectedIndex=4;return;
                }
                Scan();
            }catch{Inside.Say(this,"作業画面を開けません。保存先や画面設定を確認してください。","作業ツール");}
        }
        void LayoutUi()
        {
            if(!ready || WindowState==FormWindowState.Minimized)return;
            LayoutShell();
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);LayoutUi();}
        void SetupGrid()
        {
            grid.AutoGenerateColumns=false; grid.VirtualMode=true; grid.ReadOnly=true; grid.AllowUserToAddRows=false;
            grid.ShowCellToolTips=!mask.Checked;
            grid.AllowUserToDeleteRows=false;grid.AllowUserToResizeRows=false;grid.RowHeadersVisible=false;grid.MultiSelect=true;
            var commands=new ContextMenuStrip();
            commands.Items.Add("選択したタスクだけを表示",null,(s,e)=>Navigate("selected"));
            commands.Items.Add("進捗メモ",null,(s,e)=>Navigate("memo"));
            commands.Items.Add("別の AI に引き継ぐ",null,(s,e)=>Navigate("handoff"));
            commands.Items.Add("横断検索",null,(s,e)=>Navigate("search"));
            commands.Items.Add("実行結果を開く",null,(s,e)=>Navigate("results"));
            grid.CellMouseDown+=(s,e)=>{
                if(e.Button==MouseButtons.Right && e.RowIndex>=0 && !grid.Rows[e.RowIndex].Selected){
                    grid.ClearSelection();grid.CurrentCell=grid[0,e.RowIndex];grid.Rows[e.RowIndex].Selected=true;
                }
            };
            commands.Items.Add(new ToolStripSeparator());
            var readAll=new ToolStripMenuItem("読み上げの対象に画面外の行も含める"){
                CheckOnClick=true,Checked=grid.FullRowTree};
            readAll.CheckedChanged+=delegate{grid.UseFullTree(readAll.Checked);};
            commands.Items.Add(readAll);
            grid.ContextMenuStrip=commands;
            grid.BorderStyle=BorderStyle.None;grid.BackgroundColor=Color.White;grid.GridColor=line;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;grid.ColumnHeadersHeight=D(34);
            grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.FromArgb(226,235,242),ForeColor=ink,Font=bold,Padding=new Padding(D(6),0,0,0),SelectionBackColor=line};
            grid.DefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.White,ForeColor=ink,SelectionBackColor=Color.FromArgb(235,235,255),SelectionForeColor=ink,Font=Font,Padding=new Padding(D(6),0,D(4),0)};
            grid.AlternatingRowsDefaultCellStyle.BackColor=Color.White;
            grid.RowTemplate.Height=D(33);grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            int i=0;int[] sizes={127,185,84,200,176,127,132,143,99};
            foreach(string name in new[]{"AI","担当 / モデル","稼働","作業内容・会話名","観測内容","最終記録","プロジェクト","確認事項","思考力"})
            {
                var col=new DataGridViewTextBoxColumn {HeaderText=name,Width=D(sizes[i]),MinimumWidth=D(70),SortMode=DataGridViewColumnSortMode.Programmatic};
                if(i==3){col.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;col.MinimumWidth=D(175);}
                grid.Columns.Add(col);i++;
            }
            grid.Columns[6].DisplayIndex=3;
            grid.Columns[7].DisplayIndex=5;
            grid.Columns[3].MinimumWidth=D(145);
            grid.AccessibleName="セッション一覧とタスク管理";
            grid.CellValueNeeded+=(s,e)=>{if(e.RowIndex>=0 && e.RowIndex<view.Count)e.Value=Cell(view[e.RowIndex],e.ColumnIndex);};
            grid.CellFormatting+=(s,e)=>{
                if(e.RowIndex<0 || e.RowIndex>=view.Count)return;
                if(e.ColumnIndex==2){
                    var v=view[e.RowIndex].State;
                    e.CellStyle.Font=bold;e.CellStyle.ForeColor=e.CellStyle.SelectionForeColor=v=="作業中"?teal:
                        v=="要確認" || v=="中断"?Color.FromArgb(174,81,12):v=="完了"?Color.FromArgb(37,87,156):muted;
                }
                if(e.ColumnIndex==1 || e.ColumnIndex==8){
                    var r=view[e.RowIndex];
                    e.CellStyle.Font=small;
                    if(!mask.Checked && e.ColumnIndex==8 && r.Effort!="")
                        e.CellStyle.ForeColor=e.CellStyle.SelectionForeColor=ink;
                }else if(e.ColumnIndex>=4)e.CellStyle.ForeColor=muted;
            };
            grid.CellToolTipTextNeeded+=(s,e)=>{if(e.RowIndex>=0 && e.RowIndex<view.Count)e.ToolTipText=Details(view[e.RowIndex]);};
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0 && e.RowIndex<view.Count && !mask.Checked)Inside.Say(this,Details(view[e.RowIndex]),"作業の詳細");};
            SetListOrder(UpdatedColumn,true);
            grid.ColumnHeaderMouseClick+=(s,e)=>SortByColumn(e.ColumnIndex);
            grid.CurrentCellChanged+=(s,e)=>{if(!updating) ShowNote();};
        }
        void SetListOrder(int column,bool newestFirst){
            sort=column;descending=newestFirst;
            foreach(DataGridViewColumn c in grid.Columns)c.HeaderCell.SortGlyphDirection=SortOrder.None;
            grid.Columns[sort].HeaderCell.SortGlyphDirection=descending?SortOrder.Descending:SortOrder.Ascending;
        }
        void SortByColumn(int column){
            if(column<0 || column>=grid.Columns.Count)return;
            SetListOrder(column,sort==column?!descending:column==UpdatedColumn);
            Filter();
            if(grid.RowCount>0)grid.FirstDisplayedScrollingRowIndex=0;
        }
        string Cell(Row r,int i)
        {
            switch(i)
            {
                case 0:return TeamGrid.HomeName(r.WorkProvider)+(data.Children.Contains(r.Key)?"  / 子":"");
                case 1:
                    if(mask.Checked || String.IsNullOrEmpty(r.Model))return "—";
                    string family=Antigravity.Family(r);
                    return (family!=""?family:r.Model)+(Row.FromSetting(r.ModelSource)?" ※":"");
                case 8:return mask.Checked || r.Effort==""?"—":r.EffortName+(Row.FromSetting(r.EffortSource)?" ※":"");
                case 2:return r.State;
                case 3:return mask.Checked?"非表示":r.Title;
                case 6:return mask.Checked?"—":String.IsNullOrEmpty(Desk.Project(r))?"—":Desk.Project(r);
                case 7:return Attention(r);
                case 4:
                    if(mask.Checked)return "—";
                    if((r.Detail??"").StartsWith("本人指定"))return r.Detail;
                    int n=(r.Detail??"").IndexOf("会話の文脈残り",StringComparison.Ordinal);
                    if(n>=0)return r.Detail.Substring(n).Split('/')[0].Replace("会話の文脈残り","文脈残").Trim()+" tokens";
                    return data.Live.Contains(r.Key)?"起動を確認":r.Detail;
                default:return TimeText(r.Utc);
            }
        }
        static string ModelDetails(Row r)
        {
            string model=String.IsNullOrEmpty(r.Model)?"記録なし":r.Model+
                (String.IsNullOrEmpty(r.ModelSource)?"":"（"+r.ModelSource+"）");
            string family=Antigravity.Family(r);
            if(family!="")model=family+"  /  "+model;
            string effort=r.Effort==""?"記録なし":r.EffortName+
                (String.IsNullOrEmpty(r.EffortSource)?"":"（"+r.EffortSource+"）");
            bool settings=(!String.IsNullOrEmpty(r.Model) && Row.FromSetting(r.ModelSource)) ||
                (r.Effort!="" && Row.FromSetting(r.EffortSource));
            return "モデル　"+model+"\n思考力　"+effort+
                (settings?"\n※ 保存された設定です。実際の応答と異なる場合があります。":"");
        }
        string Details(Row r)
        {
            string name=r.WorkProvider==r.Provider?r.Provider:r.WorkProvider+"（"+r.Provider+" 経由）";
            return name+"   "+r.State+"   "+TimeText(r.Utc)+(mask.Checked?"":"\n"+r.Title+"\n"+ModelDetails(r)+"\nプロジェクト　"+Cell(r,6)+"　　確認事項　"+Cell(r,7)+"\n"+r.Detail+"\nID   "+r.Id);
        }
        void ShowNote()
        {
            int i=grid.CurrentCellAddress.Y;
            if(Desk.Failed || Dispatch.Failed || Dispatch.Unsaved){note.Text="設定または実行履歴の保存に問題があります。";return;}
            note.Text=i<0 || i>=view.Count || mask.Checked?"行を選んで「詳細を見る」を押します。":
                view[i].Provider+"   ・   "+view[i].Detail;
        }
        string SelectedProvider { get { return provider.SelectedIndex<=0 ? "" : provider.Text; } }
        void ShowHistory()
        {
            if(!Enabled)return;
            ClearMembers();try{using(var panel=new PromptCenter(()=>data,mask.Checked))Inside.Show(panel,this);}finally{RefreshMembers();}
        }
        void Edit()
        {
            if(mask.Checked && Inside.Say(this,"編集画面には保存した作業名とモデルが表示されます。開きますか？","内容を隠す",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            ClearMembers();try{using(var f=new Editor(data,SelectedProvider,()=>data))
                if(Inside.Show(f,this)==DialogResult.OK){pendingProvider=f.SavedProvider;mode.SelectedIndex=0;scope.SelectedIndex=0;state.SelectedIndex=0;query.Clear();Scan();}}finally{RefreshMembers();}
        }
        void OnQuota()
        {
            try{if(!IsDisposed && IsHandleCreated)BeginInvoke((Action)delegate{if(!IsDisposed && !quit)Scan();});}
            catch(InvalidOperationException){}
        }
        void PeriodicUsage()
        {
            if(quit || IsDisposed)return;
            if(UsageSchedule.Continuous){
                OrgSync.Tick();duetFeed.Tick(false);links.Poll(false,OnQuota);accounts.Poll(false,OnPersonal);
                if(!reader.IsBusy)Scan();
            }else if(usageSchedule.Take(DateTime.Now))RefreshAll();
            else if(Interlocked.Exchange(ref maintaining,1)==0){
                // Stop and expiry processing must remain independent of collection.
                ThreadPool.QueueUserWorkItem(delegate{
                    try{AutoShare.Tick(null);MailRelay.Local.Tick(null);}
                    finally{Interlocked.Exchange(ref maintaining,0);}
                });
            }
        }
        void RefreshAll()
        {
            if(quit || IsDisposed)return;
            if(UsageSchedule.Continuous){
                if(loading)OrgSync.Tick();
                else MailRelay.Local.Tick(data,true);
            }else{
                requestedAt=DateTime.Now;
                OrgSync.RefreshConnected();
                usageSchedule.Request();
            }
            duetFeed.Tick(true);
            if(UsageSchedule.Continuous)RefreshMembers();
            links.Poll(true,OnQuota);accounts.Poll(true,OnPersonal,!UsageSchedule.Continuous);
            Scan();
        }
        void Configure()
        {
            using(var f=new Connections(links.All.Select(x=>x.Name).ToArray(),links.All.Select(x=>x.Enabled).ToArray(),links.All.Select(x=>x.Status).ToArray(),OnQuota,mask.Checked,links.MuseSource))
            {
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                try{links.Set(f.Selected,f.CodexLive,f.MuseEnabled);RefreshAll();}
                catch{Inside.Say(this,"設定を保存できません。保存先のアクセス権を確認してください。");}
            }
        }
        internal void Scan()
        {
            if(reader.IsBusy){again=true;return;}
            refresh.Enabled=false; refresh.Text="更新中";
            reader.RunWorkerAsync(usageSchedule.BeginRead(UsageSchedule.Continuous,links.Busy));
        }
        internal void Present(Snapshot result)
        {
            var old=loading?prefs.Provider:SelectedProvider;
            var workProviders=result.WorkProviders;
            if(pendingProvider!=null && (pendingProvider=="" || workProviders.Contains(pendingProvider)))
            {
                old=pendingProvider;team.Page=team.PageFor(old,result);
                pendingProvider=null;
            }
            updating=true;data=result;
            if(!provider.Items.Cast<string>().Skip(1).SequenceEqual(workProviders)){
                provider.BeginUpdate();
                try{provider.Items.Clear();provider.Items.Add("すべての AI");provider.Items.AddRange(workProviders.ToArray());}
                finally{provider.EndUpdate();}
                LayoutUi();
            }
            provider.SelectedIndex=1+workProviders.IndexOf(old);
            if(loading && provider.SelectedIndex>0)team.Page=team.PageFor(old,result);
            loading=false; updating=false;
            var nowUtc=DateTime.UtcNow;
            var alert=watch.Step(data,Desk.Current,nowUtc);
            if(Desk.Silent(Desk.Current,DateTime.Now.Hour))pendingNotice="";
            else if(alert!="")pendingNotice=pendingNotice==""?alert:"複数のタスク・利用枠に変化があります。";
            if(pendingNotice!="" && tray.Visible && nowUtc>=nextNotice){
                try{tray.ShowBalloonTip(4500,"AI Usage Bar Sessions",pendingNotice,ToolTipIcon.Info);}catch{}
                pendingNotice="";nextNotice=nowUtc.AddSeconds(45);
            }
            SyncTeam();
            ApplyFilter(true);
            string tip="作業中 "+data.WorkRows.Count(x=>x.State=="作業中")+"   要確認 "+data.WorkRows.Count(x=>x.State=="要確認");
            foreach(string source in Feeds.QuotaSources)
            {
                var q=data.Quotas.FirstOrDefault(x=>x.Provider==source);
                if(q!=null)tip+="\n"+(source=="Claude Code"?"Claude":source)+" "+q.DisplayLabel+" "+q.Percent;
            }
            if(tip.Length>63)
            {
                var parts=new List<string>();
                foreach(string source in Feeds.QuotaSources)
                {
                    var q=data.Quotas.FirstOrDefault(x=>x.Provider==source);
                    string tag=source=="Claude Code"?"Claude":source=="Antigravity"?"AG":source;
                    if(q!=null)parts.Add(tag+q.Percent);
                }
                tip=String.Join(" ",parts);
            }
            var autoStatus=AutoShare.Active==0?"":AutoShare.Active<0?"共有設定を要確認":"自動共有中 "+AutoShare.Active+" 件";
            if(autoStatus!="")tip=autoStatus+"  ・  "+tip;
            // The old percentages may already have reset between scheduled checks.
            string scheduled=requestedAt==default(DateTime)?"更新は 9時・18時":"前回照会 "+requestedAt.ToString("MM/dd HH:mm");
            if(!UsageSchedule.Continuous)tip=scheduled+"  ・  今すぐ確認は右クリック → 今すぐ更新";
            tray.Text=tip.Length<=63?tip:tip.Substring(0,60)+"…";
            subtitle.Text=(data.Errors>0?"一部取得できません":UsageSchedule.Continuous?"自動更新  "+data.Loaded.ToString("HH:mm:ss"):scheduled)+(autoStatus==""?"":"   "+autoStatus);
            tips.SetToolTip(subtitle,(UsageSchedule.Continuous?"作業は10秒ごと、連携した AI の残量はサービスごとに確認します。Codex は約2分、Muse は約4分ごとです。":
                "起動中はこの PC の時刻で毎日 9 時と 18 時に自動更新します。表示は前回確認時の値です。期限切れや未取得のときは「更新」か F5 を押してください。")+(data.Errors>0?" 読み取れなかった記録 "+data.Errors+"件":""));
        }
        internal void Filter(){ApplyFilter(false);}
        void ApplyFilter(bool refreshData)
        {
            if(!ready || updating)return;
            searchDelay.Stop();
            var name=SelectedProvider;var status=state.SelectedIndex>0?state.Text:"";
            if(team.LocalFilter!=name){team.LocalFilter=name;team.Rebuild();}
            var text=query.Text.Trim();
            var now=DateTime.UtcNow;
            int limit=scope.SelectedIndex, taskMode=mask.Checked?0:mode.SelectedIndex;
            bool includeChildren=children.Checked;
            bool recent=sort==UpdatedColumn && descending;
            var source=recent?data.OrderedRows:data.WorkRows;
            var matches=source.Where(x=>
                (includeChildren || !data.Children.Contains(x.Key)) &&
                (limit==0 || limit==1 && (data.Live.Contains(x.Key) || x.State=="作業中") ||
                limit==2 && x.Utc>now.AddDays(-1) || limit==3 && x.Utc>now.AddDays(-7) || limit==4 && data.Live.Contains(x.Key)) &&
                TaskMatch(x,taskMode) && (text=="" || (x.WorkProvider+" "+x.Provider+" "+x.Id+" "+x.Title+" "+x.Model+" "+Antigravity.SearchTerms(x)+" "+x.EffortName+" "+x.Effort+" "+x.Detail+" "+Desk.Project(x)+" "+Attention(x)).IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0));
            var rows=SelectWork(matches,name,status);
            if(sort==UpdatedColumn){
                if(!recent)rows=Snapshot.ByUpdated(rows,false);
            }else rows=(descending?rows.OrderByDescending(x=>Cell(x,sort)):rows.OrderBy(x=>Cell(x,sort))).ToList();
            updating=true;
            try{BindView(rows,refreshData);}finally{updating=false;}
            grid.Invalidate();UpdateActions();
            empty.Visible=view.Count==0;
            RefreshTabs();
            ShowNote();
        }
        // Keep the underlying form and draft intact. A protocol activation can
        // open a preview but must never dismiss a confirmation or grant consent.
        void CheckInvitation(bool requested)
        {
            if(!Enabled || loading || !Visible || quit || afterPages!=null || pages.Count>=14)return;
            MailHub hub=null;
            bool pending=InviteLink.HasPending;
            if(InPage){
                if(pages.Any(f=>f.Busy || f.Editor is MailConsent))return;
                var frame=pages.Peek();
                var editor=frame.Editor;
                if(editor.IsDisposed || editor.Disposing || !editor.Visible || editor.DialogResult!=DialogResult.None)return;
                hub=editor as MailHub;
                bool direct=!mask.Checked && (editor is GettingStarted || (hub!=null && hub.CanOpenInvitation));
                bool draft=!mask.Checked && (editor is Studio || editor is ProgressMemo);
                bool offer=pending && draft && !requested;
                if(frame.Invitation.Visible!=offer){frame.Invitation.Visible=offer;PageLayout(frame);}
                frame.Help.Text=!pending || direct || requested?PageHelp(editor):
                    mask.Checked?"ホームで「内容を隠す」を解除し、招待を開き直してください。":
                    draft?"招待が届きました。編集中の内容は残ります。":"招待が届きました。今の操作を終えてから確認できます。";
                if(!direct && !(draft && requested))return;
            }
            if(!pending && !requested)return;
            string value=InviteLink.Take();
            if(value==""){
                // The encrypted handoff slot expires in five minutes. The email
                // may still be valid. Do not loop on an inaccessible file.
                if(!InviteLink.HasPending)Inside.Say(this,"メールの招待リンクをもう一度開いてください。","共有の招待");
                return;
            }
            if(mask.Checked){Inside.Say(this,"「内容を隠す」を解除して、招待リンクをもう一度開いてください。","共有の招待");return;}
            if(hub!=null)hub.OpenInvitation(value);
            else using(var form=new MailConsent(value,()=>data))Inside.Show(form,this);
            RefreshMembers();
        }
        internal void Reveal()
        {
            CloseMini();
            bool hidden=!Visible;
            Show();if(hidden || WindowState==FormWindowState.Minimized)WindowState=restoreMax?FormWindowState.Maximized:FormWindowState.Normal;Activate();BringToFront();
            if(UsageSchedule.Continuous && data.Loaded<DateTime.Now.AddSeconds(-8) && !reader.IsBusy)Scan();
        }
        void Remember()
        {
            prefs.Width=WindowState==FormWindowState.Normal?Width:RestoreBounds.Width;
            prefs.Height=WindowState==FormWindowState.Normal?Height:RestoreBounds.Height;
            prefs.Mask=mask.Checked;prefs.NoChild=!children.Checked;
            if(!loading){prefs.Scope=scope.SelectedIndex;prefs.State=state.SelectedIndex;prefs.Provider=SelectedProvider;}
            if(WindowState!=FormWindowState.Minimized)restoreMax=WindowState==FormWindowState.Maximized;
            prefs.Max=restoreMax;prefs.Save();
        }
        internal void Conceal(){Remember();Hide();}
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(!quit && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Conceal();return;}
            OrgSync.Stop();
            if(mini!=null&&!mini.IsDisposed)mini.Close();Remember();tray.Visible=false;base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){resumeList.Dispose();searchDelay.Dispose();queued=null;}
            if(disposing && duetFeed!=null)duetFeed.Dispose();
            if(disposing){if(Inside.Shell==this)Inside.Shell=null;sectionFace.Dispose();navFace.Dispose();brandFace.Dispose();capFace.Dispose();memberTimer.Dispose();pulse.Dispose();periodic.Dispose();tray.Dispose();menu.Dispose();tips.Dispose();reader.Dispose();bold.Dispose();small.Dispose();big.Dispose();}
            base.Dispose(disposing);
        }
    }
}
