using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UsageSessions
{
    // One visible top-level window. Pages keep their existing form-level validation,
    // lifecycle, timers and DialogResult semantics, including nested review steps.
    internal static class Inside
    {
        [ThreadStatic] internal static Window Shell;
        internal static DialogResult Show(Form page,IWin32Window parent) {
            if(Shell==null || Shell.IsDisposed || Shell.quit)return DialogResult.Cancel;
            return Shell.PushPage(page);
        }
        internal static DialogResult Say(string body) { return Say(null,body); }
        internal static DialogResult Say(IWin32Window owner,string body,string caption="お知らせ",
            MessageBoxButtons buttons=MessageBoxButtons.OK,MessageBoxIcon icon=MessageBoxIcon.Information,
            MessageBoxDefaultButton start=MessageBoxDefaultButton.Button1)
        {
            using(var page=new Question(caption,body,buttons,icon))return Show(page,owner);
        }
        internal static DialogResult Show(CommonDialog picker,IWin32Window parent) {
            using(var page=new LocalPicker(picker))return Show(page,parent);
        }
    }

    internal sealed class Question : ShareForm
    {
        internal Question(string title,string text,MessageBoxButtons kind,MessageBoxIcon icon)
            :base(title,604,HeightFor(text))
        {
            int height=HeightFor(text);
            bool ask=kind!=MessageBoxButtons.OK;
            var tag=L(ask?"確認してください":icon==MessageBoxIcon.Warning?"ここを確認":"お知らせ",26,15,545,25,Strong);
            tag.ForeColor=ask?Color.FromArgb(154,75,16):Teal;
            L(title,24,42,555,39,Heading);
            var body=BodyBox("内容",26,94,551,height-176);
            body.BorderStyle=BorderStyle.None;body.Font=new Font(Font.FontFamily,11);
            body.Text=(text??"").Replace("\r\n","\n").Replace("\n","\r\n");
            body.Select(0,0);
            bool yes=kind==MessageBoxButtons.YesNo;
            bool mail=ask && text!=null && text.Contains("招待メール") && text.Contains("送信");
            var ok=B(ask?(mail?"この宛先に送る":yes?"はい":"続ける"):"わかりました",414,height-59,162,
                ()=>{DialogResult=yes?DialogResult.Yes:DialogResult.OK;},true);
            if(ask) {
                var back=B("やめる",268,height-59,133,()=>{DialogResult=yes?DialogResult.No:DialogResult.Cancel;});
                CancelButton=back;Shown+=delegate{back.Focus();};
            }else {CancelButton=ok;Shown+=delegate{ok.Focus();};}
        }
        static int HeightFor(string text) {
            int n=(text??"").Split('\n').Sum(l=>1+l.Length/32);
            return Math.Max(260,Math.Min(510,190+n*26));
        }
    }
    internal sealed partial class Window
    {
        sealed class FramePage
        {
            internal Form Editor;
            internal Panel View;
            internal Button Back,Home,Invitation;
            internal Label Label,Help;
            internal Panel Container;
            internal Control Previous;
            internal bool Busy;
        }
        readonly Stack<FramePage> pages=new Stack<FramePage>();
        internal bool InPage {get{return pages.Count!=0;}}
        [DllImport("user32.dll")]
        static extern uint MsgWaitForMultipleObjectsEx(uint count,IntPtr handles,uint ms,uint wakeMask,uint flags);
        static string PageHelp(Form f) {
            if(f is DuetPage)return "同じ行の Claude と同じアカウント・組織を選んでください。";
            if(f is Question)return "内容を読んでから選んでください。";
            if(f is MailHub)return "共有は相手が許可してから始まります。";
            if(f is WorkChat)return "ブラウザーでアカウントを確認します。";
            if(f is WorkAdmin)return "会社の集計と個人の記録は別々です。";
            if(f is OrgDashboard)return "管理者が許可した組織の直近 28 日を確認できます。";
            if(f is OrgSetup)return "管理者が許可したアプリを使ってください。";
            if(f is OrgLogin)return "会社で許可されたアカウントをご利用ください。";
            if(f is OrgMembers)return "メンバーの明細は保存や共有の対象外です。";
            if(f is Connections)return "下にスクロールすると「保存して再確認」があります。";
            if(f is ProfilePage)return "ログイン先のアカウントを確認して、公式画面で許可してください。";
            if(f is PersonalEditor)return "01 は今の接続です。02 から 10 に自分の別の AI を追加できます。";
            if(f is QuotaReport)return "次に使えるようになる時刻も確認できます。";
            if(f is Editor)return "自動で見つからない AI も追加できます。";
            if(f is NoticePrefs)return "通知を受け取る時間と種類を選べます。";
            if(f is GettingStarted)return "「ホーム」で一覧に戻れます。ガイドは何度でも開けます。";
            if(f is Studio)return "確認するまで依頼は送られません。";
            return "前の画面に戻るには「戻る」を押します。";
        }
        void PageLayout(FramePage p){
            if(p==null || p.Container.IsDisposed)return;
            int w=p.Container.ClientSize.Width,h=p.Container.ClientSize.Height;
            p.Back.SetBounds(D(18),D(15),D(100),D(36));
            p.Home.SetBounds(w-D(132),D(15),D(114),D(36));
            p.Invitation.SetBounds(w-D(289),D(15),D(147),D(36));
            int labelWidth=Math.Max(D(60),w-D(p.Invitation.Visible?437:280));
            p.Label.SetBounds(D(134),D(7),labelWidth,D(28));
            p.Help.SetBounds(D(135),D(34),labelWidth,D(22));
            p.View.SetBounds(0,D(66),w,Math.Max(1,h-D(66)));
            int x=Math.Max(0,(p.View.ClientSize.Width-p.Editor.Width)/2);
            int y=Math.Max(0,Math.Min(D(42),(p.View.ClientSize.Height-p.Editor.Height)/4));
            var off=p.View.AutoScrollPosition;
            p.Editor.Location=new Point(off.X+x,off.Y+y);
        }
        void ClosePage() {
            if(!InPage)return;
            var frame=pages.Peek();
            if(frame.Busy || frame.Editor.IsDisposed)return;
            frame.Busy=true;
            try{frame.Editor.Close();}
            finally{frame.Busy=false;}
        }
        Action afterPages;
        void ReturnThen(Action nextAction){
            if(!InPage){if(nextAction!=null)nextAction();return;}
            if(pages.Peek().Busy)return;
            afterPages=nextAction??delegate{};
            ClosePage();
            if(InPage && !pages.Peek().Editor.IsDisposed)afterPages=null;
        }
        internal DialogResult PushPage(Form page)
        {
            if(IsDisposed || quit || page==null || page.IsDisposed || pages.Count>=14)return DialogResult.Cancel;
            var prior=InPage?pages.Peek():null;
            var frame=new FramePage{Editor=page,Previous=prior==null?ActiveControl:prior.Editor.ActiveControl};
            var content=new Panel{BackColor=pale,AccessibleName=page.Text};
            var viewport=new Panel{AutoScroll=true,BackColor=Color.White,TabStop=false};
            var original=page.ClientSize;
            var min=page.AutoScrollMinSize;
            frame.Container=content;frame.View=viewport;
            frame.Label=new Label{Text=page.Text.Split('|')[0].Trim(),Font=sectionFace,TextAlign=ContentAlignment.MiddleLeft,
                ForeColor=ink,AutoEllipsis=true,UseMnemonic=false};
            frame.Help=new Label{Text=PageHelp(page),Font=small,ForeColor=muted,TextAlign=ContentAlignment.MiddleLeft};
            frame.Back=PaperButton("戻る","back",ClosePage);
            frame.Home=PaperButton("ホーム","home",()=>ReturnThen(null));
            frame.Home.Visible=true;
            frame.Invitation=PaperButton("招待を確認","team",()=>CheckInvitation(true));
            frame.Invitation.Visible=false;
            content.Controls.AddRange(new Control[]{frame.Back,frame.Home,frame.Invitation,frame.Label,frame.Help,viewport});
            page.StartPosition=FormStartPosition.Manual;
            page.TopLevel=false;page.FormBorderStyle=FormBorderStyle.None;
            page.ClientSize=new Size(Math.Max(original.Width,min.Width+(min.Width>0?D(6):0)),
                                     Math.Max(original.Height,min.Height+(min.Height>0?D(5):0)));
            viewport.Controls.Add(page);
            content.Resize+=delegate{PageLayout(frame);};
            bool closed=false;
            DialogResult answer=DialogResult.Cancel;
            page.FormClosed+=delegate{
                closed=true;
                if(page.DialogResult!=DialogResult.None)answer=page.DialogResult;
            };
            pages.Push(frame);
            try{
                SuspendLayout();
                try{
                    Controls.Add(content);
                    content.BringToFront();
                    if(prior!=null)prior.Container.Visible=false;
                    else home.Visible=false;
                    LayoutUi();
                    PageLayout(frame);
                }finally{ResumeLayout(true);}
                try{page.Show();}catch(ObjectDisposedException){if(!closed && !page.IsDisposed)throw;}
                if(!closed && !page.IsDisposed){
                    PageLayout(frame);
                    if(page.ActiveControl!=null)page.ActiveControl.Focus();
                    viewport.AutoScrollPosition=Point.Empty;
                }
                // The parent is hidden and its actions are guarded while this page
                // is open. Wait on the Win32 input queue so timers, painting and
                // async callbacks continue without spinning or adding a new HWND dialog.
                while(!closed && !page.IsDisposed && !IsDisposed && !quit){
                    if(page.DialogResult!=DialogResult.None) {
                        var chosen=page.DialogResult;
                        page.Close();
                        if(closed || page.IsDisposed){answer=chosen;break;}
                        page.DialogResult=DialogResult.None;
                    }
                    if(!closed && !page.IsDisposed){
                        MsgWaitForMultipleObjectsEx(0,IntPtr.Zero,100,0x04FF,4);
                        Application.DoEvents();
                    }
                }
                return answer;
            }
            finally{
                pages.Pop();
                if(!page.IsDisposed)viewport.Controls.Remove(page);
                content.Dispose();
                if(!IsDisposed && !Disposing && !quit){
                    if(prior==null)home.Visible=true;
                    else prior.Container.Visible=true;
                    LayoutUi();
                    if(frame.Previous!=null && frame.Previous.CanFocus)frame.Previous.Focus();
                    if(afterPages!=null){
                        if(prior!=null){
                            if(!prior.Busy){
                                ClosePage();
                                if(!prior.Editor.IsDisposed)afterPages=null;
                            }
                        }else{
                            var run=afterPages;afterPages=null;
                            BeginInvoke(run);
                        }
                    }
                }
            }
        }
        // Escape cancels the visible step; it must never send an invitation or start a job.
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
            if(InPage && keyData==Keys.Escape){
                var focused=pages.Peek().Editor.ActiveControl as ComboBox;
                if(focused!=null && focused.DroppedDown)return base.ProcessCmdKey(ref msg,keyData);
                ClosePage();return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
    }
}
