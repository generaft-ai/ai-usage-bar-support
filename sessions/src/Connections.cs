using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class Connections : Form
    {
        const string KimiHelp="https://github.com/MoonshotAI/kimi-code";
        const string AgyHelp="https://antigravity.google/docs/cli/commands/usage/";
        static readonly Color Ink=Color.FromArgb(32,40,68), Muted=Color.FromArgb(88,101,132),
            Teal=Color.FromArgb(81,73,216), Line=Color.FromArgb(210,224,233);
        readonly CheckBox[] boxes=new CheckBox[5];
        readonly CheckBox web=new CheckBox();
        readonly CheckBox duet=new CheckBox();
        readonly CheckBox codexLive=new CheckBox();
        readonly CheckBox muse=new CheckBox();
        readonly Font emphasis, small, heading;
        readonly ToolTip tips=new ToolTip { AutoPopDelay=15000 };
        internal bool[] Selected { get { return boxes.Select(b=>b.Checked).Concat(new[]{web.Checked && boxes[0].Checked,duet.Checked && boxes[0].Checked}).ToArray(); } }
        internal bool CodexLive { get { return codexLive.Checked; } }
        internal bool MuseEnabled { get { return muse.Checked; } }

        internal Connections(string[] names,bool[] enabled,string[] statuses,Action refresh=null,bool masked=false,AutoQuota.Source museSource=null)
        {
            SuspendLayout();
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
            Font=new Font("Yu Gothic UI",10);
            emphasis=new Font(Font,FontStyle.Bold);
            small=new Font(Font.FontFamily,9.5f);
            heading=new Font(Font.FontFamily,14,FontStyle.Bold);
            Text="AI をつなぐ";
            ClientSize=new Size(580,650);
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=MinimizeBox=ShowInTaskbar=false;
            BackColor=Color.FromArgb(255,255,255);
            ForeColor=Ink;
            AutoScroll=true;

            LabelText(this,Text,heading,Ink,18,8,544,33);
            LabelText(this,"会社の AI への依頼はこちら。管理者の自動連携は「組織の使用量」から。",small,Muted,18,39,544,25);
            var ms=ButtonFor(this,"Microsoft 365 Copilot",18,68,188,false);
            var gem=ButtonFor(this,"Gemini",214,68,130,false);
            var admin=ButtonFor(this,"組織の使用量",352,68,210,false);
            ms.Click+=delegate{WorkChat.ShowFor(this,true,"",refresh);};
            gem.Click+=delegate{WorkChat.ShowFor(this,false,"",refresh);};
            admin.Click+=delegate{WorkAdmin.ShowFor(this);};
            ms.Enabled=gem.Enabled=admin.Enabled=!masked;
            LabelText(this,masked?"会社の AI を開くにはホームで「内容を隠す」を外してください。":"残量の自動確認は以下の AI を選んで「保存して再確認」を押します。",small,Muted,18,107,544,24);
            for(int i=0;i<boxes.Length;i++)
                boxes[i]=Section(i,names[i],enabled[i],statuses[i],132+80*i);
            var saved=AutoQuota.Options.Read();
            Meter(codexLive,saved.CodexLive,533,"Codex 公式の利用枠を自動取得",
                "5時間枠・週間枠の残量とリセット日時を確認",
                "この PC の Codex でログイン中のアカウントに接続します。AI に質問は送りません。オフでもローカル履歴は確認します。");
            Meter(muse,museSource==null?saved.Muse:museSource.Enabled,561,"Muse の残量・リセットを自動取得",
                museSource!=null && museSource.Enabled?museSource.Status:"Muse の「設定 → 一般」を開いてください",
                "Muse の「設定 → 一般」を開き、「保存して再確認」を押してください。\nWindows の文字認識で利用状況を読み取ります。画面の保存・送信は行いません。\n取得後は約4分ごとに確認します。前回の値は最大30分間、リセットされた場合はその時点まで表示します。");
            Place(this,new Panel { BackColor=Line },18,589,544,1);
            var cancel=ButtonFor(this,"キャンセル",282,601,113,false);
            var save=ButtonFor(this,"保存して再確認",405,601,157,true);
            cancel.DialogResult=DialogResult.Cancel;
            save.DialogResult=DialogResult.OK;
            CancelButton=cancel;
            AcceptButton=save;
            ResumeLayout(true);
        }

        void Meter(CheckBox box,bool enabled,int y,string title,string status,string hint)
        {
            box.Checked=enabled;
            box.Font=emphasis;
            box.Cursor=Cursors.Hand;
            box.AccessibleName=box.Text=title;
            box.AccessibleDescription=hint;
            tips.SetToolTip(box,hint);
            var marker=new Panel { BackColor=enabled?Teal:Line };
            box.CheckedChanged+=delegate{marker.BackColor=box.Checked?Teal:Line;};
            Place(this,marker,18,y,4,24);
            Place(this,box,33,y,237,24);
            LabelText(this,status,small,Muted,270,y,292,24);
        }
        static void Place(Control owner,Control child,int x,int y,int width,int height)
        {
            child.SetBounds(x,y,width,height);
            child.TabIndex=owner.Controls.Count;
            owner.Controls.Add(child);
        }
        void LabelText(Control owner,string text,Font font,Color color,int x,int y,int width,int height)
        {
            var label=new Label { Text=text, Font=font, ForeColor=color, AutoEllipsis=true,
                TextAlign=ContentAlignment.MiddleLeft, UseMnemonic=false, AccessibleName=text };
            Place(owner,label,x,y,width,height);
            tips.SetToolTip(label,text);
        }
        static Button ButtonFor(Control owner,string text,int x,int y,int width,bool primary)
        {
            var button=new PaintedButton { Text=text, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand,
                BackColor=primary?Teal:Color.White, ForeColor=primary?Color.White:Teal };
            button.FlatAppearance.BorderSize=1;button.FlatAppearance.BorderColor=primary?Teal:Line;
            button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(64,61,185):Color.FromArgb(234,246,247);
            Place(owner,button,x,y,width,36);
            return button;
        }
        CheckBox Section(int index,string name,bool enabled,string status,int y)
        {
            var panel=new Panel { BackColor=Color.White };
            Place(this,panel,18,y,544,79);
            var marker=new Panel { BackColor=enabled?Teal:Line };
            Place(panel,marker,0,0,4,79);
            var box=new CheckBox { Checked=enabled, Font=emphasis, Text=name,
                Cursor=Cursors.Hand, AccessibleName=name+" の利用枠を自動取得" };
            box.CheckedChanged+=delegate { marker.BackColor=box.Checked?Teal:Line; };
            Place(panel,box,15,4,352,24);
            var message=String.IsNullOrWhiteSpace(status)?"未確認":status.Replace('\n',' ').Replace('\r',' ');
            LabelText(panel,message,Font,Ink,14,28,357,23);
            box.AccessibleDescription=message;
            bool login=index==1 && status==Allowance.Login && NoGrokLogin();
            string hint,action;
            switch(index)
            {
                case 0:
                    login=status==Allowance.Login;
                    action=login?"Claude にログイン":"Claude を開く";
                    hint=login?"ブラウザーで公式 CLI にログイン後、「保存して再確認」を押してください。":
                        "初回は Claude Code で連携用フォルダーの信頼確認が必要な場合があります。";
                    break;
                case 1:
                    action=login?"Grok にログイン":"Grok を開く";
                    hint=login?"Grok の案内に従い、ブラウザーでログインしてください。":
                        "Grok のダッシュボードで接続中のアカウントを確認できます。";
                    break;
                case 2:
                    bool installed=!String.IsNullOrEmpty(Kimi.Executable());
                    action=installed?"Kimi CLI を開く":"CLI の導入手順";
                    hint=installed?"会話は Kimi アプリから取得。契約枠は同じアカウントで CLI にログインしてください。":
                        "会話は Kimi アプリから取得。契約枠には公式 Kimi Code CLI が必要です。";
                    break;
                case 3:
                    action="利用枠の見方";
                    hint="Antigravity の公式ツールにログインすると、自動で残りを確認できます。";
                    break;
                default:
                    action="残量キーを設定";
                    hint="API キーで残量を確認します。共同依頼で使うキーとは別です。";
                    break;
            }
            if(index==0)
            {
                web.Font=small;
                web.Text="取得できない時は Web で補完";
                web.Checked=enabled && AutoQuota.Options.Read().ClaudeWeb;
                web.Enabled=box.Checked;
                duet.Font=small;duet.Text="Duet クレジット（この PC）";
                duet.Checked=enabled && AutoQuota.Options.Read().ClaudeDuet;
                duet.Enabled=box.Checked;
                box.CheckedChanged+=delegate{web.Enabled=duet.Enabled=box.Checked;if(!box.Checked)web.Checked=duet.Checked=false;};
                Place(panel,web,15,50,201,25);
                Place(panel,duet,219,50,200,25);
                tips.SetToolTip(duet,"PC 上の表示を読む設定です。アプリを閉じても更新するには、ホームの Duet 列で「＋ 連携」を押します。各行の連携と解除はホームで操作します。");
                tips.SetToolTip(web,"Chrome または Edge で開いた公式ページの表示値のみを使います。CLI と同じアカウントかご確認ください。");
                var link=new LinkLabel {LinkColor=Teal,Text="使用量を開く",Font=small,TextAlign=ContentAlignment.MiddleRight};
                link.LinkClicked+=delegate{try{Web(ClaudeWeb.Page);}catch{Inside.Say(this,"公式ページを開けませんでした。",Text);}};
                Place(panel,link,420,50,108,25);
            }
            else if(index==4){
                var note=new Label {Font=small,ForeColor=Muted,TextAlign=ContentAlignment.MiddleLeft};
                Action update=delegate{note.Text=SakanaLink.Registered?"登録済み ・ ブラウザーを閉じても約 1 分ごとに確認":"キーを登録すると、ブラウザーを閉じても確認できます";};
                Place(panel,note,14,51,390,23);update();
                var link=new LinkLabel{LinkColor=Teal,Text="請求画面を開く",Font=small,TextAlign=ContentAlignment.MiddleRight};
                link.LinkClicked+=delegate{try{Sakana.Open();}catch{Inside.Say(this,"公式ページを開けませんでした。",Text);}};
                Place(panel,link,404,51,124,23);
                var keys=ButtonFor(panel,action,377,10,154,false);
                keys.AccessibleName="Sakana の残量キーを設定";
                tips.SetToolTip(keys,hint);
                keys.Click+=delegate{
                    using(var f=new SakanaKeyForm()){
                        Inside.Show(f,this);update();
                        if(f.Changed && SakanaLink.Registered)box.Checked=true;
                    }
                };
                return box;
            }
            else LabelText(panel,hint,small,Muted,14,51,518,23);
            var open=ButtonFor(panel,action,377,10,154,false);
            open.AccessibleName=name+"  "+action;
            tips.SetToolTip(open,hint);
            open.Click+=delegate { Launch(index,name,login); };
            return box;
        }
        static bool NoGrokLogin()
        {
            var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return !String.IsNullOrEmpty(home) && !File.Exists(Path.Combine(home,".grok","auth.json"));
        }
        static void Web(string url)
        {
            using (Process.Start(new ProcessStartInfo(url) { UseShellExecute=true })) { }
        }
        void Launch(int index,string name,bool login)
        {
            try
            {
                if(index==3) { Web(AgyHelp); return; }
                bool claude=index==0, kimi=index==2;
                string exe=kimi?Kimi.Executable():Allowance.Executable(claude);
                if (String.IsNullOrEmpty(exe) || !Path.IsPathRooted(exe) || !File.Exists(exe) ||
                    !String.Equals(Path.GetExtension(exe),".exe",StringComparison.OrdinalIgnoreCase))
                {
                    if(kimi) { Web(KimiHelp); return; }
                    Inside.Say(this,name+" の実行ファイルが見つかりません。公式 CLI のインストールをご確認ください。",
                        Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
                    return;
                }
                if(claude && login)
                {
                    ClaudeLogin.Run(this,exe,Allowance.DirectoryFor(true));
                    return;
                }
                if (login)
                {
                    if (!NoGrokLogin())
                    {
                        Inside.Say(this,"Grok の認証情報が見つかりました。ログインは行わず、「保存して再確認」をお試しください。",
                            Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
                        return;
                    }
                    if (Inside.Say(this,"Grok の公式 CLI でログインを開始しますか？\nすでにログインしている場合は「やめる」を選んでください。",
                        Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes ||
                        !NoGrokLogin()) return;
                }
                string dir=kimi?Kimi.DirectoryFor():Allowance.DirectoryFor(claude);
                if (String.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir) ||
                    (Directory.CreateDirectory(dir).Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException();
                if(kimi && Directory.GetFileSystemEntries(dir).Length!=0)
                {
                    Inside.Say(this,"Kimi の連携用フォルダーが空ではないため、起動を中止しました。",
                        Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return;
                }
                string args=kimi?"":claude?Allowance.ClaudeArgs:login?"login --device-auth":"dashboard";
                using (Process.Start(new ProcessStartInfo(exe,args) { WorkingDirectory=dir,
                    UseShellExecute=false, CreateNoWindow=false, WindowStyle=ProcessWindowStyle.Normal })) { }
            }
            catch (Exception)
            {
                string hint=index>=3?"ブラウザーの設定をご確認ください。":"公式 CLI と専用フォルダーのアクセス権をご確認ください。";
                Inside.Say(this,name+" を開けませんでした。"+hint,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) { tips.Dispose(); emphasis.Dispose(); small.Dispose(); heading.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
