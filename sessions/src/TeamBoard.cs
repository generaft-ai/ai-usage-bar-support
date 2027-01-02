using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class TeamBoard:ShareForm
    {
        internal sealed class LineItem
        {
            internal string Name,Provider="",Task="—",Quota="—",Count="—",Plan="—",Paid="—",Detail="";
            internal DateTime Updated;
            internal bool Encrypted,Alert,Mail;
            internal int TaskRecords,RunningRecords;
            internal int? Conversations;
            internal decimal? Yen,Dollars;
            internal string Protection {get{return Encrypted?"暗号化":"平文";}}
        }
        internal static List<LineItem> Filter(IEnumerable<LineItem> input,string member,string ai,int mode)
        {
            return input.Where(r=>(member==null || member==r.Name) && (ai==null || ai==r.Provider) &&
                (mode==0 || mode==1 && r.Alert || mode==2 && !r.Encrypted || mode==3 && r.TaskRecords>0 ||
                 mode==4 && r.RunningRecords>0)).ToList();
        }
        internal static string Totals(List<LineItem> rows)
        {
            if(rows.Count==0)return "表示できる記録はありません";
            var paid=new AccountData();
            if(rows.Any(x=>x.Yen.HasValue))paid.Jpy=rows.Sum(x=>x.Yen);
            if(rows.Any(x=>x.Dollars.HasValue))paid.Usd=rows.Sum(x=>x.Dollars);
            int n=rows.Count(x=>x.Conversations.HasValue);
            int p=rows.Count(x=>x.Yen.HasValue || x.Dollars.HasValue);
            return "表示分　"+rows.Select(x=>x.Name).Distinct().Count()+" 人　／　タスク記録 "+rows.Sum(x=>x.TaskRecords)+" 件"+
                (rows.Any(x=>x.RunningRecords>0)?"（作業中 "+rows.Sum(x=>x.RunningRecords)+"）":"")+"　／　今月の会話 "+
                (n==0?"—":rows.Sum(x=>(long)(x.Conversations??0)).ToString("N0")+" 件（"+n+" 行）")+
                "　／　支払済み "+paid.Paid+(p==0?"":"（"+p+" 行）");
        }
        static DateTime Stamped(PromptItem p){return p.SharedUtc==DateTime.MinValue?p.Utc:p.SharedUtc;}
        static string When(DateTime utc){return utc==DateTime.MinValue?"—":utc.ToLocalTime().ToString("M/d HH:mm");}
        static string Source(PromptItem item)
        {
            return (item.SharedUtc==DateTime.MinValue?"単発":"自動")+"　"+When(item.Utc);
        }
        static string OrDash(string text){return String.IsNullOrEmpty(text)?"—":text;}
        static string Amount(Bill bill,decimal? value){return !value.HasValue?"—":(bill.Currency=="JPY"?"¥":"$")+MonthlyRow.Number(value);}
        internal static List<LineItem> Build(Peer peer,List<PromptItem> input,int errors,DateTime now)
        {
            var result=new List<LineItem>();
            string month=Activity.Period(now.ToLocalTime());
            bool available=peer.Enabled && !String.IsNullOrEmpty(peer.Folder);
            var source=available?input.Where(i=>i.Kind=="quota" || i.Kind=="task" ||
                ((i.Kind=="account" || i.Kind=="billing" || i.Kind=="activity") && PromptCenter.TargetMonth(i)==month)).ToList():new List<PromptItem>();
            if(source.Count==0)
            {
                string state=!peer.Enabled?"受け取り停止":peer.Folder==""?"受取先未設定":errors!=0?"要確認":"記録待ち";
                result.Add(new LineItem{Name=peer.Name,Encrypted=peer.Secret!="",Alert=errors!=0,Task=state,
                    Detail=state+"　"+(errors!=0?"共有先・鍵・暗号化設定・件数上限をご確認ください。":
                    !available?"「共有した記録」から受け取り設定を確認できます。":"共有済みのタスク、利用枠、今月の集計がありません。")});
                return result;
            }
            var stats=MonthlyRow.Build(month,new List<Activity>(),new List<Bill>(),
                source.Where(i=>i.Kind=="account" || i.Kind=="billing" || i.Kind=="activity")
                    .Select(i=>new KeyValuePair<string,PromptItem>(peer.Name,i)));
            foreach(var group in source.GroupBy(p=>p.Provider).OrderBy(x=>x.Key))
            {
                var r=new LineItem{Name=peer.Name,Provider=group.Key,Encrypted=peer.Secret!="",
                    Alert=errors!=0,Updated=group.Select(x=>Stamped(x)).Max()};
                var detail=new StringBuilder();
                var tasks=group.Where(x=>x.Kind=="task").OrderByDescending(x=>x.SharedUtc).ThenByDescending(x=>x.Utc).ToList();
                if(tasks.Count>0)
                {
                    r.TaskRecords=tasks.Count;
                    var active=tasks.Where(x=>x.SharedUtc!=DateTime.MinValue && x.SharedUtc>=now.AddMinutes(-30)).ToList();
                    r.RunningRecords=active.Count(x=>x.Text.StartsWith("作業中   ",StringComparison.Ordinal));
                    int review=active.Count(x=>x.Text.StartsWith("要確認   ",StringComparison.Ordinal) ||
                        x.Text.StartsWith("中断   ",StringComparison.Ordinal));
                    bool older=tasks.Any(x=>x.SharedUtc!=DateTime.MinValue && x.SharedUtc<now.AddMinutes(-30));
                    r.Alert|=older || review>0;
                    r.Task=(tasks.Count>1?tasks.Count+" 件　":"")+Feeds.Clean(tasks[0].Text,64);
                    if(active.Count>0)detail.Append("30 分以内に自動共有　作業中 ").Append(r.RunningRecords)
                        .Append(" 件　要確認・中断 ").Append(review).Append(" 件\r\n");
                    if(older)detail.Append("30 分を過ぎた自動共有は過去の記録です。\r\n");
                    detail.Append("タスクの記録（自動・単発）\r\n");
                    foreach(var item in tasks.Take(60))
                        detail.Append("  ").Append(Source(item)).Append(item.SharedUtc==DateTime.MinValue?"":"（共有 "+When(item.SharedUtc)+"）")
                            .Append("　").Append(Feeds.Clean(item.Text,256)).Append("\r\n");
                    if(tasks.Count>60)detail.Append("ほかの記録は「共有した記録」で確認できます。\r\n");
                }
                var quotas=group.Where(x=>x.Kind=="quota").OrderByDescending(x=>x.Utc).ToList();
                if(quotas.Count>0)
                {
                    var latest=quotas[0];
                    var label=Feeds.Clean(latest.Text,96);
                    int offset=label.IndexOf("残り ",StringComparison.Ordinal);
                    bool stale=latest.Utc<now.AddMinutes(-30);
                    r.Quota=(stale?"過去 ":"")+(offset>0?label.Substring(offset+3):label);
                    r.Alert|=stale;
                    detail.Append("利用枠の記録\r\n");
                    foreach(var p in quotas.Take(12))
                        detail.Append("  ").Append(Source(p)).Append(p.Utc<now.AddMinutes(-30)?"　過去の値　":"　")
                            .Append(Feeds.Clean(p.Text,220)).Append("\r\n");
                    if(quotas.Count>12)detail.Append("直近12件を表示しました。\r\n");
                }
                var row=stats.FirstOrDefault(x=>x.Provider==group.Key);
                if(row!=null)
                {
                    var a=row.Account;
                    var b=row.Bill;
                    var c=row.Activity;
                    r.Count=row.ActivityConflict?"競合":c==null?"—":c.Count.ToString("N0");
                    r.Plan=row.AccountConflict?"競合":a!=null && a.Plan!=""?a.Plan:row.Conflict?"競合":b==null?"—":OrDash(b.Plan);
                    r.Paid=row.AccountConflict?"競合":a==null?"—":a.Paid;
                    if(!row.ActivityConflict && c!=null)r.Conversations=c.Count;
                    if(!row.AccountConflict && a!=null){r.Yen=a.Jpy;r.Dollars=a.Usd;}
                    r.Alert|=row.ActivityConflict || row.AccountConflict || row.Conflict;
                    detail.Append(month).Append("　会話 ").Append(r.Count).Append("　プラン ").Append(r.Plan)
                        .Append("　支払済み ").Append(r.Paid).Append("\r\n");
                    if(a!=null)
                    {
                        detail.Append("  自動取得 ").Append(When(a.Stamp)).Append("　プラン取得元 ").Append(OrDash(a.Origin))
                            .Append("　最終支払日 ").Append(OrDash(a.PaidDay)).Append("　追加利用（支払とは別） ")
                            .Append(a.Meter.HasValue?"$"+MonthlyRow.Number(a.Meter):"—").Append("\r\n");
                    }
                    if(b!=null)
                    {
                        detail.Append("  本人登録 ").Append(When(b.Utc)).Append("　月額 ").Append(Amount(b,b.Fee))
                            .Append(b.Estimate?"　従量見積 ":"　従量申告 ").Append(Amount(b,b.Usage)).Append("　プラン ").Append(OrDash(b.Plan)).Append("\r\n");
                    }
                    if(c!=null)detail.Append("  会話数の集計 ").Append(When(c.Utc)).Append("　更新日数 ").Append(c.Days).Append(" 日\r\n");
                    if(row.ActivityConflict || row.AccountConflict || row.Conflict)
                        detail.Insert(0,"同じ時刻のデータに競合があり、該当する集計を除外しました。\r\n");
                }
                if(errors!=0)detail.Insert(0,"読み込めない記録または上限超過があります。鍵・共有先を確認してください。\r\n");
                r.Detail=detail.ToString().TrimEnd();
                result.Add(r);
            }
            return result;
        }

        readonly Func<Snapshot> data;
        readonly DataGridView grid;
        readonly ComboBox person,provider,mode;
        readonly Label summary,status,heading,totals;
        readonly TextBox detail;
        readonly Button refresh,protection;
        readonly Timer timer=new Timer{Interval=15000};
        List<LineItem> entries=new List<LineItem>();
        bool loading,busy,away;
        int epoch;
        string initialPerson,initialAI;
        internal TeamBoard(Func<Snapshot> get,string member="",string ai=""):base("メンバー別の利用状況  |  AI Usage Bar Sessions",1130,680)
        {
            data=get;initialPerson=member;initialAI=ai;
            L("メンバー別の利用状況",22,12,294,38,Heading);
            summary=L("",312,15,381,32,Strong);
            refresh=B("更新",700,13,96,Reload);
            B("共有した記録",804,13,152,OpenHistory,true);
            B("メンバーを追加",964,13,144,()=>OpenCenter(true));
            person=Combo("メンバー",22,69,236);
            provider=Combo("AI",270,69,190);
            mode=Combo("確認項目",472,69,156);
            mode.Items.AddRange(new[]{"すべての記録","要確認・過去の値","平文のみ","タスクあり","作業中（30 分内）"});
            mode.SelectedIndex=0;
            status=L("確認中…",640,65,468,35);
            totals=L("",22,107,1086,34,Strong);
            totals.BackColor=Color.White;totals.ForeColor=Teal;totals.Padding=new Padding(D(10),0,0,0);
            grid=Table("許諾されたメンバー別・AI 別の情報",22,147,1086,261,
                new[]{"メンバー","AI","タスクの記録","残り枠","会話数","プラン","支払済み","形式","更新日時"},
                new[]{123,158,0,101,80,116,126,83,125});
            grid.ShowCellToolTips=true;
            heading=L("内訳",22,412,870,32,Strong);
            protection=B("受け取り設定",910,412,198,Configure);
            detail=BodyBox("選択中のメンバーと AI の内訳",22,452,1086,124);
            L("会話・支払済みは今月の共有済みの行を合計。競合・不明は除外し、登録をまたぐ重複は判定しません。— は未共有・不明です。\n支払済みは領収書分で、申告・見積・返金は含みません。タスクは単発と自動の記録数で、同じ会話を含む場合があります。",
                22,579,1058,36);
            L("Copilot・Gemini の会話数は本人の送信記録です。組織の利用件数は右のボタンで確認できます。",22,636,736,28);
            B("組織の使用量",786,616,184,()=>WorkAdmin.ShowFor(this,provider.Text!=WorkAi.Gemini));
            CancelButton=B("閉じる",982,616,126,Close);
            grid.CurrentCellChanged+=delegate{if(!loading)Preview();};
            grid.CellDoubleClick+=delegate(object o,DataGridViewCellEventArgs e){if(e.RowIndex>=0)OpenHistory();};
            person.SelectedIndexChanged+=delegate{if(!loading)Render();};
            provider.SelectedIndexChanged+=delegate{if(!loading)Render();};
            mode.SelectedIndexChanged+=delegate{if(!loading)Render();};
            KeyPreview=true;KeyDown+=delegate(object o,KeyEventArgs e){if(e.KeyCode==Keys.F5)Reload();};
            timer.Tick+=delegate{Reload();};Shown+=delegate{Reload();timer.Start();};
        }
        LineItem Current{get{return grid.CurrentRow==null?null:grid.CurrentRow.Tag as LineItem;}}
        void Choices(ComboBox c,string head,IEnumerable<string> source)
        {
            var old=c.SelectedIndex>0?c.Text:null;
            var choices=new[]{head}.Concat(source.Where(x=>x!="").Distinct().OrderBy(x=>x)).ToArray();
            if(c.Items.Cast<string>().SequenceEqual(choices))return;
            c.BeginUpdate();c.Items.Clear();c.Items.AddRange(choices);
            c.SelectedIndex=old==null?0:Math.Max(0,Array.IndexOf(choices,old,1));c.EndUpdate();
        }
        void Render()
        {
            loading=true;grid.SuspendLayout();
            try
            {
                var keep=Current;int top=grid.FirstDisplayedScrollingRowIndex;
                Choices(person,"全メンバー",entries.Select(x=>x.Name));
                Choices(provider,"すべての AI",entries.Select(x=>x.Provider).Concat(new[]{WorkAi.Copilot,WorkAi.Gemini}));
                if(initialPerson!=""){
                    int n=person.Items.IndexOf(initialPerson);
                    if(n>0){
                        person.SelectedIndex=n;
                        if(initialAI!="" && entries.Any(x=>x.Name==initialPerson && x.Provider==initialAI))
                            provider.SelectedIndex=provider.Items.IndexOf(initialAI);
                    }
                    initialPerson=initialAI="";
                }
                grid.Rows.Clear();
                int selected=-1;
                var shown=Filter(entries,person.SelectedIndex<=0?null:person.Text,provider.SelectedIndex<=0?null:provider.Text,mode.SelectedIndex);
                totals.Text=Totals(shown);
                foreach(var r in shown)
                {
                    int index=grid.Rows.Add(r.Name,OrDash(r.Provider),r.Task,r.Quota,r.Count,r.Plan,r.Paid,r.Protection,When(r.Updated));
                    var row=grid.Rows[index];row.Tag=r;
                    if(r.Alert)row.Cells[8].Style.ForeColor=Color.FromArgb(158,64,26);
                    if(!r.Encrypted)row.Cells[7].Style.ForeColor=Color.FromArgb(158,64,26);
                    if(keep!=null && keep.Name==r.Name && keep.Provider==r.Provider)selected=index;
                }
                if(selected>=0)
                {
                    grid.CurrentCell=grid[0,selected];
                    if(top>0 && top<grid.Rows.Count)grid.FirstDisplayedScrollingRowIndex=top;
                }
                summary.Text=DateTime.Now.ToString("yyyy 年 MM 月")+"　"+entries.Select(x=>x.Name).Distinct().Count()+" 人登録　"+grid.Rows.Count+" 行表示";
                if(entries.Count>0)
                {
                    int plain=shown.Where(x=>!x.Encrypted).Select(x=>x.Name).Distinct().Count();
                    int alerts=shown.Count(x=>x.Alert);
                    status.Text="確認 "+checkedAt+"　・　15 秒ごと　・　要確認 "+alerts+" 行　・　平文 "+plain+" 人";
                    status.ForeColor=alerts>0 || plain>0?Color.FromArgb(158,64,26):Muted;
                }
            }
            finally{grid.ResumeLayout();loading=false;}
            Preview();
        }
        void Preview()
        {
            var r=Current;
            protection.Enabled=r!=null;
            protection.Text=r!=null && r.Mail?"メール連携の管理":r!=null && !r.Encrypted?"暗号化に切り替え":"受け取り設定";
            heading.Text=r==null?"内訳":r.Name+"　／　"+OrDash(r.Provider)+"　／　"+r.Protection+"　　更新 "+When(r.Updated);
            ShowText(detail,r==null?entries.Count==0?"「メンバーを追加」で相手ごとに登録します。許諾して共有された範囲だけが表示されます。":"選択条件に該当する記録はありません。":r.Detail);
        }
        string checkedAt="—";
        void Configure()
        {
            var r=Current;
            if(r==null)return;
            away=true;epoch++;
            try
            {
                if(r.Mail){Inside.Shell.StartMember();return;}
                var peers=Sharing.Load();
                var peer=peers.SingleOrDefault(p=>p.Name==r.Name);
                if(peer==null || (peer.Secret!="")!=r.Encrypted){Warn("登録が変わりました。更新後にもう一度選んでください。");return;}
                if(!r.Encrypted)
                {
                    using(var guide=new TeamUpgrade(peer))
                        if(Inside.Show(guide,this)!=DialogResult.OK)return;
                }
                using(var edit=new MemberDialog(peers,peer,false))Inside.Show(edit,this);
            }
            catch{Warn("設定を開けません。登録内容を確認してください。");}
            finally
            {
                away=false;
                if(!IsDisposed){entries.Clear();Render();Reload();}
            }
        }
        async void Reload()
        {
            if(away || busy || IsDisposed)return;
            int id=epoch;
            busy=true;refresh.Enabled=false;
            try
            {
                var next=await Task.Run(()=>{
                    var list=new List<LineItem>();
                    var now=DateTime.UtcNow;
                    foreach(var p in Sharing.Load())
                    {
                        int errors;
                        var rows=Sharing.ReadPeer(p,out errors);
                        list.AddRange(Build(p,rows,errors,now));
                    }
                    foreach(var v in MailRelay.Local.Inbox()){
                        var lines=Build(v.Peer,v.Items,v.Errors,now);
                        foreach(var row in lines){
                            row.Mail=true;
                            if(row.Provider==""){row.Task=v.Status;row.Detail=v.Status+"　「メール連携の管理」で確認できます。";}
                            else if(v.Items.Any(x=>x.Provider==row.Provider && x.Kind=="quota")){
                                var m=MemberUsage.Build(v.Peer,v.Items,v.Errors,now,fromMail:true);
                                var q=TeamGrid.Primary(m.Cells.FirstOrDefault(c=>c.Provider==row.Provider),false,now);
                                row.Quota=q==null?"—":(TeamGrid.Current(q,false,now)?"":"過去 ")+q.DisplayLabel+" "+q.Percent;
                            }
                        }
                        list.AddRange(lines);
                    }
                    return list;
                });
                if(IsDisposed || id!=epoch)return;
                entries=next;
                checkedAt=DateTime.Now.ToString("HH:mm:ss");
                status.Text="確認 "+checkedAt+"　・　15 秒ごとに再読込";
                status.ForeColor=Muted;
                Render();
            }
            catch
            {
                if(IsDisposed || id!=epoch)return;
                entries.Clear();Render();
                status.Text="設定または共有先を確認できません。登録内容を確認してください。";
                status.ForeColor=Color.FromArgb(158,64,26);
            }
            finally
            {
                busy=false;
                if(!IsDisposed){refresh.Enabled=true;if(id!=epoch && !away)Reload();}
            }
        }
        void OpenHistory(){OpenCenter(false);}
        void OpenCenter(bool add)
        {
            var r=Current;
            away=true;epoch++;
            try
            {
                if(add){Inside.Shell.StartMember();return;}
                using(var form=new PromptCenter(data,false,false,r==null?null:r.Name,
                    add || r==null || r.Provider==""?null:r.Provider))Inside.Show(form,this);
            }
            finally
            {
                away=false;
                if(!IsDisposed){entries.Clear();Render();Reload();}
            }
        }
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
