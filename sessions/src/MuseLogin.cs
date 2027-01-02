using System;
using System.Drawing;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class MuseLogin : ShareForm
    {
        readonly Panel surface;
        readonly Label heading,info,origin;
        readonly Button start,unlink,save;
        readonly Timer timer=new Timer{Interval=1000};
        readonly MuseRegistration account;
        Label details;
        MuseSite site;
        Quota value;
        bool checking,closed;
        internal MuseLogin():this(1,null,null){}
        internal MuseLogin(int slot,PersonalBook accounts,AutoQuota links):base("Muse 公式ログイン  ・  "+slot.ToString("00"),932,675){
            account=new MuseRegistration(slot,accounts,links);
            L("Muse  "+account.Number,21,5,130,43,Heading);
            heading=L("",153,7,756,39,Strong);
            info=L("",21,47,889,47);
            surface=Add(new Panel{BackColor=Color.FromArgb(246,248,253)},21,98,890,478);
            origin=L("",21,577,889,35,Strong);
            start=B("再ログイン",21,620,138,Begin);
            unlink=B("連携を解除",169,620,137,Disconnect);
            var back=B("戻る",622,620,111,()=>{DialogResult=DialogResult.Cancel;});
            save=B("この残量を連携",743,620,168,Accept,true);
            save.Enabled=false;
            CancelButton=back;
            timer.Tick+=delegate{
                if(details!=null)UpdateDetails();
                else Inspect();
            };
            Shown+=delegate{if(account.Linked)Summary();else Begin();};
        }
        void Summary(){
            unlink.Enabled=true;
            bool resume=account.Direct && account.Paused;
            save.Visible=save.Enabled=resume;
            if(resume)save.Text="自動取得を再開";
            heading.Text="公式 Web と連携済み"+(String.IsNullOrEmpty(account.RowName)?"":"  ・  "+account.RowName);
            info.Text=!account.Direct?"「保存して再確認」で 01 の自動取得をオンにすると、Muse 終了後も"+UsageSchedule.Timing("約 4 分ごと")+"に確認します。":
                resume?"この行の自動取得はオフです。再開すると、"+UsageSchedule.Timing("約 4 分ごと")+"に確認します。":
                "Muse を閉じても、このアプリの起動中は"+UsageSchedule.Timing("約 4 分ごと")+"に自動更新します。";
            origin.Text="この行のアカウントを切り替えるには「再ログイン」を選びます。";
            details=Notice("");
            UpdateDetails();
            if(account.Direct)timer.Start();
        }
        // Render only the most recent reading belonging to this slot. This
        // timer never schedules a request or changes the observation time.
        void UpdateDetails(){
            string status;
            var q=account.Latest(out status);
            string label="";
            if(q!=null){
                bool previous=TeamGrid.PreviousMuse(q);
                label=(previous?"前回の値　":"")+q.DisplayLabel+"　残り "+q.Percent+
                    (String.IsNullOrEmpty(q.MuseTokens)?"":"　"+q.MuseTokens+"トークン")+
                    "\n取得　"+q.Utc.ToLocalTime().ToString("yyyy/M/d HH:mm:ss")+
                    "　　リセット予定　"+q.ResetUtc.ToLocalTime().ToString("yyyy/M/d HH:mm:ss")+
                    "\n"+(previous?"公式 Web を再確認中です。":"公式 Web  •  この PC の時刻")+"\n\n";
            }else if(account.Direct){
                label=(status==Allowance.Login?"この番号で再ログインしてください。":
                    status=="期限切れ"?"前回の値は期限切れです。次の取得を待っています。":status)+"\n\n";
            }
            details.Text=label+"この PC に "+account.Number+" 番専用のログインを保存しています。\n\n「連携を解除」でこの番号の Muse の登録を外せます。\nほかの行や Muse 本体のログインは変わりません。";
        }
        Label Notice(string text){
            var label=new Label{Text=text,ForeColor=Ink,Font=Strong,TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill,UseMnemonic=false};
            surface.Controls.Add(label);
            return label;
        }
        void Drop(){
            timer.Stop();details=null;
            if(site!=null){site.Dispose();site=null;}
            while(surface.Controls.Count!=0)surface.Controls[0].Dispose();
        }
        void Reset(){
            Drop();
            account.Cancel();
            value=null;save.Enabled=false;
        }
        async void Begin(){
            Reset();
            start.Enabled=false;unlink.Enabled=account.Linked;
            save.Visible=!account.Direct;save.Text="この残量を連携";
            heading.Text=account.Number+" 番に使うアカウントでログインしてください";
            origin.Text="公式サイトに接続中…";
            info.Text=(account.Direct?"ログイン後に週間枠を確認できたら、この行に自動で保存してホームに戻ります。":
                "ログイン後に週間枠を確認します。残量とリセット日時が合っていれば「この残量を連携」を押してください。")+
                "\nこの PC の番号ごとにログイン状態を保存します。取得した残量はメンバーには共有しません。";
            try{
                string folder=account.Start();
                site=new MuseSite(surface);
                var current=site;
                await current.Open(folder);
                if(closed || site!=current)return;
                timer.Start();
            }catch{
                if(!closed){Reset();origin.Text="接続できません。WebView2 とインターネット接続を確認してください。";}
            }finally{if(!closed)start.Enabled=true;}
        }
        async void Inspect(){
            if(checking || site==null || closed)return;
            var current=site;
            checking=true;
            try{
                origin.Text="公式サイト    "+current.Origin;
                if(current.Blocked){timer.Stop();origin.Text="公式サイトを確認できないため停止しました。再ログインをお試しください。";return;}
                string step=await current.Step();
                if(!closed && site==current && step=="login")origin.Text="公式サイト    "+current.Origin+"    ・    ログインを選んでお進みください。";
                if(closed || site!=current || current.Reading==null || DialogResult!=DialogResult.None)return;
                Complete(current.Reading);
            }catch{if(!closed && site==current)origin.Text="利用枠を確認できません。再ログインをお試しください。";}
            finally{checking=false;}
        }
        void Complete(Quota meter){
            value=meter;
            Drop();
            heading.Text=account.Direct?"公式 Web で利用枠を確認しました":"このアカウントの残量を表示しますか？";
            Notice("週間枠   残り "+value.Percent+(String.IsNullOrEmpty(value.MuseTokens)?"":"    "+value.MuseTokens+"トークン")+
                "\n\nリセット予定   "+value.ResetUtc.ToLocalTime().ToString("yyyy/M/d HH:mm")+"（この PC の時刻）");
            origin.Text="連携後は「保存して再確認」で自動取得を開始できます。";
            save.Enabled=true;
            if(account.Direct)Accept();
        }
        void Accept(){
            try{
                if(value==null)account.Resume();
                else account.Commit(value);
                DialogResult=DialogResult.OK;
            }catch{
                save.Visible=save.Enabled=true;
                origin.Text="連携を保存できません。保存先を確認し、もう一度お試しください。";
            }
        }
        void Disconnect(){
            // Pause the check while the confirmation page is open. An in-flight
            // response must not commit a replacement underneath that page.
            bool wasChecking=site!=null;
            if(wasChecking)Reset();
            if(!Confirm("Muse の "+account.Number+" 番の連携を解除し、この番号専用のログインを削除しますか？\nほかの行や Muse 本体には影響しません。")){
                if(wasChecking)Summary();
                return;
            }
            try{account.Disconnect();DialogResult=DialogResult.OK;}
            catch{origin.Text="連携を解除できませんでした。";}
        }
        protected override void Dispose(bool disposing){
            if(disposing && !closed){closed=true;Reset();timer.Dispose();}
            base.Dispose(disposing);
        }
    }
}
