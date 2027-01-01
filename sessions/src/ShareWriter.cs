using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class ShareWriter : ShareForm
    {
        sealed class Option
        {
            internal Row Row;
            public override string ToString()
            {
                return (Row.Utc==DateTime.MinValue?"日時不明":Row.Utc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"))+
                    "   "+Summary(Row.Title)+"   ·   "+Row.Id.Substring(0,Math.Min(8,Row.Id.Length));
            }
        }
        readonly Snapshot snapshot;
        readonly ComboBox ai,sessions,source;
        readonly DataGridView grid;
        readonly Label status,total,caption;
        readonly TextBox detail,find;
        readonly Button read,include,review;
        readonly CheckBox sharePlan,shareCost,shareBudget;
        readonly List<PromptItem> picked=new List<PromptItem>();
        List<PromptItem> candidates=new List<PromptItem>();
        bool loading;
        int ticket;
        internal ShareWriter(Snapshot data):base("自分の履歴・共有",973,665)
        {
            snapshot=data;
            L("自分の履歴・共有",22,12,416,38,Heading);
            L("共有したい記録だけを選び、追加します。最後に確認して保存するまで、外部には渡りません。",22,53,890,23);
            L("AI",22,85,162,25,Strong);
            L("種類",212,85,155,25,Strong);
            L("会話名・ID を検索",406,85,354,25,Strong);
            ai=Combo("AI を選択",22,114,178);
            ai.Items.AddRange(data.Providers.ToArray());
            source=Combo("元の記録",212,114,180);
            source.Items.AddRange(new[]{"送信プロンプト","タスク・状態","利用枠","月別の会話数","プラン・料金・予算"});
            find=Add(new TextBox{MaxLength=100},406,114,332,29,"自分の会話名・ID を検索");
            B("別の AI・手入力で追加",750,109,201,Manual);
            sessions=Combo("対象の会話",22,159,716);
            sharePlan=Add(new CheckBox{Text="プラン名"},22,154,135,32);
            shareCost=Add(new CheckBox{Text="月額・従量料金"},168,154,173,32);
            shareBudget=Add(new CheckBox{Text="月間予算"},352,154,147,32);
            foreach(var check in new[]{sharePlan,shareCost,shareBudget})
                check.CheckedChanged+=delegate{if(!loading)Reset();};
            read=B("この会話を読み込む",750,154,201,Read,true);
            status=L("",22,195,923,28);
            grid=Table("自分の記録",22,229,929,164,new[]{"送信・観測日時","種類","内容"},new[]{179,106,0});
            caption=L("内容",22,397,915,27,Strong);
            detail=BodyBox("記録の全文",22,429,929,120);
            include=B("＋ 選択した1件を追加",740,559,211,()=>Pick(Current),true);
            total=L("",22,558,410,38,Strong);
            L("追加後に別の AI や会話を選べます。",410,561,316,30);
            B("閉じる",603,608,115,Close);
            review=B("確認して共有",731,608,220,Review,true);
            ai.SelectedIndexChanged+=delegate{if(!loading)ListSessions();};
            source.SelectedIndexChanged+=delegate{if(!loading)ListSessions();};
            sessions.SelectedIndexChanged+=delegate{if(!loading)Reset();};
            find.TextChanged+=delegate{if(!loading)ListSessions();};
            grid.CurrentCellChanged+=delegate{if(!loading)Preview();};
            loading=true;ai.SelectedIndex=0;source.SelectedIndex=0;loading=false;
            ListSessions();UpdateTotal();
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(picked.Count>0 && e.CloseReason==CloseReason.UserClosing && !Confirm("未保存の選択を破棄して閉じますか？"))e.Cancel=true;
            };
        }
        internal static PromptItem TemplateItem(string text,DateTime registeredUtc)
        {
            var item=new PromptItem{Provider="共通",Kind="template",Text=text,Utc=registeredUtc};
            string problem=Sharing.Check(item);
            if(problem!="")throw new FormatException(problem);
            return item;
        }
        // A template is not a prompt submission. Do not access any additional history.
        internal static void ShareTemplate(IWin32Window owner,Snapshot snap,string text)
        {
            try
            {
                var item=TemplateItem(text,DateTime.UtcNow);
                using(var dialog=new ShareReview(new List<PromptItem>{item}))
                    if(Inside.Show(dialog,owner)==DialogResult.OK)
                        Inside.Say(owner,"暗号化した定型文を保存しました。相手への送信は行っていません。","定型文の共有");
            }
            catch(FormatException e){Inside.Say(owner,e.Message,"定型文の共有");}
        }
        internal static List<PromptItem> Own(Row row)
        {
            if(row==null || row.Id==null || row.Id.StartsWith("feed:") || row.Id.StartsWith("manual:"))return new List<PromptItem>();
            var source=row.Provider=="Claude Code" || row.Provider=="Codex" || row.Provider=="Grok"
                ?LocalPrompts.Read(row):MorePrompts.Read(row);
            return source.Where(x=>x!=null && x.Kind=="prompt" && x.Provider==row.Provider && x.Session==row.Id && Sharing.Check(x)=="")
                .OrderByDescending(x=>x.Utc).Take(500).ToList();
        }
        void ListSessions()
        {
            loading=true;sessions.BeginUpdate();sessions.Items.Clear();
            var query=find.Text.Trim();
            var rows=snapshot.Rows.Where(r=>source.SelectedIndex<2 && r.Provider==ai.Text && !snapshot.Children.Contains(r.Key) &&
                (query=="" || (r.Title+" "+r.Id).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0))
                .OrderByDescending(r=>r.Utc);
            foreach(var r in rows)sessions.Items.Add(new Option{Row=r});
            sessions.SelectedIndex=sessions.Items.Count>0?0:-1;
            sessions.EndUpdate();
            sessions.Enabled=find.Enabled=source.SelectedIndex<2;
            sessions.Visible=source.SelectedIndex!=4;
            foreach(var check in new[]{sharePlan,shareCost,shareBudget})
            {
                check.Visible=source.SelectedIndex==4;check.Checked=false;
            }
            loading=false;Reset();
        }
        void Reset()
        {
            ticket++;
            bool quota=source.SelectedIndex==2;
            bool counts=source.SelectedIndex==3,billing=source.SelectedIndex==4;
            read.Enabled=quota || counts || (billing && (sharePlan.Checked || shareCost.Checked || shareBudget.Checked)) || sessions.SelectedIndex>=0;
            read.Text=counts?"月別の会話数を表示":billing?"登録した料金を表示":quota?"利用枠を表示":source.SelectedIndex==1?"タスクを表示":"この会話を読み込む";
            Fill(new List<PromptItem>(),billing?"共有したい項目だけにチェックを入れてください。通貨・登録日時も含まれます。":
                !read.Enabled?"該当する会話がありません。本人が日時と送信文を指定して追加できます。":
                counts?"最終更新月ごとの会話数と更新日数です。タイトルや本文は含みません。":
                quota?"取得済みの利用枠を表示します。新しい照会は行いません。":
                sessions.Items.Count.ToString("N0")+" 件の会話   ・   記録がない場合、会話名から送信文を推測しません。");
        }
        async void Read()
        {
            var selection=sessions.SelectedItem as Option;
            string provider=ai.Text;
            var list=new List<PromptItem>();
            int index=source.SelectedIndex;
            int id=++ticket;
            read.Enabled=false;
            Fill(list,"記録を確認中…");
            try
            {
                if(index==3)
                    list.AddRange(Activity.Local(snapshot).Where(a=>a.Provider==provider).Select(a=>a.Item()));
                else if(index==4)
                {
                    foreach(var b in Bill.Load().Where(b=>b.Provider==provider).OrderByDescending(b=>b.Month))
                    {
                        if(!sharePlan.Checked)b.Plan="";
                        if(!shareCost.Checked)b.Fee=b.Usage=null;
                        if(!shareBudget.Checked)b.Budget=null;
                        if(b.Plan!="" || b.Fee!=null || b.Usage!=null || b.Budget!=null)list.Add(b.Item());
                    }
                    if(list.Count==0){Fill(list,"該当する登録がありません。「月別の利用状況・料金」→「自分のプラン・料金を編集」で先に登録してください。");return;}
                }
                else if(index==2)
                {
                    foreach(var q in snapshot.Quotas.Where(x=>x.Provider==provider && !x.LocalMeter && !ClaudeWeb.IsWeb(x) && !(x.Detail??"").StartsWith("Claude Desktop") && x.Fresh(DateTime.UtcNow)))
                        list.Add(new PromptItem{Provider=provider,Utc=q.Utc,Kind="quota",Text=q.Label+"   残り "+q.Percent+"（"+q.Detail+"）"});
                }
                else if(selection!=null)
                {
                    var r=selection.Row;
                    if(index==1)list.Add(new PromptItem{Provider=r.Provider,Utc=r.Utc,Kind="task",Text=r.State+"   "+r.Title});
                    else list=await Task.Run(()=>Own(r));
                }
                if(id!=ticket || IsDisposed)return;
                list=list.Where(i=>Sharing.Check(i)=="").ToList();
                Fill(list,list.Count==0?"共有できる記録がありません。本文・時刻が不明な記録や機密情報の疑いがあるものは除外します。":
                    list.Count+" 件を表示中   ・   本文を確認し、個人情報や秘密情報がないものだけを追加してください。");
            }
            catch{if(!IsDisposed && ticket==id)Fill(new List<PromptItem>(),"記録を読み取れません。形式とアクセス権を確認してください。");}
            finally{if(!IsDisposed && ticket==id)read.Enabled=true;}
        }
        void Fill(List<PromptItem> items,string message)
        {
            loading=true;
            candidates=items;grid.Rows.Clear();
            foreach(var x in items)grid.Rows.Add(Date(x),Kind(x),Summary(x.Text));
            status.Text=message;
            loading=false;Preview();
        }
        PromptItem Current{get{return grid.CurrentRow==null || grid.CurrentRow.Index>=candidates.Count?null:candidates[grid.CurrentRow.Index];}}
        void Preview()
        {
            var x=Current;
            caption.Text=x==null?"内容":x.Provider+"  /  "+Kind(x)+"    "+Date(x);
            ShowText(detail,x==null?"":x.Text);
            include.Enabled=x!=null;
        }
        void UpdateTotal()
        {
            review.Enabled=picked.Count>0;total.Text="共有候補    "+picked.Count+" / "+Sharing.MaxItems+" 件";
            review.Text="確認して共有  （"+picked.Count+"）";
        }
        void Pick(PromptItem item)
        {
            if(item==null)return;
            if(picked.Count>=Sharing.MaxItems){Warn("一度に共有できるのは100件までです。");return;}
            var error=Sharing.Check(item);
            if(error!=""){Warn(error);return;}
            if((item.Kind=="activity" || item.Kind=="billing") && picked.Any(x=>x.Kind==item.Kind && x.Provider==item.Provider &&
                PromptCenter.TargetMonth(x)==PromptCenter.TargetMonth(item)))
            {Warn("この AI の同じ月の記録は選択済みです。差し替えるには、確認画面で以前の記録を外してください。");return;}
            if(picked.Any(x=>x.Utc==item.Utc && x.Kind==item.Kind && x.Provider==item.Provider && x.Text==item.Text))
            {Warn("この記録はすでに追加されています。");return;}
            picked.Add(item);UpdateTotal();
        }
        void Manual()
        {
            using(var entry=new ManualPrompt(ai.Text))
                if(Inside.Show(entry,this)==DialogResult.OK)Pick(entry.Value);
        }
        void Review()
        {
            if(picked.Count==0)return;
            using(var dialog=new ShareReview(picked))
            {
                if(Inside.Show(dialog,this)==DialogResult.OK)
                {
                    picked.Clear();
                    status.Text="ファイルを保存しました。共有先への配置または招待メールへの添付で渡せます。";
                }
            }
            UpdateTotal();
        }
    }
    internal sealed class ManualPrompt : ShareForm
    {
        readonly TextBox ai,body;
        readonly DateTimePicker date;
        internal PromptItem Value;
        internal ManualPrompt(string provider):base("送信した内容を入力",604,443)
        {
            L("手入力で追加",22,14,510,35,Heading);
            L("記録のない AI にも対応します。共有先で「本人入力」と表示されます。",22,51,556,24);
            L("AI 名",22,90,220,23,Strong);L("送信日時（この PC の現地時刻）",261,90,320,23,Strong);
            ai=Add(new TextBox{Text=provider,MaxLength=48},22,119,220,27,"AI 名");
            date=Add(new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="yyyy/MM/dd HH:mm:ss",ShowCheckBox=true},261,119,320,27,"実際の送信日時");
            date.Checked=false;
            L("実際に送った本文",22,160,521,25,Strong);
            body=BodyBox("送信文",22,191,559,141,true);
            L("送信先のサービスへの再送は行いません。個人情報や秘密情報は入力しないでください。",22,338,561,26);
            B("キャンセル",303,386,131,Close);
            B("候補に追加",444,386,137,Save,true);
        }
        void Save()
        {
            if(!date.Checked){Warn("実際に送信した日時を選んでください。");return;}
            if(body.Text.Length>Sharing.MaxText){Warn("8,000文字以内で入力してください。");return;}
            var when=DateTime.SpecifyKind(date.Value,DateTimeKind.Unspecified);
            if(TimeZoneInfo.Local.IsInvalidTime(when) || TimeZoneInfo.Local.IsAmbiguousTime(when)){Warn("この日時を一意に判定できません。");return;}
            Value=new PromptItem{Provider=ai.Text.Trim(),Kind="manual",Text=body.Text,Utc=when.ToUniversalTime()};
            var check=Sharing.Check(Value);
            if(check!=""){Warn(check);return;}
            DialogResult=DialogResult.OK;
        }
    }
    internal sealed class ShareReview : ShareForm
    {
        readonly List<PromptItem> items;
        readonly DataGridView grid;
        readonly TextBox body,code,secret;
        readonly Label total;
        readonly Button export,remove;
        readonly CheckBox consent,direct,secure;
        internal ShareReview(List<PromptItem> selected):base("共有内容の確認と許諾",805,696)
        {
            items=selected;
            bool template=items.Any(x=>x.Kind=="template");
            L("共有内容の確認と許諾",22,12,482,38,Heading);
            total=L("",534,18,239,26,Strong);
            L("招待コード",22,66,106,24,Strong);
            code=Add(new TextBox{MaxLength=64},132,65,383,28,"招待された場合はメール内のコードを入力");
            direct=Add(new CheckBox{Text="招待なしで直接渡す"},540,63,234,30);
            L(template?"定型文の日時は今回の共有登録日時です。AI への送信件数には含めません。":"招待元のメールと実際の宛先を確認してください。コードは取り違え防止用です。",22,100,754,23);
            grid=Table("共有するすべての項目",22,136,760,165,new[]{template?"共有登録日時":"送信・観測日時","AI","種別","内容"},new[]{174,125,94,0});
            L("選択した項目の全文",22,311,378,27,Strong);
            remove=B("この項目を外す",622,306,160,RemoveItem);
            body=BodyBox("共有対象の本文",22,347,760,120);
            secure=Add(new CheckBox{Text="暗号化する",Font=Strong,Checked=true},22,481,135,30);
            secure.Enabled=!template;
            L("相手から受け取った共有鍵",160,482,192,27,Strong);
            secret=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=100},359,481,423,28,"この相手の共有鍵");
            L(template?"定型文は暗号化して共有します。招待コードと共有鍵は別です。\n受け取る人が「メンバーの設定」で発行する鍵を、本人を確認できる別の安全な経路で受け取ってください。":"受け取る人が「メンバーの設定」で発行する鍵を別経路で受け取ってください。招待コードとは別です。\n暗号化を外すと、保存先の閲覧者全員が AI 名・日時・種類・選択した本文・招待コードを読めます。",22,513,763,54);
            consent=Add(new CheckBox{Text="相手と内容を確認し、上記の選択項目だけを共有することに同意します。",Font=Strong},22,577,760,36);
            B("戻る",442,630,106,Close);
            export=B("許諾して共有ファイルを保存",557,630,225,Save,true);
            grid.CurrentCellChanged+=delegate{Preview();};
            code.TextChanged+=delegate{consent.Checked=false;ValidateChoice();};
            direct.CheckedChanged+=delegate{consent.Checked=false;code.Enabled=!direct.Checked;ValidateChoice();};
            secure.CheckedChanged+=delegate{consent.Checked=false;secret.Enabled=secure.Checked;secret.Clear();ValidateChoice();};
            secret.TextChanged+=delegate{consent.Checked=false;ValidateChoice();};
            consent.CheckedChanged+=delegate{ValidateChoice();};
            Fill();
        }
        void Preview()
        {
            int n=grid.CurrentRow==null?-1:grid.CurrentRow.Index;
            ShowText(body,n<0 || n>=items.Count?"":items[n].Text);
        }
        void Fill()
        {
            grid.Rows.Clear();
            foreach(var x in items)grid.Rows.Add(Date(x),x.Provider,Kind(x),Summary(x.Text));
            total.Text="共有する項目   "+items.Count+" 件";
            remove.Enabled=items.Count!=0;
            consent.Checked=false;ValidateChoice();Preview();
        }
        void RemoveItem()
        {
            if(grid.CurrentRow!=null){items.RemoveAt(grid.CurrentRow.Index);Fill();}
        }
        void ValidateChoice()
        {
            export.Enabled=items.Count>0 && consent.Checked && (direct.Checked || code.Text.Trim()!="");
        }
        void Save()
        {
            if(items.Count==0 || !consent.Checked)return;
            string id;
            try{id=direct.Checked?"":Invitation.Normalize(code.Text);if(!direct.Checked && id=="")throw new FormatException();}
            catch{Warn("招待メールにある32文字のコードだけを入力してください。");return;}
            var key=secure.Checked?secret.Text.Trim():"";
            if(secure.Checked && !ShareProtection.Valid(key)){Warn("相手が発行した専用の共有鍵を確認してください。");secret.Focus();return;}
            using(var f=new SaveFileDialog{Filter="AI 共有ファイル (*.ai-share.json)|*.ai-share.json",
                FileName="prompts-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+Sharing.Extension,RestoreDirectory=true,AddExtension=false,OverwritePrompt=false})
            {
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                string path=f.FileName.EndsWith(Sharing.Extension,StringComparison.OrdinalIgnoreCase)?f.FileName:f.FileName+Sharing.Extension;
                string protection=key==""?"平文で保存すると、この場所の閲覧者全員が内容を読めます。":"暗号化します。相手の鍵の末尾を照合してください　"+ShareProtection.Fingerprint(key);
                if(!Confirm(protection+"\n選択した "+items.Count+" 件をこの場所に保存しますか？\n\n"+path))return;
                try{Sharing.Export(path,items,id,key);DialogResult=DialogResult.OK;}
                catch(FormatException e){Warn(e.Message);}
                catch{Warn("保存できません。PC に保存されたフォルダーを使い、既存のファイルと異なる名前を選んでください。");}
            }
        }
    }
}
