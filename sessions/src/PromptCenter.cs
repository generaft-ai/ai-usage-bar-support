using System;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed partial class PromptCenter : ShareForm
    {
        sealed class Item
        {
            internal string Person;
            internal PromptItem Entry;
        }
        sealed class View
        {
            internal List<Item> Entries=new List<Item>();
            internal Dictionary<string,string> Status=new Dictionary<string,string>();
            internal int Errors;
            internal List<string> Mail=new List<string>();
        }
        readonly Func<Snapshot> getData;
        readonly ListBox members;
        readonly DataGridView table;
        readonly TextBox preview,search;
        readonly ComboBox provider,period,kind;
        readonly Label state,stamp,count,detail;
        readonly Button edit,remove,add,invite,refresh,saveTemplate;
        readonly Timer timer=new Timer{Interval=15000};
        readonly CheckBox mask;
        List<Peer> peers=new List<Peer>();
        List<Item> shown=new List<Item>();
        View view=new View();
        MonthlyView report;
        bool loading,busy,invalid;
        int epoch;
        string initialAI,requestedMember;
        string PersonName { get { return members.SelectedIndex>0 ? members.SelectedItem as string : null; } }
        bool MailSelected { get { return members.SelectedIndex>peers.Count; } }
        void MailSettings(){
            if(mask.Checked){Warn("「内容を隠す」を解除してください。");return;}
            Inside.Shell.StartMember();ReadSettings(PersonName);
        }
        internal PromptCenter(Func<Snapshot> get,bool hidden=false,bool startAdd=false,string initialMember=null,string targetAI=null,string targetMonth=null):base("共有した記録  |  AI Usage Bar Sessions",1060,684)
        {
            SuspendLayout();
            getData=get;initialAI=targetAI;
            L("共有した記録",22,13,240,36,Heading);
            L("共有された内容だけを、この PC の現地時刻で表示します。",22,51,500,25);
            mask=Add(new CheckBox{Text="内容を隠す",Checked=hidden},296,17,125,30);
            add=B("ファイルで追加",464,17,164,()=>Setup(null,false));
            invite=B("Gmail で自動連携",637,17,213,MailSettings,true);
            B("自分の履歴・共有",859,17,179,Write,true);
            L("共有メンバー",22,89,207,25,Strong);
            members=Add(new ListBox{BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=D(49),IntegralHeight=false,ForeColor=Ink},22,124,208,349,"表示するメンバー");
            members.DrawItem+=Draw;
            edit=B("設定・受け取り先",22,482,208,()=>{if(MailSelected)MailSettings();else if(Selected!=null)Setup(Selected,false);});
            remove=B("登録を解除",22,525,208,Forget);
            state=L("",22,562,208,65);
            B("月別の利用状況・料金",22,629,208,Monthly,true);
            provider=Combo("AI で絞り込み",246,91,148);
            kind=Combo("種類",403,91,118);kind.Items.AddRange(new[]{"全種類","送信文","本人入力","タスク","利用枠","会話数","プラン・料金","自動取得","定型文"});kind.SelectedIndex=0;
            period=Combo("期間",530,91,124);period.Items.AddRange(new[]{"全期間","今日","過去7日","過去30日"});period.SelectedIndex=0;
            if(!String.IsNullOrEmpty(targetMonth)){period.Items.Add(targetMonth);period.SelectedIndex=4;}
            L("検索",665,90,38,27);
            search=Add(new TextBox{MaxLength=120},705,91,238,27,"本文・表示名を検索");
            refresh=B("更新",952,87,86,Reload);
            table=Table("共有されたプロンプトと観測記録",246,124,792,289,new[]{"送信・観測・登録日時","メンバー","AI","種別","内容"},new[]{175,114,115,80,0});
            table.VirtualMode=true;
            table.CellValueNeeded+=HistoryCell;
            count=L("",246,416,770,28);
            detail=L("内容",246,446,784,28,Strong);
            preview=BodyBox("共有された内容の全文",246,478,792,136);
            stamp=L("",246,620,520,47);
            saveTemplate=B("定型文に保存",773,629,144,SaveTemplate);saveTemplate.Enabled=false;
            B("閉じる",928,629,110,Close);
            members.SelectedIndexChanged+=delegate{if(!loading)Filter();};
            members.DoubleClick+=delegate{if(MailSelected)MailSettings();else if(Selected!=null)Setup(Selected,false);};
            foreach(var b in new[]{provider,kind,period})b.SelectedIndexChanged+=delegate{if(!loading)Filter();};
            table.CurrentCellChanged+=delegate{if(!loading)Preview();};
            search.TextChanged+=delegate{if(!loading)Filter();};
            mask.CheckedChanged+=delegate{
                members.Invalidate();
                loading=true;
                try{search.Clear();search.Enabled=!mask.Checked;}finally{loading=false;}
                Filter();
            };
            search.Enabled=!hidden;
            timer.Tick+=delegate{Reload();};
            Shown+=delegate{ReadSettings(initialMember);timer.Start();if(startAdd && !invalid)Setup(null,false);};
            KeyPreview=true;
            KeyDown+=delegate(object o,KeyEventArgs e){if(e.KeyCode==Keys.F5)Reload();if(e.KeyCode==Keys.Escape)Close();};
            ResumeLayout(true);
        }
        Peer Selected {get{return members.SelectedIndex>0 && members.SelectedIndex<=peers.Count?peers[members.SelectedIndex-1]:null;}}
        void Draw(object sender,DrawItemEventArgs e)
        {
            if(e.Index<0 || e.Index>=members.Items.Count)return;
            var r=e.Bounds;
            bool focus=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(focus?Color.FromArgb(211,240,237):Color.White))e.Graphics.FillRectangle(b,r);
            if(focus)using(var b=new SolidBrush(Teal))e.Graphics.FillRectangle(b,r.Left,r.Top,D(4),r.Height);
            string name=members.Items[e.Index].ToString(),line;
            if(e.Index==0)line=(members.Items.Count-1)+" 人を登録";
            else if(!view.Status.TryGetValue(name,out line))line="確認中";
            if(mask.Checked && e.Index>0)name="メンバー "+e.Index;
            var flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(e.Graphics,name,Strong,new Rectangle(r.X+D(9),r.Y+D(3),r.Width-D(14),D(22)),focus?Teal:Ink,flags);
            TextRenderer.DrawText(e.Graphics,line,Small,new Rectangle(r.X+D(9),r.Y+D(25),r.Width-D(14),D(21)),Muted,flags);
            e.Graphics.DrawLine(Pens.AliceBlue,r.Left,r.Bottom-1,r.Right,r.Bottom-1);
        }
        void ReadSettings(string keep)
        {
            loading=true;epoch++;invalid=false;view=new View();shown.Clear();
            try{peers=Sharing.Load();}
            catch{peers=new List<Peer>();invalid=true;}
            members.Items.Clear();members.Items.Add("全メンバー");
            foreach(var p in peers)members.Items.Add(p.Name);
            members.SelectedIndex=keep==null?0:Math.Max(0,members.Items.IndexOf(keep));
            loading=false;
            add.Enabled=invite.Enabled=!invalid;
            Display(new View());requestedMember=keep;
            if(!invalid)Reload();
        }
        void Setup(Peer current,bool mail)
        {
            if(invalid)return;
            if(mask.Checked){Warn("設定を開くには「内容を隠す」を解除してください。");return;}
            using(var form=new MemberDialog(peers,current,mail))
                if(Inside.Show(form,this)==DialogResult.OK)ReadSettings(form.SelectedName);
        }
        void Write()
        {
            if(mask.Checked){Warn("自分の履歴を開くには「内容を隠す」を解除してください。");return;}
            using(var writer=new ShareWriter(getData()))Inside.Show(writer,this);
            Reload();
        }
        void ReportData()
        {
            if(report!=null)report.UpdateData(view.Entries.Where(x=>x.Entry.Kind!="template").Select(x=>new KeyValuePair<string,PromptItem>(x.Person,x.Entry)).ToList(),invalid || view.Errors!=0);
        }
        void Monthly()
        {
            if(mask.Checked){Warn("利用状況と料金を開くには「内容を隠す」を解除してください。");return;}
            using(var form=new MonthlyView(getData,PersonName))
            {
                report=form;
                try{
                    ReportData();
                    if(Inside.Show(form,this)!=DialogResult.OK)return;
                    loading=true;
                    members.SelectedIndex=Math.Max(0,members.Items.IndexOf(form.ShowPerson));
                    provider.SelectedIndex=1+provider.Items.Cast<string>().Skip(1).ToList().IndexOf(form.ShowAI);
                    if(period.Items.Count>4)period.Items.RemoveAt(4);
                    period.Items.Add(form.ShowMonth);period.SelectedIndex=4;
                    kind.SelectedIndex=0;search.Clear();
                }
                finally{report=null;loading=false;}
                Filter();
            }
        }
        void Forget()
        {
            var member=Selected;
            if(member==null || mask.Checked || !Confirm("「"+member.Name+"」の登録をこの PC から外しますか？\n元のファイルと実際の共有権限は変更されません。"))return;
            try{Sharing.Save(peers.Where(x=>x!=member).ToList());ReadSettings(null);}
            catch{Warn("登録を変更できませんでした。");}
        }
        // Reports use only the two structured summaries. Leave raw messages, tasks,
        // user-entered budgets and quota labels out of this view entirely.
        static bool SummaryRecord(PromptItem entry){return entry.Kind=="activity" || entry.Kind=="account";}
        static View Read(List<Peer> list,bool summaryOnly=false)
        {
            var next=new View();
            foreach(var p in list)
            {
                if(!p.Enabled){next.Status[p.Name]="受け取り停止中";continue;}
                if(String.IsNullOrEmpty(p.Folder)){next.Status[p.Name]="招待登録済み ・ 受取先未設定";continue;}
                try
                {
                    int errors;
                    var rows=Sharing.ReadPeer(p,out errors);
                    next.Errors+=errors;
                    next.Status[p.Name]=(p.Secret==""?"平文 ":"暗号 ")+rows.Count+" 件"+(errors!=0?" ・ 要確認":rows.Count==0?" ・ 共有待ち":" ・ 読み込み済み");
                    next.Entries.AddRange(rows.Where(entry=>!summaryOnly || SummaryRecord(entry)).Select(entry=>new Item{Person=p.Name,Entry=entry}));
                }
                catch{next.Errors++;next.Status[p.Name]="受け取り先を確認";}
            }
            try{
                var used=new HashSet<string>(list.Select(p=>p.Name),StringComparer.OrdinalIgnoreCase);
                foreach(var grant in MailRelay.Local.Inbox()){
                    string label=grant.Peer.Name;
                    while(!used.Add(label))label="メール / "+label;
                    next.Mail.Add(label);
                    next.Status[label]=grant.Status;
                    next.Errors+=grant.Errors;
                    foreach(var item in GrantedItems(grant,DateTime.UtcNow).Where(e=>!summaryOnly || SummaryRecord(e)))
                        next.Entries.Add(new Item{Person=label,Entry=item});
                }
            }catch{next.Errors++;}
            next.Entries=next.Entries.OrderByDescending(x=>x.Entry.Utc).ToList();
            return next;
        }
        // These rows live only in memory. Never add a mail grant to file-share settings.
        internal static IEnumerable<PromptItem> GrantedItems(MailView grant,DateTime now)
        {
            if(grant.Errors!=0 || grant.Status!="受信中" || grant.Peer==null || !grant.Peer.Enabled ||
                String.IsNullOrEmpty(grant.Peer.Secret))yield break;
            foreach(var item in grant.Items)
                if(item!=null && (item.Kind=="quota" || item.Kind=="account" || item.Kind=="activity") &&
                   item.SharedUtc.Kind==DateTimeKind.Utc && item.SharedUtc>=now.AddDays(-1) &&
                   item.SharedUtc<=now.AddMinutes(2) && item.Utc<=now.AddMinutes(2) &&
                   Feeds.Sources.Contains(item.Provider) && Sharing.Check(item)=="")yield return item;
        }
        internal static List<KeyValuePair<string,PromptItem>> ReportRows(out bool problems,bool summaryOnly=false)
        {
            var v=Read(Sharing.Load(),summaryOnly);problems=v.Errors>0;
            return v.Entries.Where(i=>i.Entry.Kind!="template").Select(i=>new KeyValuePair<string,PromptItem>(i.Person,i.Entry)).ToList();
        }
        async void Reload()
        {
            if(invalid){ReadSettings(null);return;}
            if(busy || IsDisposed)return;
            busy=true;refresh.Enabled=false;
            int current=epoch;var list=peers.ToList();
            try
            {
                var result=await Task.Run(()=>Read(list));
                if(!IsDisposed && epoch==current)Display(result);
            }
            catch{if(!IsDisposed && epoch==current)Display(new View{Errors=1});}
            finally
            {
                busy=false;
                if(!IsDisposed){refresh.Enabled=true;if(current!=epoch && !invalid)Reload();}
            }
        }
        void Display(View result)
        {
            view=result;
            ReportData();
            loading=true;
            var keep=requestedMember??PersonName;requestedMember=null;
            if(!members.Items.Cast<string>().Skip(1+peers.Count).SequenceEqual(result.Mail)){
                members.BeginUpdate();
                while(members.Items.Count>peers.Count+1)members.Items.RemoveAt(members.Items.Count-1);
                foreach(var label in result.Mail)members.Items.Add(label);
                members.EndUpdate();
            }
            members.SelectedIndex=keep==null?0:Math.Max(0,members.Items.IndexOf(keep));
            string ai=provider.Text;
            provider.Items.Clear();provider.Items.Add("すべての AI");
            foreach(var x in view.Entries.Select(z=>z.Entry.Provider).Distinct().OrderBy(x=>x))provider.Items.Add(x);
            if(initialAI!=null && view.Entries.Count>0){ai=initialAI;initialAI=null;}
            provider.SelectedIndex=Math.Max(0,provider.Items.IndexOf(ai));
            members.Invalidate();loading=false;
            stamp.ForeColor=invalid||view.Errors>0?Color.FromArgb(162,63,27):Muted;
            stamp.Text=invalid?"設定を読み取れません。上書きを防ぐため登録操作を停止しました。":
                "確認 "+DateTime.Now.ToString("HH:mm:ss")+"   ・   この画面で15秒ごとに更新"+
                (view.Errors==0?"   ・   表示名と日時は送信者を証明しません。":"   ・   読み取れない記録や上限超過があります。");
            Filter();
        }
        Item Current {get{int i=table.CurrentCellAddress.Y;return i<0 || i>=shown.Count?null:shown[i];}}
        // Only format visible records. Never retain an unmasked copy in a grid cell.
        void HistoryCell(object sender,DataGridViewCellValueEventArgs e)
        {
            if(e.RowIndex<0 || e.RowIndex>=shown.Count)return;
            var row=shown[e.RowIndex];
            switch(e.ColumnIndex){
                case 0:e.Value=Date(row.Entry);break;
                case 1:e.Value=mask.Checked?"—":row.Person;break;
                case 2:e.Value=row.Entry.Provider;break;
                case 3:e.Value=Kind(row.Entry);break;
                case 4:e.Value=mask.Checked?"非表示":Summary(row.Entry.Text);break;
            }
        }
        static bool Same(Item a,Item b)
        {
            return a!=null && b!=null && a.Person==b.Person && a.Entry.Provider==b.Entry.Provider && a.Entry.Kind==b.Entry.Kind &&
                a.Entry.Utc==b.Entry.Utc && a.Entry.Text==b.Entry.Text;
        }
        static bool Matches(Item item,string query,bool phrase)
        {
            // Preserve matches across the separator between a person's label and text.
            if(query.Length==0)return true;
            if(phrase)return (item.Person+" "+item.Entry.Text).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
            return item.Person.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                item.Entry.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        }
        void Filter()
        {
            if(loading)return;
            loading=true;
            var old=Current;
            var person=Selected;
            remove.Enabled=person!=null && !mask.Checked;
            edit.Enabled=(person!=null || MailSelected) && !mask.Checked;
            edit.Text=MailSelected?"Gmail 連携の管理":"設定・受け取り先";
            state.Text=MailSelected?"本人が許可した最新の利用状況です。共有停止後は表示から外れます。":
                person==null?"Gmail 連携の最新の記録とファイル共有を表示します。":
                !person.Enabled?"停止中です。設定から受け取りを再開できます。":
                person.Folder==""?"返信で届いたファイルか専用の共有フォルダーを設定してください。":
                "元の共有ファイルが削除されると、次回確認時に表示から外れます。";
            int range=period.SelectedIndex;
            var start=range==0?DateTime.MinValue:DateTime.Today.AddDays(range==1?0:range==2?-6:-29);
            string month=range==4?period.Text:null;
            string ai=provider.SelectedIndex<=0?null:provider.Text;
            string type=kind.SelectedIndex==0?null:kind.Text;
            string q=search.Text.Trim();
            bool phrase=q.Contains(" ");
            string selectedName=PersonName;
            shown=view.Entries.Where(m=>(selectedName==null || m.Person==selectedName) && (ai==null || m.Entry.Provider==ai)
                && (type==null || Kind(m.Entry)==type) &&
                (range==0 || (month!=null?TargetMonth(m.Entry)==month:m.Entry.Utc.ToLocalTime()>=start)) &&
                Matches(m,q,phrase)).ToList();
            int top=table.FirstDisplayedScrollingRowIndex;
            table.SuspendLayout();
            try{
                if(table.RowCount-shown.Count>128)table.Rows.Clear();
                if(table.RowCount!=shown.Count)table.RowCount=shown.Count;
                if(shown.Count!=0){
                    int index=old==null?-1:shown.FindIndex(i=>Same(i,old));
                    int target=Math.Max(0,index);
                    if(table.CurrentCellAddress.Y!=target)table.CurrentCell=table[0,target];
                    if(index<0)top=0;
                    if(top>=0 && top<shown.Count && top!=table.FirstDisplayedScrollingRowIndex)table.FirstDisplayedScrollingRowIndex=top;
                }
                table.Invalidate();
            }finally{table.ResumeLayout();}
            count.Text="表示 "+shown.Count.ToString("N0")+" / "+view.Entries.Count.ToString("N0")+" 件     ・     新しい順     ・     送信文は送信日時、会話数・料金は集計・登録日時";
            loading=false;Preview();
        }
        internal static string TargetMonth(PromptItem item)
        {
            if(item.Kind=="billing")return Bill.Parse(item).Month;
            if(item.Kind=="account")return AccountData.Parse(item).Month;
            if(item.Kind=="activity")return Activity.Parse(item).Month;
            return Activity.Period(item.Utc.ToLocalTime());
        }
        bool CanSaveTemplate(Item i)
        {
            return i!=null && !mask.Checked && (i.Entry.Kind=="prompt" || i.Entry.Kind=="manual" || i.Entry.Kind=="template");
        }
        void SaveTemplate()
        {
            var i=Current;
            if(CanSaveTemplate(i) && Confirm("相手の許可がある本文だけを保存してください。受け取りを停止しても定型文は残ります。保存画面を開きますか？"))
                Studio.OpenTemplate(this,i.Entry.Text);
        }
        void Preview()
        {
            var i=Current;
            saveTemplate.Enabled=CanSaveTemplate(i);
            if(mask.Checked){detail.Text="内容は非表示です";ShowText(preview,"");return;}
            detail.Text=i==null?"内容":i.Person+"    /    "+i.Entry.Provider+"    /    "+Kind(i.Entry)+"    "+(i.Entry.Kind=="template"?"共有登録 ":"")+Date(i.Entry);
            ShowText(preview,i!=null?i.Entry.Text:members.Items.Count==1?"「Gmail で自動連携」から招待できます。\r\nファイルが届いている場合は「ファイルで追加」から取り込んでください。":
                "該当する履歴がありません。受け取り先・招待コード・絞り込みをご確認ください。");
        }
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
