using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace UsageSessions
{
    internal sealed class DuetPage : ShareForm
    {
        readonly DuetFeed feed;
        readonly int slot;
        readonly string binding;
        readonly DuetLink saved;
        readonly Panel surface;
        readonly Button submit,start,unlink,back;
        readonly Label status,info,siteLabel;
        readonly Timer timer=new Timer{Interval=1000};
        Label detail;
        DuetLink stage;
        DuetSite site;
        bool closed,busy,checking,autoMoved;
        string owner="",email="";
        DuetCredits value;
        internal bool RefreshRequested;
        internal DuetPage(DuetFeed service,int n):base("Claude Duet    /    自分 "+n.ToString("00"),870,646){
            feed=service;slot=n;binding=feed.Binding(n);saved=feed.Store.Get(n);
            L("Duet   /   "+slot.ToString("00"),22,11,168,36,Heading);
            status=L("",196,9,652,40,Strong);
            info=L("",22,51,824,43);
            surface=Add(new Panel{BackColor=Color.FromArgb(246,248,253)},22,102,824,467);
            siteLabel=L("",22,574,350,24);
            start=B("再ログイン",22,600,135,Begin);
            unlink=B("連携を解除",167,600,126,Detach);
            back=B("戻る",548,600,100,()=>{DialogResult=DialogResult.Cancel;});
            submit=B("今すぐ更新",658,600,190,Submit,true);
            CancelButton=back;
            timer.Tick+=delegate{if(detail!=null)UpdateReading();else Inspect();};
            Shown+=delegate{if(saved==null)Begin();else Summary();};
            FormClosing+=delegate{Stop();};
        }
        void Summary(){
            detail=new Label{Dock=DockStyle.Fill,Font=Strong,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Ink};
            surface.Controls.Add(detail);
            UpdateReading();timer.Start();
        }
        void UpdateReading(){
            var row=feed.View().FirstOrDefault(c=>c.Slot==slot);
            if(row==null || closed)return;
            var d=row.Value;
            status.Text=row.Status;
            info.Text="この行の専用接続です。Claude アプリを閉じても、Sessions の起動中は"+UsageSchedule.Timing("約5分ごと")+"に確認します。";
            var title=d==null?"残高を確認できません":(d.Previous?"前回の記録   ":"確認時刻   ")+d.Seen.ToLocalTime().ToString("M/d HH:mm:ss");
            var body=d==null?"「今すぐ更新」で再確認できます。\nログインが切れたときやアカウントを変えたときは「再ログイン」を押してください。":
                AmountLine("週間",d.Used,d.Limit,d.Reset,d.Seen)+"\n\n"+(d.DayLimit>0?AmountLine("24 時間",d.DayUsed,d.DayLimit,d.DayReset,d.Seen):"24 時間枠の表示なし");
            detail.Text=title+"\n\n"+body+"\n\n2つの期間は重なるため、合算しません。";
            siteLabel.Text="自分のホーム専用  ・  メンバーには共有しません";
            submit.Enabled=binding==saved.Binding;
        }
        static string AmountLine(string period,decimal used,decimal limit,string reset,DateTime observed){
            return period+"    残り "+DuetCredits.Amount(limit-used)+"  /  "+DuetCredits.Amount(limit)+"       使用 "+DuetCredits.Amount(used)+"       "+DuetHistory.ResetAt(reset,observed).ToLocalTime().ToString("M/d HH:mm")+" リセット予定";
        }
        void Drop(){
            timer.Stop();detail=null;
            if(site!=null){site.Dispose();site=null;}
            if(stage!=null){feed.Store.Discard(stage);stage=null;}
        }
        void Stop(){
            if(closed)return;
            closed=true;Drop();timer.Dispose();
        }
        protected override void Dispose(bool disposing){if(disposing)Stop();base.Dispose(disposing);}
        void Detach(){
            if(saved==null || closed || busy)return;
            if(Inside.Say(this,"この行の Duet 自動更新を停止し、専用ブラウザーのデータと残高の記録を削除します。Claude Code の登録や契約は残ります。","Duet の連携を解除しますか？",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            try{feed.Store.Remove(saved);DialogResult=DialogResult.OK;}
            catch{status.Text="連携を解除できませんでした。保存先を確認してください。";}
        }
        void Fail(string message){
            Drop();busy=false;value=null;start.Visible=true;start.Enabled=true;start.Text="やり直す";
            status.Text=message;siteLabel.Text="保存していません。";submit.Enabled=false;
        }
        async void Begin(){
            if(closed || busy || checking)return;
            busy=true;
            feed.Editing(slot);
            try{
                if(detail!=null)detail.Dispose();
                Drop();surface.Enabled=true;surface.Controls.Clear();owner=email="";value=null;autoMoved=false;
                start.Visible=unlink.Visible=false;submit.Text="使用量を開く";submit.Enabled=false;
                status.Text="この行専用の Claude ログインを準備中です。";
                info.Text="この PC にログイン状態を保存し、利用状況を自動確認します。Google でログインできない場合は、メール認証をお試しください。";
                siteLabel.Text="公式サイトを確認中";
                var entry=feed.Claude(slot);
                owner=await Task.Run(()=>DuetOwner.Check(slot,entry));
                if(closed)return;
                if(entry!=null && entry.Kind=="login" && owner==""){Fail("行の Claude Code に再ログインしてください。");return;}
                stage=feed.Store.New(slot,binding);
                stage.Cli=owner.Length==0?"":DuetStore.Hash(owner);
                var next=new DuetSite(surface);site=next;
                var opened=next.Open(feed.Store.Browser(stage));
                if(await Task.WhenAny(opened,Task.Delay(24000))!=opened){
                    AfterTimeout(opened);if(!closed)Fail("接続がタイムアウトしました。");return;
                }
                await opened;
                if(closed)return;
                status.Text=owner==""?"この行で使う Claude アカウントでログインしてください。":"この行の Claude でログイン    "+DuetOwner.Email(owner);
                submit.Enabled=true;timer.Start();
            }catch{if(!closed)Fail("WebView2 を起動できません。配布 ZIP の全ファイルと WebView2 Runtime を確認してください。");}
            finally{busy=false;}
        }
        static async void AfterTimeout(Task t){try{await t;}catch{}}
        async void Inspect(){
            if(closed || busy || checking || site==null || value!=null)return;
            checking=true;
            try{
                siteLabel.Text=site.Origin==""?"公式サイトに接続中":"接続先   https://"+site.Origin;
                if(site.Blocked){status.Text="別サイトへの移動を止めました。メール認証または「使用量を開く」をお試しください。";return;}
                var page=site.Address;
                if(!autoMoved && (page=="https://claude.ai/new" || page=="https://claude.ai/" || page.StartsWith("https://claude.ai/chat/"))){
                    autoMoved=true;site.GoUsage();return;
                }
                if(!DuetSite.UsageAddress(page))return;
                var pair=await site.Read();
                if(closed)return;
                if(pair==null){
                    status.Text="Duet クレジットの表示を確認中です。";
                    info.Text="週間クレジットが表示される契約で利用できます。表示されない場合は、アカウントと組織を確認してください。";
                    return;
                }
                status.Text="アカウントの一致を確認しています。";
                submit.Enabled=false;
                site.GoAccount();
                email=await ReadOwner();
                if(closed)return;
                if(email=="" && site.Address==DuetSite.StartPage && site.InAccount){
                    site.GoSettings();
                    email=await ReadOwner();
                    if(closed)return;
                }
                if(!site.InAccount || site.Blocked){
                    status.Text="アカウント画面に移動できません。もう一度「使用量を開く」を押してください。";
                    submit.Enabled=true;return;
                }
                if(owner!="" && email!="" && DuetOwner.Email(owner)!=email){
                    Fail("Claude Code と異なるアカウントです。この行と同じログインを選んでください。");return;
                }
                value=pair;
                status.Text="週間   残り "+DuetCredits.Amount(pair.Limit-pair.Used)+"      "+(pair.DayLimit>0?"24 時間   残り "+DuetCredits.Amount(pair.DayLimit-pair.DayUsed):"24 時間枠の表示なし");
                info.Text=(email!=""?"連携先   "+email:owner==""?"この行で使用するアカウントか確認してください。":"下のアカウントが "+DuetOwner.Email(owner)+" と同じか確認してください。")+
                    "\r\n組織とアカウントを確認して、この行に保存してください。";
                siteLabel.Text="Claude 公式サイト  ・  claude.ai";
                start.Visible=true;start.Text="選び直す";submit.Enabled=true;
                submit.Text=email==""?"本人確認して連携":"この行に連携する";
                timer.Stop();
            }catch{if(!closed)Fail("確認が中断されました。接続をやり直してください。");}
            finally{checking=false;}
        }
        async Task<string> ReadOwner(){
            for(int i=0;i<14 && !closed;i++){
                await Task.Delay(450);
                if(closed)return "";
                var current=await site.Principal();
                if(current!="")return current;
            }
            return "";
        }
        internal static bool Matches(string owner,string first,string current){
            if(first!="" && current!=first)return false;
            return current=="" || owner=="" || current==DuetOwner.Email(owner);
        }
        async void Submit(){
            if(closed || busy || checking)return;
            if(site==null){RefreshRequested=true;DialogResult=DialogResult.OK;return;}
            if(value==null){site.GoUsage();return;}
            busy=true;submit.Enabled=start.Enabled=surface.Enabled=false;
            try{
                if(binding!=feed.Binding(slot))throw new IOException();
                if(!site.InAccount || site.Blocked || site.LoginNeeded){
                    value=null;email="";surface.Enabled=submit.Enabled=true;
                    start.Visible=false;submit.Text="使用量を開く";
                    site.GoUsage();timer.Start();return;
                }
                status.Text="保存するアカウントを再確認しています。";
                var current=await site.Principal();
                if(closed)return;
                if(current=="" && email!="")current=await ReadOwner();
                if(closed)return;
                if(!site.InAccount || site.Blocked || !Matches(owner,email,current)){
                    Fail("同じアカウントと確認できませんでした。もう一度お試しください。");return;
                }
                if(current=="" && Inside.Say(this,"メールアドレスを自動照合できませんでした。画面の Claude アカウントと組織がこの行のものと確認できましたか？","連携先の確認",MessageBoxButtons.YesNo)!=DialogResult.Yes){
                    surface.Enabled=start.Enabled=submit.Enabled=true;status.Text="連携先をご確認ください。";return;
                }
                status.Text="同じ接続で残高を再確認しています。";site.GoUsage();
                DuetCredits fresh=null;
                for(int i=0;i<25 && !closed;i++){
                    await Task.Delay(600);if(closed)return;
                    fresh=await site.Read();if(fresh!=null)break;
                }
                if(closed)return;
                if(!DuetHistory.Available(fresh,DateTime.UtcNow)){Fail("残高が確認できません。ログインをやり直してください。");return;}
                feed.Store.Save(stage,fresh,current==""?"":DuetStore.Hash(current));
                stage=null;DialogResult=DialogResult.OK;
            }catch(InvalidOperationException){if(!closed)Fail("このアカウントは既に別の行に連携されているか、確認できませんでした。");}
            catch{if(!closed)Fail("接続を保存できません。以前の連携は変更していません。");}
            finally{busy=false;}
        }
    }
}
