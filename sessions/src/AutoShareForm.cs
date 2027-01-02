using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class AutoShareForm : ShareForm
    {
        static readonly int[] Days={7,30,90};
        const int Extra=29+44;
        readonly Func<Snapshot> getData;
        readonly TextBox alias,code,folder,preview,detail,secret;
        readonly ComboBox duration;
        readonly CheckBox[] providers;
        readonly CheckBox plans,payments,counts,quotas,consent,secure;
        readonly Button start,stop,chooseTasks,prepare;
        readonly DataGridView active;
        readonly Label heading;
        AutoLink reviewed;
        ShareTask[] selectedTasks=new ShareTask[0];
        string[] values;

        internal AutoShareForm(Func<Snapshot> getData):base("自動共有の設定と停止",980,773+Extra)
        {
            this.getData=getData;
            int dy=Extra;
            L("自動共有",20,8,132,38,Heading);
            L("共有は任意です。選んだタスクは表示名を固定し、今後の本文や送信文は自動共有しません。",151,12,696,30);
            CancelButton=B("閉じる",854,9,104,Close);

            L("1   共有先と範囲",20,55,248,28,Strong);
            L("共有期間",284,55,76,28,Strong);
            duration=Combo("共有期間",363,54,103);
            foreach (int day in Days) duration.Items.Add(day+" 日間");
            duration.SelectedIndex=0;
            L("相手の表示名",20,91,112,26,Strong);
            alias=Add(new TextBox {MaxLength=48},138,91,328,28,"相手の表示名（この PC だけで使用）");
            L("招待コード",20,129,112,26,Strong);
            code=Add(new TextBox {MaxLength=128},138,129,328,28,"届いた招待コード（32 桁の 16 進数）");
            folder=Add(new TextBox {ReadOnly=true,BackColor=Color.White},20,169,307,28,"共有先の同期済みフォルダー");
            B("フォルダー選択",335,165,131,Pick);
            L("表示名はこの PC だけで使います。招待コードは本人確認や暗号化には使えません。相手と自分だけにアクセス権がある場所を選んでください。",20,203,446,45);
            L("共有する AI",20,251,446,24,Strong);
            providers=WorkAi.ShareSources.Select((p,i)=>i<6?Option(p,20+(i%3)*149,276+(i/3)*29,147):
                Option(p,20+(i-6)*224,334,222)).ToArray();
            L("Copilot と Gemini は本人が登録した 01 の残量と、このアプリに記録した送信件数・日数だけを選べます。組織の集計は共有しません。",20,363,446,44);
            L("共有する項目",20,338+dy,446,24,Strong);
            plans=Option("プラン名・取得元",20,364+dy,210);
            payments=Option("支払額・最終支払日・追加利用額",232,364+dy,240);
            counts=Option("今月の会話数・更新日数",20,393+dy,210);
            quotas=Option("最新の利用枠の残り（%）",232,393+dy,240);
            secure=Add(new CheckBox{Text="暗号化する",Font=Strong,Checked=true},20,429+dy,139,28);
            chooseTasks=B("＋ タスクを選択（0 件）",169,425+dy,297,PickTasks);
            L("相手からの共有鍵",20,467+dy,142,27,Strong);
            secret=Add(new TextBox{MaxLength=100,UseSystemPasswordChar=true},169,466+dy,297,29,"この相手の共有鍵");
            secure.CheckedChanged+=delegate{
                ClearTasks();secret.Enabled=secure.Checked;secret.Clear();UpdateProviders();
            };
            foreach(var p in providers)p.CheckedChanged+=delegate{ClearTasks();UpdateProviders();};
            B("共有する内容を確認",20,506+dy,446,Preview);

            L("2   現在の内容と今後の共有範囲",492,55,466,28,Strong);
            preview=BodyBox("共有する相手・場所・期限・項目と現在の値",492,91,466,210+dy);
            L("共有鍵は受け取る側の「メンバーの設定」で発行し、招待メールや同期先とは別の安全な経路で受け取ります。暗号化を外すと、フォルダーを開ける全員が読めます。タスクの自動共有は暗号化が必要です。",492,309+dy,466,70);
            L("招待コード・共有 ID・AI 名・日時も記録します。起動中は"+UsageSchedule.Timing("約5分ごと")+"に上書きし、月が変わると新しい月の情報を共有します。",492,382+dy,466,53);
            consent=Add(new CheckBox {Font=Strong,Text="共有先・期限・暗号化の設定を確認し、選んだ範囲で今後取得する値も自動共有することに同意します。"},
                492,443+dy,466,52);
            start=B("自動共有を開始",492,506+dy,466,BeginSharing,true);

            heading=L("自動共有の一覧",20,558+dy,406,30,Strong);
            prepare=B("暗号化への切替を準備",434,554+dy,215,Prepare);
            B("一覧を更新",657,554+dy,112,delegate { Reload(null); });
            stop=B("選択した共有を停止",777,554+dy,181,StopSharing);
            active=Table("自動共有の一覧",20,598+dy,938,98,
                new[]{"相手","期限（現地時刻）","共有する項目","状態"},
                new[]{146,167,299,0});
            detail=BodyBox("選択中の共有先と対象 AI",20,703+dy,938,52);
            active.CurrentCellChanged+=delegate { ShowActive(); };
            consent.CheckedChanged+=delegate { start.Enabled=consent.Checked && reviewed!=null; };
            foreach (var box in new[]{alias,code,folder,secret}) box.TextChanged+=delegate { ResetReview(); };
            duration.SelectedIndexChanged+=delegate { ResetReview(); };
            Reload(null);
        }
        CheckBox Option(string label,int x,int y,int width)
        {
            var box=Add(new CheckBox {Text=label,Font=Small},x,y,width,27);
            box.CheckedChanged+=delegate { ResetReview(); };
            return box;
        }
        void Pick()
        {
            using (var dialog=new FolderBrowserDialog {Description="相手と同期済みの専用フォルダーを選択",ShowNewFolderButton=false})
                if (Inside.Show(dialog,this)==DialogResult.OK) folder.Text=dialog.SelectedPath;
        }
        void ClearTasks()
        {
            selectedTasks=new ShareTask[0];
            chooseTasks.Text="＋ タスクを選択（0 件）";
            ResetReview();
        }
        void UpdateProviders()
        {
            bool onlyWork=providers.Any(p=>p.Checked) && providers.Where(p=>p.Checked).All(p=>WorkAi.Known(p.Text));
            chooseTasks.Enabled=secure.Checked && !onlyWork;
            plans.Enabled=payments.Enabled=!onlyWork;
            if(onlyWork)plans.Checked=payments.Checked=false;
            ResetReview();
        }
        void PickTasks()
        {
            var data=getData();
            var selected=providers.Where(p=>p.Checked).Select(p=>p.Text).ToArray();
            if(selected.Length==0 || data==null){Warn("先に共有する AI を選択してください。");return;}
            using(var pick=new ShareTaskPicker(data,selected,selectedTasks))
                if(Inside.Show(pick,this)==DialogResult.OK)
                {
                    selectedTasks=pick.Result;
                    chooseTasks.Text="タスクを選択（"+selectedTasks.Length+" 件）";
                    ResetReview();
                }
        }
        void ResetReview()
        {
            reviewed=null;
            values=null;
            consent.Checked=false;
            consent.Enabled=start.Enabled=false;
            ShowText(preview,"左側で相手と共有範囲を指定し、「共有する内容を確認」を押してください。\r\n\r\n"+
                "現在取得できない値も、選んだ項目なら取得できた時点から共有します。");
        }
        static string Scopes(AutoLink link)
        {
            return String.Join("、",new[]{link.Plans?"プラン名・取得元":null,
                link.Payments?"支払額・最終支払日・追加利用額":null,link.Counts?"会話数・更新日数":null,
                link.Quotas?"残り利用枠":null,link.Tasks.Length>0?"タスク "+link.Tasks.Length+" 件":null}.Where(x=>x!=null));
        }
        static string Until(AutoLink link)
        {
            return link.UntilUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
        }
        static string Destination(AutoLink link,bool expand=false)
        {
            return "相手　"+link.Name+"   ／   "+Until(link)+" まで\n共有先　"+link.Folder+
                "\n招待コード　"+link.Invite+"\n対象 AI　"+String.Join("、",link.Providers)+"\n対象項目　"+Scopes(link)+
                "\n保護　"+(link.Secret==""?"平文（フォルダー閲覧者が読めます）":"暗号化 ・ 鍵の末尾 "+ShareProtection.Fingerprint(link.Secret))+
                (!expand || link.Tasks.Length==0?"":"\n固定表示名と状態・日時　"+String.Join("、",link.Tasks.Select(t=>t.Provider+"「"+t.Label+"」")));
        }
        static bool Overlap(string a,string b)
        {
            a=a.TrimEnd('\\')+"\\";
            b=b.TrimEnd('\\')+"\\";
            return a.StartsWith(b,StringComparison.OrdinalIgnoreCase) || b.StartsWith(a,StringComparison.OrdinalIgnoreCase);
        }
        AutoLink Selection()
        {
            string invite;
            try { invite=Invitation.Normalize(code.Text); }
            catch (FormatException) { invite=""; }
            string name=alias.Text.Trim();
            var links=AutoShare.Load();
            if (links.Count>=AutoShare.MaxLinks) { Warn("共有先の登録上限に達しました。不要な共有を停止してください。");return null; }
            if (name=="" || Regex.IsMatch(name,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]") ||
                links.Any(x=>String.Equals(name,x.Name,StringComparison.OrdinalIgnoreCase)))
            { Warn("登録済みの相手と重複しない表示名を入力してください。");alias.Focus();return null; }
            if (invite=="" || links.Any(x=>x.Invite==invite))
            { Warn("未登録の招待コードを入力してください。半角の 0～9 と a～f で 32 桁です。");code.Focus();return null; }
            if (folder.Text=="" || Overlap(folder.Text,Feeds.Root) || links.Any(x=>Overlap(x.Folder,folder.Text)))
            { Warn("アプリの保存先や他の相手の共有先とは別の、同期済みの専用フォルダーを選んでください。");return null; }
            Sharing.ValidateSource(folder.Text);
            if (!Directory.Exists(folder.Text)) { Warn("共有専用のフォルダーが見つかりません。");return null; }
            var selected=providers.Where(x=>x.Checked).Select(x=>x.Text).ToArray();
            var key=secure.Checked?secret.Text.Trim():"";
            if(secure.Checked && (!ShareProtection.Valid(key) || links.Any(x=>x.Secret==key)))
            {Warn("この相手専用の共有鍵を別経路で受け取り、入力してください。");secret.Focus();return null;}
            if (selected.Length==0 || !(plans.Checked || payments.Checked || counts.Checked || quotas.Checked || selectedTasks.Length>0))
            { Warn("共有する AI と項目をそれぞれ 1 つ以上選んでください。");return null; }
            if(selected.Any(WorkAi.Known) && !counts.Checked && !quotas.Checked)
            { Warn("Copilot と Gemini は残量または会話数を選んでください。");return null; }
            return new AutoLink {Name=name,Invite=invite,Folder=folder.Text,Providers=selected,Secret=key,Tasks=selectedTasks.ToArray(),
                Plans=plans.Checked,Payments=payments.Checked,Counts=counts.Checked,Quotas=quotas.Checked,
                UntilUtc=DateTime.UtcNow.AddDays(Days[duration.SelectedIndex])};
        }
        static List<PromptItem> Collect(Snapshot data,AutoLink link)
        {
            if (data==null) throw new InvalidOperationException();
            var items=AccountData.ForShare(data,link);
            foreach (var item in items)
                if (Sharing.Check(item)!="" || !link.Providers.Contains(item.Provider) ||
                    !(item.Kind=="activity" && link.Counts || item.Kind=="quota" && link.Quotas ||
                      item.Kind=="account" && (link.Payments || link.Plans))) throw new FormatException();
            ShareTask.Append(data,link,items);
            return items;
        }
        // Account records are stamped anew at collection. Compare actual values,
        // not the clock tick that happens to be assigned as their creation time.
        static string[] Values(IEnumerable<PromptItem> items)
        {
            return items.Select(p=>p.Kind+"\n"+p.Provider+"\n"+(p.Kind=="quota" || p.Kind=="task"?Date(p):"")+"\n"+p.Text).ToArray();
        }
        void Review(AutoLink link,List<PromptItem> items)
        {
            ResetReview();
            var body=new StringBuilder(Destination(link,true));
            body.Append("\n\n現在の内容　").Append(items.Count).Append(" 件\n");
            if (items.Count==0) body.Append("現時点で共有できる値はありません。\n");
            body.Append("未取得の値も、取得後は選んだ範囲で自動共有します。\n");
            foreach (var p in items)
                body.Append("\n").Append(p.Provider).Append("  ／  ").Append(Date(p)).Append("\n").Append(p.Text).Append("\n");
            ShowText(preview,body.ToString());
            reviewed=link;
            values=Values(items);
            consent.Enabled=true;
            preview.Focus();
        }
        void Preview()
        {
            ResetReview();
            try
            {
                var link=Selection();
                if (link!=null) Review(link,Collect(getData(),link));
            }
            catch { Warn("内容を確認できません。保存した設定と共有フォルダーの同期状態をご確認ください。"); }
        }
        void BeginSharing()
        {
            var link=reviewed;
            if (link==null || !consent.Checked) return;
            if (!Confirm(Destination(link)+"\n\n表示された保存方式で、選んだ項目を"+UsageSchedule.Timing("約 5 分ごと")+"に上書きします。"+
                "\n停止後も相手のコピーや同期サービスの履歴は残る場合があります。\n\nこの内容で自動共有を開始しますか？"))
            { consent.Checked=false;return; }
            bool attempted=false;
            try
            {
                var data=getData();
                var current=Collect(data,link);
                if (link.UntilUtc<=DateTime.UtcNow) { ResetReview();Warn("期限を過ぎました。範囲を確認し直してください。");return; }
                if (!Values(current).SequenceEqual(values))
                {
                    Review(link,current);
                    Warn("確認後に値が変わりました。最新の内容を確認してから同意してください。");
                    return;
                }
                attempted=true;
                AutoShare.Start(link,data);
            }
            catch
            {
                ResetReview();
                Warn("共有を開始できません。設定・同期先・書き込み権限を確認してください。"+
                    (attempted?"初回のファイルが残っている場合は共有先をご確認ください。":""));
                return;
            }
            alias.Clear();code.Clear();folder.Clear();secret.Clear();secure.Checked=true;ClearTasks();duration.SelectedIndex=0;
            foreach (var c in providers.Concat(new[]{plans,payments,counts,quotas})) c.Checked=false;
            Reload(link.Id);
        }
        AutoLink Selected
        {
            get { return active.CurrentRow==null ? null : active.CurrentRow.Tag as AutoLink; }
        }
        void Prepare()
        {
            var link=Selected;
            if(link==null || link.Secret!="")return;
            if(!Confirm("相手　"+link.Name+"\n対象　"+String.Join("、",link.Providers)+"\n項目　"+Scopes(link)+
                "\n\n入力中の下書きを置き換え、表示名、招待コード、対象 AI と項目だけを引き継ぎます。"+
                "\nまだ平文の自動共有は停止しません。新たな送信も行いません。"+
                "\n\n切り替え用の下書きを作りますか？"))return;
            secure.Checked=true;ClearTasks();folder.Clear();secret.Clear();
            alias.Text=link.Name;code.Text=link.Invite;duration.SelectedIndex=0;
            foreach(var p in providers)p.Checked=link.Providers.Contains(p.Text);
            plans.Checked=link.Plans;payments.Checked=link.Payments;
            counts.Checked=link.Counts;quotas.Checked=link.Quotas;
            ResetReview();
            ShowText(preview,"暗号化への切り替え　／　"+link.Name+"\n\n"+
                "1. 下の一覧で同じ相手の平文の共有を停止します。下書きは残ります。\n"+
                "2. 相手の受け取り設定で暗号化を有効にし、別の安全な経路で共有鍵を受け取ります。\n"+
                "3. 新しい専用フォルダーと共有鍵を指定し、共有期間と項目を選び直して確認・同意します。");
            stop.Focus();
        }
        void ShowActive()
        {
            var link=Selected;
            stop.Enabled=link!=null;
            prepare.Enabled=link!=null && link.Secret=="";
            ShowText(detail,link==null?"自動共有の登録はありません。":
                String.Join("、",link.Providers)+"  ／  "+Scopes(link)+"\n"+link.Folder+"  ／  "+AutoShare.Status(link.Id));
        }
        void Reload(string selectedId)
        {
            ResetReview();
            active.Rows.Clear();
            try
            {
                var links=AutoShare.Load();
                heading.Text="自動共有の一覧　"+links.Count+" 件";
                foreach (var link in links)
                {
                    int row=active.Rows.Add(link.Name,Until(link),(link.Secret==""?"平文 ・ ":"暗号化 ・ ")+Scopes(link),
                        link.UntilUtc<=DateTime.UtcNow?"期限終了":AutoShare.Status(link.Id));
                    active.Rows[row].Tag=link;
                    if (link.Id==selectedId) active.CurrentCell=active.Rows[row].Cells[0];
                }
                ShowActive();
            }
            catch
            {
                heading.Text="自動共有の設定を読み取れません";
                stop.Enabled=prepare.Enabled=false;
                ShowText(detail,"この PC の設定を確認し、一覧を更新してください。共有先には前回のファイルが残っている場合があります。");
            }
        }
        void StopSharing()
        {
            var link=Selected;
            if (link==null || !Confirm(Destination(link)+"\n\n自動共有を停止し、共有ファイルの内容を空にします。"+
                "相手のコピーや同期サービスの履歴は残る場合があります。\n停止しますか？")) return;
            try
            {
                bool cleared=AutoShare.Stop(link.Id);
                Reload(null);
                if(link.Secret=="" && alias.Text==link.Name && code.Text==link.Invite && secure.Checked)
                    ShowText(preview,"平文の自動共有を停止しました。暗号化した共有はまだ始まっていません。\n\n"+
                        "受け取り側の暗号化を有効にし、相手専用の共有鍵を別の安全な経路で受け取ります。\n"+
                        "新しい専用フォルダーと共有鍵を指定し、期限・項目・共有内容を確認してください。");
                if (!cleared) Warn("停止後のファイル消去を確認できません。共有先の前回の内容とアクセス権を確認してください。");
            }
            catch { Reload(null);Warn("停止を確認できません。共有フォルダーのアクセス権とこの PC の設定を確認してください。"); }
        }
    }
}
