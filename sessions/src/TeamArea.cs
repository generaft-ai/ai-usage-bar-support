using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace UsageSessions
{
    internal partial class Snapshot
    {
        internal int UsageRevision;
    }

    internal sealed partial class Window
    {
        TeamGrid team;
        readonly PersonalBook accounts=new PersonalBook();
        DuetFeed duetFeed;
        Button personalAdd;

        volatile List<AccountData> teamAccounts=new List<AccountData>();
        readonly Label teamTitle=new Label{Text="チームの利用状況",TextAlign=ContentAlignment.MiddleLeft};
        readonly Label teamStamp=new Label{TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        // TeamGrid uses 3 for payments. Keep 4 for plans even though it is
        // now the fourth button, so the label and selected value stay in sync.
        internal static readonly KeyValuePair<int,string>[] HomeMetrics={
            new KeyValuePair<int,string>(0,"残量"),
            new KeyValuePair<int,string>(1,"使用率"),
            new KeyValuePair<int,string>(2,"今月の会話"),
            new KeyValuePair<int,string>(4,"プラン")
        };
        Button[] metrics;
        Button memberAdd,low;
        readonly Timer memberTimer=new Timer{Interval=15000};
        int generation,usageRevision;
        bool checking,checkAgain;
        static List<AccountData> LocalAccounts(){
            var result=new List<AccountData>();
            var cache=ReceiptCache.Load();string period=Activity.Period(DateTime.Now);
            if(cache.Updated<DateTime.UtcNow.AddHours(-48))cache=new ReceiptCache();
            foreach(string ai in Feeds.Sources){
                try{result.Add(AccountData.Local(ai,period,cache));}catch{}
            }
            return result;
        }
        void InitMembers(){
            accounts.RetryCleanup();
            team=new TeamGrid(scale);Controls.Add(team);
            duetFeed=new DuetFeed(accounts,OnPersonal){PlanUpdated=OnQuota};
            team.EditDuet=EditDuet;
            team.EditPersonal=EditPersonal;
            personalAdd=ToolButton("＋ ログイン",()=>EditPersonal(Math.Max(1,team.NextSlot()),""));
            tips.SetToolTip(personalAdd,"自分の別のアカウントを登録します。表の空いたマスでも追加できます。");
            tips.SetToolTip(team.period,"5時間・週間（7日）・月間の明示がある利用枠だけで比較できます。枠名が不明な場合は「全枠」で確認してください。");
            teamTitle.Font=bold;teamStamp.Font=small;teamStamp.ForeColor=muted;
            Controls.AddRange(new Control[]{teamTitle,teamStamp});
            memberAdd=ToolButton("＋ メンバー追加",StartMember,true);
            low=ToolButton("残り15%以下",()=>{
                team.LowOnly=!team.LowOnly;team.Metric=0;team.Rebuild();
            });
            tips.SetToolTip(low,"残量 15% 以下の共有枠があるメンバーを絞り込みます。自分は常に先頭です。");
            metrics=HomeMetrics.Select(metric=>ToolButton(metric.Value,()=>{
                team.Metric=metric.Key;if(metric.Key>=2){team.LowOnly=false;team.period.SelectedIndex=0;}team.Rebuild();
            })).ToArray();
            prev=ToolButton("‹",()=>{team.Page--;team.Rebuild();});
            next=ToolButton("›",()=>{team.Page++;team.Rebuild();});
            prev.AccessibleName="前の AI";next.AccessibleName="次の AI";
            team.AddMember=StartMember;
            team.Details=(name,ai)=>{
                if(name=="")GoTo("forecast");
                else MemberDialogFlow("settings",name,ai);
            };
            team.FilterLocal=ai=>{
                FilterWorkProvider(ai);
            };
            team.Masked=mask.Checked;
            team.Changed=TeamChanged;
            memberTimer.Tick+=delegate{RefreshMembers(!UsageSchedule.Continuous);};
            VisibleChanged+=delegate{
                if(!Visible){memberTimer.Stop();ClearMembers();}
                else {memberTimer.Start();RefreshMembers();}
            };
            mask.CheckedChanged+=delegate{
                generation++;team.HideMembers(mask.Checked);
                SetPersonal();
                if(!mask.Checked){team.Rebuild();RefreshMembers();}
            };
        }
        void SetPersonal(){
            team.Credits=mask.Checked?new List<DuetCell>():duetFeed.View();
            team.SetPersonal(mask.Checked?new List<PersonalReading>():accounts.View(DateTime.UtcNow),accounts.Failed);
        }
        void EditDuet(int slot){
            if(mask.Checked || slot<1 || slot>10 || InPage || quit)return;
            if(duetFeed.Store.Failed || accounts.Failed){
                Inside.Say(this,"連携設定を読み取れません。元の Windows ユーザーと保存先を確認してください。","Claude Duet");return;
            }
            bool update=false;
            try{
                using(var page=new DuetPage(duetFeed,slot)){
                    Inside.Show(page,this);update=page.RefreshRequested;
                }
            }catch{Inside.Say(this,"配布 ZIP を全て展開して、WebView2 Runtime を確認してください。","Claude Duet");}
            finally{duetFeed.Editing(0);}
            if(quit || IsDisposed)return;
            if(update)duetFeed.Request(slot);
            SetPersonal();team.Rebuild();
            if(slot==1)Scan();
        }
        void OnPersonal(){
            try{if(!IsDisposed && IsHandleCreated)BeginInvoke((Action)delegate{
                if(!IsDisposed && !quit)AutomaticTeamUpdate(()=>{SetPersonal();team.Rebuild();});
            });}catch(InvalidOperationException){}
        }
        void EditMuse(int slot){
            if(mask.Checked || quit || InPage || IsDisposed || slot<1 || slot>PersonalBook.Max)return;
            if(slot>1 && accounts.Failed){
                Inside.Say(this,"追加アカウントの設定を読み取れません。保存先と Windows のユーザーを確認してください。","Muse");return;
            }
            using(var page=new MuseLogin(slot,accounts,links)){
                if(Inside.Show(page,this)!=DialogResult.OK || quit || IsDisposed)return;
            }
            if(slot==1){
                AutoQuota.MergeMuse(data,links.MuseSource.Values());
                team.InvalidateLocal();
                links.MuseSource.Schedule(false,OnQuota);
                Scan();
            }
            SyncTeam();
            if(!team.Matrix){team.Metric=0;team.Rebuild();}
            team.Page=team.PageFor("Muse");
            team.period.SelectedIndex=0;
            team.Rebuild();
            team.FocusMuse(slot);
        }
        void EditPersonal(int slot,string ai){
            if(mask.Checked || slot<1 || slot>PersonalBook.Max || InPage)return;
            if(ai=="Muse"){EditMuse(slot);return;}
            if(accounts.Failed){Inside.Say(this,"追加アカウントの設定を読み取れません。保存先と Windows のユーザーを確認してください。","自分のアカウント");return;}
            var providers=team.Sources.Where(x=>x=="Muse" || WorkAi.Known(x) || data.Providers.Contains(x) || team.Personal.Any(t=>t.Provider==x)).ToList();
            if(!providers.Contains("Muse"))providers.Add("Muse");
            if(ai!="" && !providers.Contains(ai))return;
            if(providers.Count==0)return;
            if(WorkAi.Known(ai)){
                using(var edit=new PersonalEditor(slot,ai,providers,accounts,accounts.View(slot,ai,DateTime.UtcNow))){
                    if(Inside.Show(edit,this)!=DialogResult.OK || edit.Result==null)return;
                    try{accounts.Save(edit.Result,edit.Remove);}
                    catch{Inside.Say(this,"保存できませんでした。登録と保存先を確認してください。","残量の設定");return;}
                }
                WorkMeterChanged(slot,ai);
                return;
            }
            using(var form=new ProfilePage(slot,ai,providers,accounts)){
                if(Inside.Show(form,this)!=DialogResult.OK)return;
                if(form.MuseSlot!=0){EditMuse(form.MuseSlot);return;}
                if(form.Result==null)return;
                if(WorkAi.Known(form.Result.Provider)){WorkMeterChanged(form.Result.Slot,form.Result.Provider);return;}
                SetPersonal();
                team.Page=team.PageFor(form.Result.Provider);
                team.period.SelectedIndex=0;
                team.Rebuild();
                if(UsageSchedule.Continuous)accounts.Poll(false,OnPersonal);
            }
        }
        void WorkMeterChanged(int slot,string ai){
            SetPersonal();team.Page=team.PageFor(ai);team.period.SelectedIndex=0;team.Rebuild();
            if(UsageSchedule.Continuous)accounts.Poll(false,OnPersonal);
            if(slot==1)Scan();
        }
        void ClearMembers(){
            generation++;checkAgain=false;
            team.SetPeople(new List<MemberUsage>(),DateTime.MinValue,false);
        }
        // A mail receive can finish after the local snapshot has been presented.
        // Notify the open report once, without starting another local scan.
        void SharedReadFinished(){
            try{if(!IsDisposed && IsHandleCreated)BeginInvoke((Action)delegate{
                if(quit || IsDisposed)return;
                int revision=System.Threading.Interlocked.Increment(ref usageRevision);
                if(data!=null)data.UsageRevision=revision;
                if(queued!=null)queued.UsageRevision=revision;
                RefreshMembers();
            });}catch(InvalidOperationException){}
        }
        // An audit may remove a previously displayed member, but it must never
        // publish a new value or move the time of the last usage refresh.
        internal static List<MemberUsage> StillShared(List<MemberUsage> shown,List<MemberUsage> allowed){
            return shown.Where(old=>{
                var matches=allowed.Where(p=>p.Name==old.Name && p.Encrypted==old.Encrypted).ToList();
                return matches.Count==1 && old.Cells.All(cell=>matches[0].Cells.Any(c=>
                    c.Provider==cell.Provider && (!cell.Conversations.HasValue || c.Conversations.HasValue) &&
                    (!cell.RunningKnown || c.RunningKnown) && (cell.Plan=="—" || c.Plan!="—") &&
                    (cell.Paid=="—" || c.Paid!="—") &&
                    cell.Quotas.All(q=>c.Quotas.Any(a=>a.Label==q.Label && a.Detail==q.Detail))));
            }).ToList();
        }
        async void RefreshMembers(bool auditOnly=false){
            if(quit || !ready || !Visible || !Enabled || mask.Checked || IsDisposed || Disposing)return;
            if(auditOnly && !team.People.Any(p=>p.Cells.Count>0))return;
            if(checking){if(!auditOnly)checkAgain=true;return;}
            int request=generation;checking=true;checkAgain=false;
            try{
                var list=await Task.Run(()=>MemberUsage.Load(DateTime.UtcNow));
                if(request==generation && !IsDisposed && !Disposing && !quit && !mask.Checked && Visible)
                    AutomaticTeamUpdate(()=>team.SetPeople(auditOnly?StillShared(team.People,list):list,
                        auditOnly?team.ReadAt:DateTime.UtcNow,false));
            }catch{
                if(request==generation && !IsDisposed && !Disposing && !quit && !mask.Checked)
                    AutomaticTeamUpdate(()=>team.SetPeople(new List<MemberUsage>(),auditOnly?team.ReadAt:DateTime.UtcNow,true));
            }finally{
                checking=false;
                if(checkAgain && !IsDisposed && !Disposing)RefreshMembers();
            }
        }
        internal void StartMember(){
            if(mask.Checked || !Enabled)return;
            string choice;
            ClearMembers();
            try{
                using(var hub=new MailHub(()=>data)){Inside.Show(hub,this);choice=hub.Choice;}
            }finally{RefreshMembers();}
            if(choice=="send"){MemberDialogFlow(choice,"","");return;}
            if(choice!="legacy")return;
            using(var guide=new MemberStart()){
                if(Inside.Show(guide,this)==DialogResult.OK)MemberDialogFlow(guide.Choice,"","");
            }
        }
        void MemberDialogFlow(string choice,string name,string ai){
            if(mask.Checked || !Enabled)return;
            ClearMembers();
            try{
                if(choice=="add"){
                    using(var f=new MemberDialog(Sharing.Load(),null,false))Inside.Show(f,this);
                }else if(choice=="settings"){
                    using(var f=new TeamBoard(()=>data,name,ai))Inside.Show(f,this);
                }else if(choice=="send"){
                    using(var f=new AutoShareForm(()=>data))Inside.Show(f,this);
                }else if(choice=="once"){
                    using(var f=new PromptCenter(()=>data))Inside.Show(f,this);
                }
            }catch{Inside.Say(this,"メンバーの登録や共有設定を確認してください。","チームの利用状況");}
            finally{RefreshMembers();}
        }
        void SyncTeam(){
            var status=links.All.ToDictionary(l=>l.Name,l=>l.Enabled?l.Status:"「AI をつなぐ」から設定できます");
            team.MuseLinked=MuseLink.Registered;
            status["Muse"]=links.MuseSource.Enabled?links.MuseSource.Status:team.MuseLinked?"01 のマスを押して自動取得を再開できます。":"「＋ ログイン」でこの番号に Muse を追加できます。";
            SetPersonal();
            team.SetLocal(data,teamAccounts,status,SelectedProvider);
        }
        void ActiveButton(Button b,bool selected){
            b.BackColor=selected?teal:Color.White;
            b.FlatAppearance.BorderColor=selected?teal:line;
            b.ForeColor=selected?Color.White:muted;
            b.AccessibleDescription=selected?"選択中":"未選択";
        }
        int TeamLayout(int w,int h,int y,int left,int gap,bool compact,bool narrow){
            int width=w-2*left;
            int bar=compact?29:34,heading=narrow?125:145;
            var font=narrow?small:Font;
            teamTitle.Text=team.Matrix?"自分   "+team.PersonalCount+" / 10":"AI の利用状況";
            teamTitle.Font=narrow?navFace:sectionFace;Place(teamTitle,left,y,heading,bar);
            int x=left+heading;
            int metricsWidth=narrow?270:317;
            PlaceButtons(metrics,new[]{60,72,105,78},x,x+metricsWidth,y,bar,3,font);
            for(int i=0;i<metrics.Length;i++){
                int id=HomeMetrics[i].Key;
                metrics[i].Enabled=!mask.Checked || id<2;
                ActiveButton(metrics[i],team.Metric==id);
            }
            x+=metricsWidth+gap;
            low.Enabled=!mask.Checked && (team.People.Count>0 || team.LowOnly);
            low.Font=font;
            low.Text=team.LowOnly?"全員を表示":"残り15%以下 "+team.LowCount+"人";
            ActiveButton(low,team.LowOnly);
            int edge=w-left;
            bool back=team.Page>0,forward=team.Page+1<team.Pages;
            prev.Visible=back;next.Visible=forward;
            bool compactNav=narrow && back && forward;
            if(forward){
                next.Text="次へ  ›";
                next.AccessibleName="次の AI を表示";
                next.Font=narrow?small:bold;
                int size=compactNav?51:78;
                edge-=size;Place(next,edge,y,size,bar);edge-=gap;
            }
            if(back){
                prev.Text=team.Page==1 && !compactNav?"‹  最初の AI":"‹  前へ";
                prev.AccessibleName=team.Page==1?"最初の AI に戻る":"前の AI を表示";
                prev.Font=narrow?small:bold;
                int size=compactNav?51:narrow?93:113;
                edge-=size;Place(prev,edge,y,size,bar);edge-=gap;
            }
            low.Visible=team.LowOnly||team.People.Count>0;
            if(low.Visible){int lw=narrow?122:146;edge-=lw;Place(low,edge,y,lw,bar);edge-=gap;}
            bool roomForAdd=team.Matrix && edge-x>=95;
            personalAdd.Visible=roomForAdd;
            if(roomForAdd){
                int widthAdd=Math.Min(narrow?105:123,edge-x);
                personalAdd.Font=narrow?small:bold;
                Place(personalAdd,x,y,widthAdd,bar);x+=widthAdd+gap;
            }
            teamStamp.Text=team.Masked?"非表示":team.Failed?"読取エラー":team.ReadAt==DateTime.MinValue?"確認中":
                "登録 "+team.People.Count+" 人"+(edge-x>167?"  ・  "+team.ReadAt.ToLocalTime().ToString("HH:mm:ss")+" 確認":"");
            tips.SetToolTip(teamStamp,UsageSchedule.Continuous?"登録したメンバーの共有先を15秒ごとに確認します。記録時刻と確認時刻は異なります。":
                "共有分は毎日 9 時と 18 時、または「更新」で読み直します。共有の停止や期限切れは15秒ごとに確認します。");
            teamStamp.TextAlign=ContentAlignment.MiddleRight;teamStamp.Visible=edge-x>49 && (team.People.Count!=0 || team.Failed || team.Masked);Place(teamStamp,x,y,Math.Max(1,edge-x),bar);
            y+=bar+(compact?5:8);
            int maxHeight=compact?Math.Max(160,Math.Min(224,h-399)):Math.Min(420,Math.Max(240,h-445));
            // Leave space for the AI selectors and task rows even on a short screen.
            if(team.Matrix)maxHeight=Math.Max(240,Math.Min(550,h-(compact?213:273)-(filterShown?(compact?35:41):0)-(compact?137:166)));
            if(agBar.Length>0)maxHeight=Math.Max(140,maxHeight-(compact?31:35));
            int actual=team.MeasureHeight(width,maxHeight,compact);
            Place(team,left,y,width,actual);
            return y+actual+(compact?7:12);
        }
    }
}
