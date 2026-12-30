using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace UsageSessions
{
    internal static class Invitation
    {
        internal const string Release="https://github.com/generaft-ai/ai-usage-bar-support/releases/tag/sessions-v0.2.0-beta.13.9";
        internal static string Normalize(string code)
        {
            code=(code??"").Trim().ToLowerInvariant();
            if(code!="" && !Regex.IsMatch(code,@"\A[0-9a-f]{32}\z"))throw new FormatException();
            return code;
        }
        internal static string Body(string code)
        {
            if(Normalize(code)=="")throw new FormatException();
            return "AI の利用履歴を一緒に確認しませんか。共有は任意です。\r\n\r\n"+
            "招待コード\r\n"+Normalize(code)+"\r\n\r\n"+
            "Windows 版と手順\r\n"+Release+"\r\n\r\n"+
            "「共有した記録」を開きます。\r\n"+
            "自動更新は「月別の利用状況・料金」→「自動共有の設定」。専用の同期先と項目を選びます。いつでも停止できます。\r\n"+
            "1回なら「自分の履歴・共有」を使います。共有鍵は招待コードと別です。メールや共有先に鍵を書かず、本人確認できる別の安全な経路で受け取ってください。";
        }
        internal static string Gmail(string to,string code)
        {
            to=(to??"").Trim();
            if(to.Length>254 || !Regex.IsMatch(to,@"\A[A-Za-z0-9_.+'-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\z") ||
                new MailAddress(to).Address!=to)throw new FormatException();
            return "https://mail.google.com/mail/?view=cm&fs=1&to="+Uri.EscapeDataString(to)+
                "&su="+Uri.EscapeDataString("AI Usage Bar Sessions への共有のお願い")+"&body="+Uri.EscapeDataString(Body(code));
        }
    }

    internal class ShareForm : Form
    {
        protected static readonly Color Ink=Color.FromArgb(32,40,68),Teal=Color.FromArgb(81,73,216),
            Muted=Color.FromArgb(88,101,132),Paper=Color.FromArgb(255,255,255),Line=Color.FromArgb(221,226,239);
        protected readonly Font Strong,Small,Heading;
        protected readonly float ScaleBy;
        protected int D(int x){return (int)Math.Round(x*ScaleBy);}
        protected ShareForm(string title,int w,int h)
        {
            Text=title;AutoScaleMode=AutoScaleMode.None;
            using(var g=CreateGraphics())ScaleBy=g.DpiX/96f;
            Font=new Font("Yu Gothic UI",10);
            Strong=new Font(Font,FontStyle.Bold);Small=new Font(Font.FontFamily,9.3f);Heading=new Font(Font.FontFamily,15,FontStyle.Bold);
            StartPosition=FormStartPosition.CenterParent;BackColor=Paper;ForeColor=Ink;ShowInTaskbar=false;
            MaximizeBox=MinimizeBox=false;FormBorderStyle=FormBorderStyle.FixedDialog;AutoScroll=true;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(D(w),area.Width-28),Math.Min(D(h),area.Height-55));
            AutoScrollMinSize=new Size(D(w-6),D(h-5));
        }
        protected T Add<T>(T target,int x,int y,int w,int h,string name=null) where T:Control
        {
            target.SetBounds(D(x),D(y),D(w),D(h));target.TabIndex=Controls.Count;
            if(name!=null)target.AccessibleName=name;
            Controls.Add(target);
            return target;
        }
        protected Label L(string text,int x,int y,int w,int h,Font font=null)
        {
            return Add(new Label{Text=text,Font=font??Small,ForeColor=font==null?Muted:Ink,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false},x,y,w,h);
        }
        protected Button B(string text,int x,int y,int w,Action action,bool primary=false)
        {
            var b=Add(new PaintedButton{Text=text,Cursor=Cursors.Hand,BackColor=primary?Teal:Color.White,
                ForeColor=primary?Color.White:Teal,FlatStyle=FlatStyle.Flat},x,y,w,35);
            b.FlatAppearance.BorderSize=1;b.FlatAppearance.BorderColor=primary?Teal:Line;
            if(primary)b.EnabledChanged+=delegate{
                b.BackColor=b.Enabled?Teal:Line;
                b.ForeColor=b.Enabled?Color.White:Muted;
            };
            b.Click+=delegate{action();};return b;
        }
        protected ComboBox Combo(string name,int x,int y,int w)
        {
            return Add(new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,IntegralHeight=false,DropDownHeight=D(260)},x,y,w,28,name);
        }
        protected TextBox BodyBox(string name,int x,int y,int w,int h,bool editable=false)
        {
            return Add(new TextBox{ReadOnly=!editable,Multiline=true,ScrollBars=ScrollBars.Vertical,
                BackColor=Color.White,ForeColor=Ink,WordWrap=true,BorderStyle=BorderStyle.FixedSingle,
                MaxLength=editable?8001:32767},x,y,w,h,name);
        }
        protected DataGridView Table(string name,int x,int y,int w,int h,string[] labels,int[] widths)
        {
            var g=Add(new Sheet{RowHeadersVisible=false,MultiSelect=false,ReadOnly=true,AllowUserToAddRows=false,
                AllowUserToDeleteRows=false,AllowUserToResizeRows=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor=Color.White,GridColor=Line,BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
                AutoGenerateColumns=false,EnableHeadersVisualStyles=false,ShowCellToolTips=false,ClipboardCopyMode=DataGridViewClipboardCopyMode.Disable},x,y,w,h,name);
            g.ColumnHeadersHeight=D(32);g.RowTemplate.Height=D(32);g.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.FromArgb(234,238,248),ForeColor=Ink,Font=Strong,Padding=new Padding(D(5),0,0,0),SelectionBackColor=Line};
            g.DefaultCellStyle=new DataGridViewCellStyle{ForeColor=Ink,BackColor=Color.White,SelectionBackColor=Color.FromArgb(234,233,255),SelectionForeColor=Ink,Padding=new Padding(D(5),0,D(3),0)};
            g.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(249,251,253);
            for(int i=0;i<labels.Length;i++)
                g.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=labels[i],Width=D(Math.Max(widths[i],80)),AutoSizeMode=widths[i]==0?DataGridViewAutoSizeColumnMode.Fill:DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});
            return g;
        }
        protected void Warn(string s){Inside.Say(this,s,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);}
        protected bool Confirm(string s){return Inside.Say(this,s,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
        protected static string Summary(string s){return Feeds.Clean(s,135);}
        protected static string Date(PromptItem p){return p.Utc.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss");}
        protected static string Kind(PromptItem p){return p.Kind=="template"?"定型文":p.Kind=="account"?"自動取得":p.Kind=="billing"?"プラン・料金":p.Kind=="activity"?"会話数":p.Kind=="quota"?"利用枠":p.Kind=="task"?"タスク":p.Kind=="manual"?"本人入力":"送信文";}
        protected static void ShowText(TextBox target,string text)
        {
            text=text.Replace("\r\n","\n").Replace("\n","\r\n");
            if(target.Text==text)return;
            target.Text=text;target.Select(0,0);target.ScrollToCaret();
        }
        protected override void Dispose(bool disposing){if(disposing){Small.Dispose();Heading.Dispose();Strong.Dispose();}base.Dispose(disposing);}
    }

    internal sealed class ShareKeyDialog : ShareForm
    {
        readonly string token;
        readonly Label status;
        internal ShareKeyDialog(string key,string nick):base("この相手専用の共有鍵",630,333)
        {
            token=key;
            L("この相手専用の共有鍵",22,14,542,38,Heading);
            L("相手　"+nick+"　／　確認用の末尾　"+ShareProtection.Fingerprint(token),22,62,582,29,Strong);
            L("本人を確認し、招待メールや共有フォルダーとは別の、安全な経路でのみ渡してください。\nこの鍵を持つ人は共有内容を読んだり作成したりできます。相手ごとに別の鍵を使ってください。",22,97,584,58);
            L("鍵は招待メールに入りません。設定画面で再度この鍵を確認できます。\nコピー後はクリップボードを消してください。ほかのアプリから読み取られる場合があります。",22,157,584,57);
            status=L("",22,216,582,31);
            B("共有鍵をコピー",22,263,198,CopyKey,true);
            B("コピーした鍵を消去",230,263,192,ClearKey);
            B("閉じる",481,263,122,Close);
        }
        void CopyKey()
        {
            try
            {
                var data=new DataObject();
                data.SetText(token,TextDataFormat.UnicodeText);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing",false,new MemoryStream(new byte[4]));
                data.SetData("CanIncludeInClipboardHistory",false,new MemoryStream(new byte[4]));
                data.SetData("CanUploadToCloudClipboard",false,new MemoryStream(new byte[4]));
                Clipboard.SetDataObject(data,true);
                status.Text="共有鍵をコピーしました。安全な経路で相手へ渡し、ここで消去できます。";
            }
            catch{status.Text="コピーできませんでした。もう一度お試しください。";}
        }
        void ClearKey()
        {
            try
            {
                if(Clipboard.GetText(TextDataFormat.UnicodeText)!=token){status.Text="対象の鍵はクリップボードにありません。";return;}
                Clipboard.Clear();status.Text="現在のクリップボードからこの鍵を消去しました。";
            }
            catch{status.Text="クリップボードを確認できませんでした。";}
        }
    }

    internal sealed class MemberDialog : ShareForm
    {
        readonly List<Peer> peers;
        readonly Peer original;
        readonly TextBox name,source,email;
        readonly CheckBox enabled,secure;
        readonly Button showKey;
        string secret;
        readonly Label codeText;
        readonly Button copy,invite;
        string code;
        internal string SelectedName;
        internal MemberDialog(List<Peer> all,Peer existing,bool focusInvite):base("共有メンバーの設定",602,672)
        {
            peers=all;original=existing;
            code=existing==null?"":existing.Invite??"";
            L(existing==null?"共有メンバーを追加":"共有メンバーを編集",22,12,552,34,Heading);
            L("相手が許諾して保存した共有ファイルだけを読みます。登録名はこの PC 内で使います。",22,50,558,26);
            L("表示名",22,88,100,26,Strong);
            name=Add(new TextBox{MaxLength=30,Text=existing==null?"":existing.Name},128,88,445,29,"メンバーの表示名");
            L("Gmail で招待",22,133,270,28,Strong);
            L("送信は Gmail で確定します。宛先・コードはブラウザーの履歴に残る場合があります。",22,161,550,24);
            email=Add(new TextBox{MaxLength=254},22,194,329,28,"招待先のメールアドレス");
            invite=B("Gmail で招待メールを送る",360,190,213,Send,true);
            codeText=L("",22,232,392,36);copy=B("招待コードをコピー",416,232,157,Copy);
            L("受け取り先",22,290,152,26,Strong);
            B("ファイルを選ぶ",219,285,150,PickFile);
            B("共有フォルダーを選ぶ",377,285,196,PickFolder);
            source=Add(new TextBox{ReadOnly=true,BackColor=Color.White,Text=existing==null?"":existing.Folder},22,333,551,30,"受け取り先の場所");
            L("招待だけなら空欄で登録できます。返信で届いたファイルは保存後にここで指定してください。\nフォルダーは相手と自分だけが読める、PC に同期済みの専用の場所を選んでください。",22,367,555,53);
            enabled=Add(new CheckBox{Text="受け取りを有効にする",Checked=existing==null||existing.Enabled,Font=Strong},22,431,534,28);
            L("オフにすると一覧から履歴を外します。元のファイルや送信済みのメールは残ります。",22,464,558,26);
            secret=existing==null || existing.Secret==""?ShareProtection.Generate():existing.Secret;
            secure=Add(new CheckBox{Text="暗号化された共有だけを受け取る",Font=Strong,Checked=existing==null || existing.Secret!=""},22,502,325,30);
            secure.Enabled=existing==null || existing.Secret=="";
            showKey=B("この相手の共有鍵",360,499,213,ShowKey);
            showKey.Enabled=secure.Checked && existing!=null && existing.Secret!="";
            L("新規登録の保存時に表示される共有鍵を、別の安全な経路で渡してください。\n鍵は招待メールに入りません。暗号化を有効にした登録では平文を受け取りません。",22,544,555,46);
            secure.CheckedChanged+=delegate{showKey.Enabled=secure.Checked && existing!=null && existing.Secret!="";};
            B("キャンセル",303,609,123,Close);
            B("登録を保存",436,609,137,()=>Save(false),true);
            UpdateCode();
            if(focusInvite && existing!=null)Shown+=delegate{email.Focus();};
        }
        void ShowKey()
        {
            if(!secure.Checked)return;
            if(original==null || original.Secret!=secret){Warn("登録を保存してから、メンバーの「設定・受け取り先」を開き直してください。");return;}
            using(var dialog=new ShareKeyDialog(secret,original.Name))Inside.Show(dialog,this);
        }
        void UpdateCode()
        {
            codeText.Text=code==""?"招待せず、受け取ったファイルを直接登録することもできます。":"招待コード  "+code;
            copy.Enabled=code!="";
        }
        void Copy(){try{Clipboard.SetText(code);}catch{Warn("コピーできませんでした。");}}
        void PickFile()
        {
            using(var f=new OpenFileDialog{Filter="AI 共有ファイル (*.ai-share.json)|*.ai-share.json",Multiselect=false,CheckFileExists=true,RestoreDirectory=true})
            {
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                try
                {
                    var incoming=Sharing.InviteOf(f.FileName,secure.Checked?secret:"");
                    if(code!="" && code!=incoming){Warn("招待コードが一致しません。相手と共有ファイルを確認してください。");return;}
                    code=incoming;source.Text=f.FileName;UpdateCode();
                }catch{Warn("共有形式か鍵が一致しません。新しい暗号化ファイルは、この登録で発行した鍵が必要です。");}
            }
        }
        void PickFolder()
        {
            using(var f=new FolderBrowserDialog{Description="共有ファイル専用のローカル同期フォルダーを選択",ShowNewFolderButton=true})
                if(Inside.Show(f,this)==DialogResult.OK)source.Text=f.SelectedPath;
        }
        void Send(){Save(true);}
        void Save(bool send)
        {
            var nick=Feeds.Clean(name.Text,30);
            if(nick=="" || peers.Any(p=>p!=original && string.Equals(nick,p.Name,StringComparison.OrdinalIgnoreCase)))
            {Warn("ほかの人と重複しない表示名を入力してください。");name.Focus();return;}
            string url=null;
            if(send)
            {
                if(code=="" && source.Text!="" && !Confirm("招待後は同じコード付きの共有だけを受け取ります。指定済みの単一ファイルは登録から外します。続けますか？"))return;
                string next=code==""?Guid.NewGuid().ToString("N"):code;
                try{url=Invitation.Gmail(email.Text,next);}
                catch{Warn("招待する1人のメールアドレスを入力してください。");email.Focus();return;}
                if(code=="" && source.Text.EndsWith(Sharing.Extension,StringComparison.OrdinalIgnoreCase))source.Clear();
                code=next;UpdateCode();
            }
            if(!secure.Checked && code=="" && source.Text==""){Warn("共有ファイルまたはフォルダーを選ぶか、Gmail で招待してください。");return;}
            if(original!=null && original.Secret=="" && secure.Checked &&
                !Confirm("暗号化を有効にすると、この登録では以前の平文ファイルを読み込めなくなります。保存後に共有鍵を別経路で渡してください。変更しますか？"))return;
            if(original==null && !secure.Checked && !Confirm("平文の共有は、ファイルにアクセスできる第三者が読み書きできます。旧形式での受け取りを許可しますか？"))return;
            var record=new Peer{Name=nick,Folder=source.Text,Enabled=enabled.Checked,Invite=code,Secret=secure.Checked?secret:""};
            if(record.Folder!="" && peers.Any(x=>x!=original && string.Equals(x.Folder,record.Folder,StringComparison.OrdinalIgnoreCase) && (x.Invite??"")==code))
            {Warn("この受け取り先とコードの組み合わせは既に登録されています。");return;}
            var nextPeers=peers.ToList();
            if(original!=null)nextPeers[nextPeers.IndexOf(original)]=record;else nextPeers.Add(record);
            try
            {
                if(record.Enabled && !String.IsNullOrEmpty(record.Folder) &&
                    (original==null || original.Folder!=record.Folder || !original.Enabled))Sharing.ValidateSource(record.Folder);
                Sharing.Save(nextPeers);
            }
            catch{Warn("保存できません。名前・件数とローカルの受け取り先をご確認ください。");return;}
            SelectedName=nick;
            if(secure.Checked && (original==null || original.Secret==""))
            {
                using(var dialog=new ShareKeyDialog(secret,nick))Inside.Show(dialog,this);
            }
            if(send)
            {
                try{using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}}
                catch{Warn("登録は完了しました。Gmail を開けないため、設定で招待コードを確認してください。");}
            }
            DialogResult=DialogResult.OK;
        }
    }
}
