using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    // A link can open the preview, but only the dedicated consent button can
    // create an outgoing grant. Never put the fragment in a control or error.
    internal sealed class MailConsent : MailGuide
    {
        readonly string fragment;
        readonly Func<Snapshot> get;
        readonly List<CheckBox> providers=new List<CheckBox>();
        readonly CheckBox quotas,plans,counts,payments;
        readonly ComboBox duration;
        readonly Label status;
        readonly TextBox owner;
        readonly Button accept,cancel;
        MailLink pending;
        bool busy,finished;

        internal MailConsent(string fragment,Func<Snapshot> get)
            :base("利用状況の共有への招待  |  AI Usage Bar Sessions")
        {
            this.fragment=fragment;
            this.get=get;
            Copy("あなたの AI の利用状況を共有しますか？",24,7,490,39,Heading);
            Copy("この画面を開いただけでは共有されません。",523,11,263,33);
            Rule(51);
            Step("1","相手を確認する",63,140);
            owner=Add(new TextBox{ReadOnly=true,Text="招待を確認しています…",BackColor=Tint,ForeColor=TextInk,
                Font=Strong,BorderStyle=BorderStyle.FixedSingle},
                212,64,574,28,"招待元が申告したメールアドレス。本人確認は済んでいません");
            var warning=Band("このアドレスは相手の自己申告です。メールの送信元と見比べ、電話などでも本人に確認してください。\n心当たりがない場合は共有せずに閉じてください。リンクは他の人に送らないでください。",99,49);
            warning.BackColor=Color.FromArgb(255,247,231);
            warning.ForeColor=Color.FromArgb(120,75,10);

            Step("2","共有する AI と内容を選ぶ",159,250);
            Copy("Copilot・Gemini は任意です。残量は 01 の入力・指定ファイル分です。",318,158,468,28);
            for(int i=0;i<WorkAi.ShareSources.Length;i++){
                var name=WorkAi.ShareSources[i];
                providers.Add(Option(name,62+(i%4)*181,191+(i/4)*27,180,!WorkAi.Known(name)));
            }
            Rule(252);
            quotas=Option("残りの利用枠",62,258,174,true);
            quotas.Font=Strong;
            quotas.ForeColor=Indigo;
            Copy("01 の利用枠の種類（Claude の対象モデル名を含む）、残りの割合、確認した時刻",246,258,540,27,Strong).ForeColor=Indigo;
            plans=Option("契約プラン",62,286,174,false);
            Copy("今月のプラン名と取得元。Copilot と Gemini のプラン・料金は共有しません。",246,286,540,27);
            counts=Option("会話数",62,314,174,false);
            Copy("今月の件数と更新日数。Copilot と Gemini はこのアプリに記録した送信分のみ。",246,314,540,27);
            payments=Option("支払い・追加利用",62,342,174,false);
            Copy("今月の領収書の合計（円・米ドル）、最後の支払日、追加利用額（米ドル）",246,342,540,27);
            Rule(377);
            Step("3","期間を選ぶ",389,118);
            duration=Combo("共有期間",184,390,119);
            duration.Items.AddRange(new[]{"7 日間","30 日間"});
            duration.SelectedIndex=0;
            Copy("許可するとすぐに共有し、アプリの起動中は"+UsageSchedule.Timing("約 5 分ごと")+"に更新します。",318,388,468,29);
            Band("選んだ項目は、後から取得した分も暗号化して相手の Google Apps Script 経由で送ります。\n氏名、会話名、入力した指示、メール本文は送りません。「メンバーを招待」からいつでも止められます。\n共有を止めても、すでに相手が保存したコピーは残ることがあります。",429,74);
            status=Copy("招待を確認しています…",24,509,762,41,Strong);
            cancel=ActionButton("共有せずに閉じる",24,557,178,Close);
            accept=ActionButton("許諾して共有",588,557,198,AcceptShare,true);
            CancelButton=cancel;
            foreach(var box in Choices())box.CheckedChanged+=delegate{UpdateChoice();};
            duration.SelectedIndexChanged+=delegate{UpdateChoice();};
            EnableChoices(false);
            Shown+=Preview;
        }

        CheckBox Option(string name,int x,int y,int width,bool selected)
        {
            return Add(new CheckBox{Text=name,Checked=selected,AutoSize=false,UseMnemonic=false,
                Cursor=Cursors.Hand},x,y,width,27,name);
        }
        IEnumerable<CheckBox> Choices(){return providers.Concat(new[]{quotas,plans,counts,payments});}
        void EnableChoices(bool active)
        {
            foreach(var box in Choices())box.Enabled=active;
            duration.Enabled=active;
            accept.Enabled=false;
        }
        void UpdateChoice()
        {
            if(pending==null || busy || finished)return;
            var selected=providers.Where(p=>p.Checked).ToList();
            int n=selected.Count;
            bool work=selected.Any(p=>WorkAi.Known(p.Text));
            plans.Enabled=payments.Enabled=!work || selected.Any(p=>!WorkAi.Known(p.Text));
            if(!plans.Enabled)plans.Checked=payments.Checked=false;
            int fields=Choices().Count(p=>p.Checked)-n;
            bool missing=work && !counts.Checked && !quotas.Checked;
            accept.Enabled=n>0 && fields>0 && duration.SelectedIndex>=0 && !missing;
            status.ForeColor=accept.Enabled?Indigo:Dim;
            var chosen=String.Join("、",Choices().Skip(providers.Count).Where(b=>b.Checked).Select(b=>b.Text));
            status.Text=accept.Enabled?n+" つの AI　・　"+chosen+"　・　"+duration.Text+" 共有します。":
                missing?"Copilot と Gemini は「残りの利用枠」または「会話数」を選んでください。":
                "共有する AI と項目をそれぞれ 1 つ以上選んでください。";
        }
        void Failed(string message)
        {
            finished=true;
            pending=null;
            EnableChoices(false);
            status.ForeColor=Problem;
            status.Text=message;
            cancel.Text="閉じる";
            cancel.Enabled=true;
            cancel.Focus();
        }
        async void Preview(object sender,EventArgs args)
        {
            // Keep the recipient visible when the dialog needs vertical scrolling.
            owner.Focus();
            AutoScrollPosition=Point.Empty;
            try
            {
                var invitation=await Task.Run(()=>MailRelay.Local.Preview(fragment));
                if(IsDisposed || Disposing || finished)return;
                pending=invitation;
                owner.Text=pending.Name;
                owner.Select(0,0);
                EnableChoices(true);
                UpdateChoice();
            }
            catch
            {
                if(IsDisposed || Disposing || finished)return;
                owner.Text="確認できません";
                Failed("招待を確認できません。期限切れや使用済みの可能性があります。招待元に確認してください。");
            }
        }
        async void AcceptShare()
        {
            if(busy || finished || pending==null || !accept.Enabled)return;
            busy=true;
            cancel.Enabled=false;
            EnableChoices(false);
            status.Text="選択した内容を暗号化して送信しています…";
            bool needsRefresh;
            try
            {
                var grant=pending;
                grant.Providers=providers.Where(b=>b.Checked).Select(b=>b.Text).ToArray();
                grant.Quotas=quotas.Checked;grant.Plans=plans.Checked;
                grant.Counts=counts.Checked;grant.Payments=payments.Checked;
                int days=duration.SelectedIndex==0?7:30;
                var snapshot=get();
                if(snapshot==null)throw new InvalidOperationException();
                needsRefresh=await Task.Run(()=>MailRelay.Local.Accept(grant,fragment,days,snapshot));
            }
            catch
            {
                if(!IsDisposed && !Disposing)
                    Failed("共有開始の結果を確認できません。「メンバーを招待」で共有状態をご確認ください。");
                return;
            }
            finally{busy=false;}
            if(IsDisposed || Disposing)return;
            finished=true;
            if(needsRefresh && !UsageSchedule.Continuous)
                Inside.Say(this,"共有を開始しました。選んだ項目に未取得または前回の記録があります。\n今すぐ確認するには、ホームの「更新」か通知領域の「今すぐ更新」を押してください。確認できた項目を共有先にも送ります。","共有開始");
            DialogResult=DialogResult.OK;
            Close();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            // Enter is never an implicit acknowledgement, even when a button
            // has focus. Space on the focused button remains accessible.
            if((keyData & Keys.KeyCode)==Keys.Enter && !duration.DroppedDown)return true;
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(busy && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;return;}
            base.OnFormClosing(e);
            if(!e.Cancel)finished=true;
        }
    }
}
