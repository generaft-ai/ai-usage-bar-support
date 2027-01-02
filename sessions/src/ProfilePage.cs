using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions
{
    // All sign-in UI stays inside the main frame except the provider's own
    // browser. Passwords and browser cookies never go through this form.
    internal sealed class ProfilePage:ShareForm
    {
        readonly ComboBox ai,number;
        readonly TextBox alias,details;
        readonly System.Windows.Forms.Timer meterTimer=new System.Windows.Forms.Timer{Interval=1000};
        readonly Label caption,state,note,code;
        readonly Button login,remove,more,open,cancel,rename;
        readonly PersonalBook book;
        readonly List<string> providers;
        readonly bool fixedCell;
        string link="";
        ProfileRun run;
        bool closing,committed;
        internal PersonalEntry Result;
        internal int MuseSlot;
        string Service{get{return ai.SelectedItem as string??"";}}
        int Slot{get{return number.SelectedIndex+1;}}
        internal ProfilePage(int slot,string source,List<string> sources,PersonalBook accounts)
            :base("ログインで使用量を表示",700,462){
            book=accounts;providers=sources;fixedCell=source!="";
            L("自分のアカウント",24,12,245,38,Heading);
            L("使用量だけを、この PC のホームに表示します。",290,14,386,34);
            L("AI",24,62,180,23,Strong);L("番号",247,62,82,23,Strong);
            L("同じ行の表示名（任意）",348,62,224,23,Strong);
            ai=Combo("AI",24,90,210);number=Combo("アカウント番号",247,90,88);
            alias=Add(new TextBox{MaxLength=14},348,90,230,27,"同じ行の表示名");
            rename=B("名前を保存",585,85,91,Rename);
            ai.Items.AddRange(sources.ToArray());
            for(int i=1;i<=10;i++)number.Items.Add(i.ToString("00"));
            ai.SelectedIndex=Math.Max(0,sources.IndexOf(source));number.SelectedIndex=Math.Max(0,slot-1);
            caption=L("",24,141,652,33,Strong);caption.ForeColor=Teal;
            state=L("",24,179,652,75);state.Font=Font;state.Padding=new Padding(D(13),0,D(13),0);
            state.BackColor=Color.FromArgb(243,245,253);
            code=L("",24,259,418,37,Strong);
            open=B("ログイン画面を開く",453,259,223,Open);
            details=BodyBox("この番号の残量とリセット予定",24,179,652,116);
            details.BackColor=state.BackColor;
            details.Visible=false;
            meterTimer.Tick+=delegate{UpdateReading();};
            note=L("",24,300,652,63);
            remove=B("登録を外す",24,394,112,Unlink);
            more=B("その他の方法",144,394,133,Other);
            cancel=B("戻る",342,394,116,()=>{DialogResult=DialogResult.Cancel;});
            CancelButton=cancel;
            login=B("ログインする",467,394,209,StartLogin,true);
            Add(new Panel{BackColor=Line},24,375,652,1);
            ai.SelectedIndexChanged+=delegate{LoadCell();};
            number.SelectedIndexChanged+=delegate{LoadCell();};
            LoadCell();
            if(fixedCell && book.Get(Slot,Service)==null && Feeds.Sources.Contains(source)){
                Shown+=delegate{BeginInvoke((Action)delegate{if(!closing && !IsDisposed && Visible)StartLogin();});};
            }
            FormClosing+=delegate{closing=true;if(run!=null)run.Cancelled=true;};
        }
        protected override void Dispose(bool disposing){
            if(disposing)meterTimer.Dispose();
            closing=true;if(run!=null)run.Cancelled=true;base.Dispose(disposing);
        }
        void StopReading(){
            meterTimer.Stop();
            details.Visible=false;details.Clear();
            state.Visible=code.Visible=true;
        }
        void UpdateReading(){
            if(closing || run!=null || IsDisposed)return;
            var r=book.View(Slot,Service,DateTime.UtcNow);
            string body=r==null?"この番号の登録がありません。":r.Status;
            if(r!=null && r.Quotas.Count!=0){
                body=String.Join("\r\n",r.Quotas.Select(q=>q.DisplayLabel+"　残り "+q.DisplayPercent(false)+
                    (q.SakanaAwaitingStart?"　初回利用で開始。リセット日時は利用後に自動表示":
                    q.GrokResetClock!=""?"　リセット "+TeamGrid.ResetStamp(q):
                    q.ResetUtc==DateTime.MinValue?"　リセット日時の提供なし":"　リセット予定 "+q.ResetUtc.ToLocalTime().ToString("M/d HH:mm:ss"))+
                    "　取得 "+q.Utc.ToLocalTime().ToString("M/d HH:mm:ss")));
            }
            if(details.Text!=body)details.Text=body;
        }
        void LoadCell(){
            StopReading();
            if(Slot<1 || Service=="")return;
            var old=book.Get(Slot,Service);
            bool known=Feeds.Sources.Contains(Service);
            string name=Service+"  ・  "+Slot.ToString("00");
            ai.Enabled=number.Enabled=!fixedCell;
            alias.Text=book.RowName(Slot);alias.Enabled=Slot!=1;
            rename.Visible=old!=null && old.Kind=="login" && Slot>1;
            open.Visible=false;link="";
            code.Text="";cancel.Text="戻る";
            caption.Text=name+(old==null?"  を追加":"  の設定");
            login.Text=old==null?"ログインする":"ログインをやり直す";
            more.Visible=Slot>1 && (old==null || old.Kind!="login");
            remove.Visible=old!=null;
            login.Enabled=known;
            state.Text=!known?"この AI は「その他の方法」から追加できます。":Slot==1?
                "01 の残量・使用率を切り替えます。作業・共有・料金の接続先は変わりません。Claude Code を変更したら Duet 列で再連携してください。":
                "ブラウザーが開いたら、この行で使いたいアカウントを選びます。認証が完了するとホームに戻り、自動で更新します。";
            if(WorkAi.Known(Service)){
                login.Enabled=true;login.Text="残量を設定する";more.Visible=false;
                alias.Enabled=false;
                state.Text="公式画面の残量を確認し、割合やクレジットを取り込めます。残量ファイルからの自動更新にも対応しています。";
                note.Text=Slot==1?"01 の残量は、この AI と残量の共有を許可した相手にも届きます。":"追加した残量はこの PC だけで表示します。";
                return;
            }
            if(Service=="Muse"){
                bool linked=Slot==1?MuseLink.Registered:old!=null;
                bool legacy=old!=null && old.Kind!="login";
                caption.Text=name+(linked?"  の設定":"  を追加");
                state.Text="選んだ番号専用の公式ログイン画面を開きます。週間の残量とリセット日時を確認できたら、自動で保存してホームに戻ります。";
                note.Text="Muse のログインは番号ごとに分けて保存します。同じ契約を複数の行に登録しても、利用枠は増えません。";
                login.Enabled=true;login.Text=linked?"接続の設定を開く":"ログインする";
                more.Visible=legacy;remove.Visible=legacy;
                alias.Enabled=rename.Visible;
                return;
            }
            if(old!=null){
                if(old.Kind=="login"){
                    state.Visible=code.Visible=false;details.Visible=true;
                    UpdateReading();meterTimer.Start();
                }else{
                    var r=book.View(Slot,Service,DateTime.UtcNow);
                    if(r!=null)code.Text=r.Quotas.Count>0?"残り　"+String.Join("    ",r.Quotas.Select(x=>x.DisplayLabel+" "+x.Percent)):r.Status;
                }
            }
            note.Text=Service=="Sakana"?"公式画面で API キーの発行を許可します。キーは有料の処理にも使えますが、本アプリでは残量の照会だけに使います。登録を外した後の無効化は Sakana Console で行います。":
                "ブラウザーのログイン先をご確認ください。同じ契約を複数の行に登録しても、利用枠は増えません。各社の公式ツールがこの PC の専用フォルダーにログイン情報を保存します。";
        }
        void Open(){
            if(closing || !ProfileRun.Allowed(Service,link))return;
            try{Process.Start(new ProcessStartInfo(link){UseShellExecute=true});}
            catch{state.Text="ブラウザーを開けません。既定のブラウザーを確認してください。";}
        }
        bool Commit(PersonalEntry item,bool deleted){
            try{
                var old=book.Get(item.Slot,item.Provider);
                book.Save(item,deleted);
                committed=true;Result=item;
                if(old!=null && old.Kind=="login" && (deleted || item.Profile!=old.Profile))book.ForgetLogin(old);
                DialogResult=DialogResult.OK;return true;
            }catch(InvalidOperationException ex){Warn(ex.Message);}
            catch{Warn("保存できません。保存先を確認してください。以前の登録は変更していません。");}
            return false;
        }
        void Rename(){
            var e=book.Get(Slot,Service);
            if(e==null || e.Kind!="login")return;
            e.Name=alias.Text.Trim();
            Commit(e,false);
        }
        void Unlink(){
            var old=book.Get(Slot,Service);
            if(old==null)return;
            string message=Service+" の "+Slot.ToString("00")+" の登録を外しますか？\nほかの接続や契約は残ります。";
            if(old.Kind=="login")message+="\nこの接続の専用ログインフォルダーを削除します。";
            if(Service=="Sakana")message+="\nAPI キーを無効にする場合は Console で取り消してください。";
            if(Confirm(message))Commit(old,true);
        }
        void Other(){
            if(run!=null || (Slot==1 && !WorkAi.Known(Service)))return;
            var r=book.View(DateTime.UtcNow).FirstOrDefault(x=>x.Slot==Slot && x.Provider==Service);
            using(var f=new PersonalEditor(Slot,Service,providers,book,r)){
                if(Inside.Show(f,this)==DialogResult.OK && f.Result!=null)Commit(f.Result,f.Remove);
            }
        }
        void StartLogin(){
            if(run!=null || closing)return;
            if(WorkAi.Known(Service)){Other();return;}
            if(Service=="Muse"){
                MuseSlot=Slot;
                DialogResult=DialogResult.OK;
                return;
            }
            if(!Feeds.Sources.Contains(Service))return;
            var item=new PersonalEntry{Slot=Slot,Name=Slot==1?"":alias.Text.Trim(),Provider=Service};
            try{run=new ProfileRun(item,true);}
            catch{Warn("専用の保存先を作れません。Windows のローカルフォルダーを確認してください。");return;}
            StopReading();
            var current=run;
            ai.Enabled=number.Enabled=alias.Enabled=false;
            login.Enabled=false;remove.Visible=more.Visible=rename.Visible=false;
            code.Text="";open.Visible=false;
            caption.Text=Service+"  ・  "+Slot.ToString("00")+"    ログイン中";
            state.Text="このアカウント専用の接続を準備しています。";
            login.Text="認証を待っています";cancel.Text="キャンセル";
            current.Notice=(message,url,token,launch)=>{
                if(current.Cancelled || closing)return;
                BeginInvoke((Action)delegate{
                    if(closing || current!=run || current.Cancelled || IsDisposed)return;
                    state.Text=message;link=url;open.Visible=link!="";
                    code.Text=token==""?"":"認証コード   "+token;
                    if(launch)Open();
                });
            };
            current.AcceptFolder=()=>!closing && (bool)Invoke((Func<bool>)delegate{
                return !closing && current==run && Confirm("Claude Code が連携専用の空フォルダーの信頼を求めています。この接続だけ許可しますか？\n"+current.Work);
            });
            ThreadPool.QueueUserWorkItem(delegate{
                var r=current.Fetch();
                bool keep=false;
                try{
                    if(!closing && !current.Cancelled)Invoke((Action)delegate{
                        if(closing || current!=run || current.Cancelled || IsDisposed)return;
                        run=null;
                        bool balanceOnly=item.Provider=="Sakana" && current.Connected;
                        bool waitForFirst=current.Connected && r.Quotas.Count==0 && !balanceOnly &&
                            r.Status!=Allowance.Trust && r.Status!=Allowance.Login && book.Get(item.Slot,item.Provider)==null &&
                            Confirm("ログインできましたが、まだ残量が届いていません。\n"+r.Status+"\nこの接続を保存して自動で再確認しますか？");
                        if(!current.Changed && (r.Quotas.Count>0 || balanceOnly || waitForFirst)){
                            item.Initial=r;
                            if(Commit(item,false)){keep=committed;return;}
                        }
                        LoadCell();StopReading();
                        caption.Text=Service+"  ・  "+Slot.ToString("00")+"    接続を確認してください";
                        state.Text=r.Quotas.Count>0?"新しい接続を保存できませんでした。":r.Status;
                        code.Text="登録内容は変更していません。";
                    });
                }catch(InvalidOperationException){}
                finally{if(!keep)book.ForgetLogin(item);}
            });
        }
    }
}
