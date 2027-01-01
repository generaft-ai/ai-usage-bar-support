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
        MuseSite site;
        string stage;
        Quota value;
        bool checking,closed;
        internal MuseLogin():base("Muse 公式ログイン",932,675){
            L("Muse",21,5,102,43,Heading);
            heading=L("",122,7,786,39,Strong);
            info=L("",21,47,889,47);
            surface=Add(new Panel{BackColor=Color.FromArgb(246,248,253)},21,98,890,478);
            origin=L("",21,577,889,35,Strong);
            start=B("再ログイン",21,620,138,Begin);
            unlink=B("連携を解除",169,620,137,Disconnect);
            var back=B("戻る",622,620,111,()=>{DialogResult=DialogResult.Cancel;});
            save=B("この残量を連携",743,620,168,Accept,true);
            save.Enabled=false;
            CancelButton=back;
            timer.Tick+=delegate{Inspect();};
            Shown+=delegate{if(MuseLink.Registered)Summary();else Begin();};
        }
        void Summary(){
            unlink.Enabled=true;save.Enabled=false;
            heading.Text="公式 Web と連携済み";
            info.Text="「保存して再確認」で自動取得をオンにすると、Muse 終了後も約 4 分ごとに確認します。";
            origin.Text="ログインを切り替えるときは「再ログイン」を選んでください。";
            Notice("この PC 専用のブラウザーにログイン状態を保存しています。\n\n連携を解除すると、この PC の専用ログインを削除します。\nMuse 本体や普段のブラウザーのログインは変わりません。");
        }
        void Notice(string text){
            surface.Controls.Add(new Label{Text=text,ForeColor=Ink,Font=Strong,TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill});
        }
        void Drop(){
            timer.Stop();
            if(site!=null){site.Dispose();site=null;}
            while(surface.Controls.Count!=0)surface.Controls[0].Dispose();
        }
        void Reset(){
            Drop();
            if(stage!=null)MuseLink.Retire(stage);
            stage=null;value=null;save.Enabled=false;
        }
        async void Begin(){
            Reset();
            start.Enabled=false;unlink.Enabled=MuseLink.Registered;
            heading.Text="公式サイトでご利用中のアカウントにログインしてください";
            origin.Text="公式サイトに接続中…";
            info.Text="ログイン後に週間枠を自動確認します。残量とリセット日時が合っていれば「この残量を連携」を押してください。\n専用のブラウザーにログイン状態を保存します。メンバーには共有しません。";
            try{
                stage=MuseLink.Stage();site=new MuseSite(surface);
                var current=site;
                await current.Open(MuseLink.Profile(stage));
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
                await current.Step();
                if(closed || site!=current || current.Reading==null)return;
                value=current.Reading;
                Drop();
                heading.Text="このアカウントの残量を表示しますか？";
                Notice("週間枠   残り "+value.Percent+(String.IsNullOrEmpty(value.MuseTokens)?"":"    "+value.MuseTokens+"トークン")+
                    "\n\nリセット予定   "+value.ResetUtc.ToLocalTime().ToString("yyyy/M/d HH:mm")+"（この PC の時刻）");
                origin.Text="連携後は「保存して再確認」で自動取得を開始できます。";
                save.Enabled=true;
            }catch{if(!closed && site==current)origin.Text="利用枠を確認できません。再ログインをお試しください。";}
            finally{checking=false;}
        }
        void Accept(){
            try{MuseLink.Commit(stage,value);stage=null;DialogResult=DialogResult.OK;}
            catch{origin.Text="連携を保存できません。再ログインしてください。";}
        }
        void Disconnect(){
            if(Inside.Say(this,"この PC の専用ログインと Muse の自動連携を解除しますか？","Muse 連携の解除",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            try{MuseLink.Detach();DialogResult=DialogResult.OK;}
            catch{origin.Text="連携を解除できませんでした。";}
        }
        protected override void Dispose(bool disposing){
            if(disposing && !closed){closed=true;Reset();timer.Dispose();}
            base.Dispose(disposing);
        }
    }
}
