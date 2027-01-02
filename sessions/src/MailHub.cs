using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class MailHub : MailGuide
    {
        readonly Func<Snapshot> data;
        readonly TextBox alias,to,link;
        readonly Label account,notice,empty,inviteHint;
        readonly Button invite,stop,setup,first,refresh;
        readonly DataGridView grid;
        readonly List<Control> connected=new List<Control>(),start=new List<Control>();
        readonly MailRelay service=MailRelay.Local;
        readonly Timer changes=new Timer{Interval=4000};
        MailSettings settings;
        bool busy,loading;
        internal string Choice="";

        internal MailHub(Func<Snapshot> get):base("メンバー追加と共有の管理")
        {
            data=get;
            Copy("メンバーと AI の利用状況を共有",24,8,420,39,Heading);
            Copy("Copilot・Gemini も相手が選んで共有できます。",451,12,335,32);
            Rule(52);

            Copy("相手を招待する",24,63,153,30,Strong).ForeColor=Indigo;
            account=Copy("",185,63,404,30);
            setup=ActionButton("送信元の設定",598,60,188,OpenSetup);
            first=ActionButton("送信元の初回設定",598,60,188,OpenSetup,true);
            start.Add(first);
            StepCard("1　自分の Gmail を設定","招待する人が最初に 1 回だけ行います。",24);
            StepCard("2　相手にメールを送る","名前とメールアドレスを入力します。",284);
            StepCard("3　相手が共有を許可する","Copilot・Gemini も選べます。",544);
            connected.Add(setup);
            connected.Add(Copy("相手の名前（ニックネーム可）",24,95,213,23));
            connected.Add(Copy("招待する相手のメールアドレス",248,95,335,23));
            alias=Add(new TextBox{MaxLength=32},24,121,211,28,"相手の表示名");
            to=Add(new TextBox{MaxLength=254},248,121,337,28,"招待先メールアドレス");
            invite=ActionButton("招待メールを送る",598,116,188,Send,true);
            inviteHint=Copy("相手が共有する AI と項目を選びます。Copilot・Gemini の共有には双方で最新版をお使いください。",24,151,762,26);
            connected.AddRange(new Control[]{alias,to,invite,inviteHint});
            alias.TextChanged+=delegate{EnableInvite();};
            to.TextChanged+=delegate{EnableInvite();};

            Rule(182);
            Copy("届いた招待を開く",24,193,160,29,Strong).ForeColor=Indigo;
            Copy("自分の利用状況を相手に見せるときは、招待メールのリンクを開きます。Gmail の設定は不要です。",185,193,601,29);
            link=Add(new TextBox{MaxLength=550,UseSystemPasswordChar=true},24,231,561,28,"メールからコピーした招待リンク");
            ActionButton("許諾内容を確認",598,226,188,Paste);
            Copy("リンクが開かないときは上の欄に貼り付けてください。リンクは 48 時間以内に 1 回だけ使えます。転送はしないでください。",24,264,762,24);
            Rule(297);

            Copy("共有の管理",24,309,127,29,Strong);
            Copy("一覧で相手を選ぶと、共有を止めたり招待を取り消したりできます。",154,309,383,29);
            refresh=ActionButton("更新",540,305,81,RefreshLinks);
            stop=ActionButton("停止・解除",630,305,156,Stop);
            grid=Table("メール連携の一覧",24,349,762,141,new[]{"共有の向き","相手","共有する内容","今の状態","期限の目安"},new[]{122,0,160,142,111});
            grid.ColumnHeadersHeight=D(30);grid.RowTemplate.Height=D(27);
            grid.ColumnHeadersDefaultCellStyle.BackColor=Tint;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=Tint;
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(234,232,255);
            grid.DefaultCellStyle.SelectionForeColor=TextInk;grid.GridColor=Border;
            grid.ShowCellToolTips=true;
            grid.SelectionChanged+=delegate{if(!loading)Selection();};
            empty=Copy("まだ招待や共有はありません。\n招待を送ると、ここで相手の返事を確認できます。",24,349,762,141);
            empty.BackColor=Color.FromArgb(250,251,254);empty.TextAlign=ContentAlignment.MiddleCenter;
            empty.BringToFront();
            notice=Band("",498,46);
            ActionButton("従来のファイル共有・登録",24,557,222,()=>{Choice="legacy";Close();});
            ActionButton("フォルダー共有の設定・停止",255,557,238,()=>{Choice="send";Close();});
            ActionButton("組織の使用量",502,557,153,()=>{if(!busy)WorkAdmin.ShowFor(this);});
            CancelButton=ActionButton("閉じる",664,557,122,Close);
            FormClosing+=(o,e)=>{if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            // The main app performs the automatic network sync. Only refresh this
            // local view here. Do not reset a selected person or unsent form fields.
            changes.Tick+=delegate{if(!busy && Visible && Enabled)Reload(true);};
            Shown+=delegate{changes.Start();};
            Reload(false);
        }
        void StepCard(string title,string tip,int x)
        {
            var heading=Copy(title,x,103,242,27,Strong);
            var help=Copy(tip,x,130,242,39);
            heading.Padding=help.Padding=new Padding(D(10),0,D(5),0);
            heading.BackColor=help.BackColor=Tint;
            start.Add(heading);start.Add(help);
        }
        void OpenSetup()
        {
            if(busy)return;
            using(var form=new MailSetup())Inside.Show(form,this);
            Reload(false);
            if(settings!=null && settings.Admin!="")alias.Focus();
        }
        void RefreshLinks()
        {
            if(busy)return;
            service.Tick(data(),true);Reload(false);
            if(settings!=null)Message("最新の状態を確認しています。新しい情報が届くと、一覧に反映されます。",false);
        }
        void Message(string text,bool error)
        {
            notice.ForeColor=error?Problem:Dim;
            notice.BackColor=error?Color.FromArgb(255,240,234):Tint;
            notice.Text=text;
        }
        static string Scope(MailLink l)
        {
            if(!l.Sending)return "相手が選びます";
            return String.Join("・",new[]{l.Quotas?"残量":"",l.Plans?"契約":"",l.Payments?"支払":"",l.Counts?"会話":""}.Where(x=>x!=""));
        }
        MailLink Selected{get{return grid.SelectedRows.Count==0?null:grid.SelectedRows[0].Tag as MailLink;}}
        void Selection()
        {
            var l=Selected;
            stop.Enabled=!busy && l!=null;
            stop.Text=l==null?"停止・解除":l.Stopping?"停止を再試行":l.Sending?"共有を止める":l.State=="許諾待ち"?"招待を取り消す":"受け取りを解除";
            if(busy)return;
            if(l==null)Message("共有はいつでも止められます。すでに相手が保存したコピーは残ることがあります。",false);
            else if(l.Stopping)Message("停止を確認できていません。通信が戻ったら、もう一度停止をお試しください。",true);
            else if(l.State=="共有終了")Message("共有は終了しました。この行を選んで「受け取りを解除」で一覧から消せます。",false);
            else if(l.State=="送信要確認" && !l.Sending)Message("メールが届いたか相手に確かめてください。送り直す場合は、この招待を解除してください。",true);
            else if(l.State.Contains("要確認"))Message("最新の状態を確認できません。インターネットにつないで「更新」を押してください。",true);
            else if(l.State==MailRelay.AwaitingData)Message(l.Sending?
                "共有を許可しました。選んだ AI の記録を取得すると自動で送ります。「AI をつなぐ」で確認できます。":
                "許諾済みです。相手のアプリが最初の記録を取得すると、ホームに数値が表示されます。",false);
            else if(l.Sending)Message("あなたが共有中の AI　"+String.Join("、",l.Providers)+"\n共有を止めても、すでに相手が保存したコピーは残ることがあります。",false);
            else if(l.State=="許諾待ち")Message("相手が招待を開き、共有する内容を選ぶのを待っています。",false);
            else Message("受け取った内容はホームや「メンバー」で確認できます。",false);
        }
        void EnableInvite()
        {
            invite.Enabled=!busy && settings!=null && settings.Admin!="" &&
                !String.IsNullOrWhiteSpace(alias.Text) && !String.IsNullOrWhiteSpace(to.Text);
        }
        static bool Same(MailSettings old,MailSettings next)
        {
            return old!=null && old.Owner==next.Owner && old.Admin==next.Admin && old.Links.Count==next.Links.Count &&
                old.Links.Zip(next.Links,(a,b)=>a.Id==b.Id && a.Name==b.Name && a.State==b.State &&
                    a.Until==b.Until && a.Stopping==b.Stopping && Scope(a)==Scope(b)).All(v=>v);
        }
        void ShowMode(bool ready)
        {
            foreach(var c in start)c.Visible=!ready;
            foreach(var c in connected)c.Visible=ready;
            EnableInvite();
        }
        void Reload(bool onlyChanges)
        {
            var previous=Selected;
            try
            {
                var next=service.Load();
                if(onlyChanges && Same(settings,next))return;
                loading=true;settings=next;
                bool ready=settings.Admin!="";
                ShowMode(ready);
                account.Text=ready?"送信元　"+settings.Owner:"相手の利用状況を見るには、まず送信元を設定します。";
                grid.Rows.Clear();
                int selected=-1;
                foreach(var l in settings.Links)
                {
                    int i=grid.Rows.Add(l.Sending?"自分 → 相手":"相手 → 自分",l.Name,Scope(l),l.State,new DateTime(l.Until,DateTimeKind.Utc).ToLocalTime().ToString("M/d HH:mm"));
                    grid.Rows[i].Tag=l;
                    if(l.Sending)grid.Rows[i].Cells[2].ToolTipText=String.Join("、",l.Providers);
                    if(previous!=null && previous.Id==l.Id)selected=i;
                }
                if(selected>=0)grid.CurrentCell=grid[1,selected];
                else grid.ClearSelection();
                grid.Visible=grid.Rows.Count>0;
                empty.Visible=grid.Rows.Count==0;
                Selection();
            }
            catch
            {
                settings=null;ShowMode(false);grid.Rows.Clear();grid.Visible=empty.Visible=false;stop.Enabled=false;
                account.Text="メール連携の設定を読み取れません。";
                Message("設定を保存したときと同じ Windows ユーザーで開いてください。",true);
            }
            finally{loading=false;}
        }
        async Task<bool> Run(string message,Action action)
        {
            if(busy)return false;
            busy=true;UseWaitCursor=true;Message(message,false);
            foreach(Control c in Controls)if(c is Button || c is TextBox || c==grid)c.Enabled=false;
            string error=null;
            try{await Task.Run(action);return true;}
            catch(Exception e){error=RelayHttp.SafeMessage(e);return false;}
            finally
            {
                busy=false;
                if(!IsDisposed && !Disposing)
                {
                    UseWaitCursor=false;
                    foreach(Control c in Controls)if(c is Button || c is TextBox || c==grid)c.Enabled=true;
                    Reload(false);
                    if(error!=null)Message(error,true);
                }
            }
        }
        async void Send()
        {
            if(busy || !invite.Enabled || settings==null)return;
            string name=alias.Text.Trim(),address=to.Text.Trim();
            if(name=="" || address==""){Warn("相手の名前とメールアドレスを入力してください。");return;}
            if(Inside.Say(this,"Gmail で招待メールを 1 通送りますか？\n\n送信元　"+settings.Owner+"\n宛先　"+address+"\n表示名　"+name+
              "\n\n本人のメールアドレスか確認してください。リンクは 48 時間有効で、最初に許可した人が使えます。",Text,MessageBoxButtons.YesNo,
              MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            if(await Run("招待メールを送っています…",()=>service.Invite(name,address)) && !IsDisposed)
            {
                alias.Clear();to.Clear();
                Message("招待メールの送信処理が完了しました。相手が許可すると、利用状況が自動で届きます。",false);
            }
        }
        async void Stop()
        {
            var l=Selected;if(busy || l==null)return;
            string effect=l.Sending?"自分の利用状況の送信を止めます。相手が保存したコピーは残ることがあります。":
                l.State=="許諾待ち"?"相手はこの招待リンクを使えなくなります。":"この人の利用状況を受け取らなくなります。";
            if(!Confirm(l.Name+" との連携を終了しますか？\n\n"+effect))return;
            if(await Run("停止を確認しています…",()=>service.Stop(l.Id)))
                Message("停止を受け付けました。通信中の場合は通信が終わってから反映されます。",false);
            else if(l.Stopping && Confirm("連携先での削除を確認できません。再試行をやめ、この PC の設定だけを消しますか？\n連携先には期限まで残る可能性があります。"))
                await Run("この PC の設定を削除しています…",()=>service.Forget(l.Id));
        }
        void Paste()
        {
            if(busy)return;
            string fragment=InviteLink.Parse(link.Text.Trim());link.Clear();
            if(fragment==""){Warn("招待メールのリンクを、最初から最後まで貼り付けてください。");return;}
            OpenInvitation(fragment);
        }
        internal bool CanOpenInvitation{get{return !busy && !loading && !Disposing && !IsDisposed;}}
        internal void OpenInvitation(string fragment)
        {
            if(!CanOpenInvitation)return;
            using(var form=new MailConsent(fragment,data))Inside.Show(form,this);
            if(!Disposing && !IsDisposed)Reload(false);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)changes.Dispose();
            base.Dispose(disposing);
        }
    }
}
