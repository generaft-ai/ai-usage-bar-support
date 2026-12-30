using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal class Editor : Form
    {
        static readonly Color Ink = Color.FromArgb(32,40,68), Accent = Color.FromArgb(81,73,216),
            Muted = Color.FromArgb(88,101,132), Divider = Color.FromArgb(210,223,232);
        readonly ComboBox provider = new ComboBox(), state = new ComboBox();
        readonly TextBox task = new TextBox(), model = new TextBox(), label = new TextBox();
        readonly CheckBox track = new CheckBox();
        readonly NumericUpDown available = new NumericUpDown();
        readonly DateTimePicker reset = new DateTimePicker();
        readonly Button save, remove;
        readonly Label status;
        string selected = "", original;
        bool loading, dirty, blocked;
        public string SavedProvider { get; private set; }

        public Editor(Snapshot s, string selectedProvider, Func<Snapshot> current=null)
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96,96);
            Font = new Font("Meiryo UI", 10f);
            Text = "AI・残量の編集とメンバーの追加";
            ClientSize = new Size(536,625);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            BackColor = Color.FromArgb(255,255,255);
            ForeColor = Ink;

            Caption("AI 名",24,18,488,true);
            provider.MaxLength = 30;
            provider.DropDownHeight = 192;
            provider.Items.AddRange(s.Providers.Distinct(StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            Place(provider,24,43,488,28,"AI 名を選択または入力");
            status = Caption("",24,75,488,false);
            Rule(103);

            track.Text = "残りの利用枠を記録";
            track.Font = new Font(Font,FontStyle.Bold);
            track.ForeColor = Accent;
            Place(track,24,115,488,25,"残りの利用枠を記録");
            Caption("枠の名前",24,148,155,false);
            Caption("残り（%）",189,148,90,false);
            Caption("リセット日時（任意・現地時刻）",289,148,223,false);
            label.MaxLength = 24;
            Place(label,24,171,155,28,"枠の名前");
            available.DecimalPlaces = 1;
            available.Maximum = 100;
            available.TextAlign = HorizontalAlignment.Right;
            Place(available,189,171,90,28,"残りの割合");
            reset.Format = DateTimePickerFormat.Custom;
            reset.CustomFormat = "yyyy/MM/dd HH:mm";
            reset.ShowCheckBox = reset.ShowUpDown = true;
            Place(reset,289,171,223,28,"リセット日時を指定");
            Caption("日時の指定がない場合は30分、指定した場合も最長24時間で表示が消えます。",24,204,488,false);
            Rule(235);

            Caption("タスク（任意）",24,249,488,true);
            task.MaxLength = 160;
            Place(task,24,274,488,28,"タスクの短い説明");
            Caption("モデル（任意）",24,311,300,false);
            model.MaxLength = 48;
            Place(model,24,334,310,28,"モデル");
            Caption("状態",346,311,166,false);
            state.DropDownStyle = ComboBoxStyle.DropDownList;
            state.Items.AddRange(Feeds.States);
            Place(state,346,334,166,28,"タスクの状態");
            Caption("「作業中」「要確認」は5分後に「不明」になります。秘密情報は入力しないでください。",24,366,488,false);
            Rule(396);

            var folder = ActionButton("連携フォルダー",24,421,145,false);
            folder.Click += delegate {
                try
                {
                    Directory.CreateDirectory(Feeds.Folder);
                    Process.Start(new ProcessStartInfo(Feeds.Folder) { UseShellExecute=true });
                }
                catch (Exception) { Warn("連携フォルダーを開けませんでした。保存先のアクセス権を確認してください。"); }
            };
            Caption("複数のタスクや利用枠は、連携用の JSON を",183,411,329,false);
            Caption("このフォルダーに置くと一覧に反映されます。",183,434,329,false);
            Rule(476);

            var shared=ActionButton("＋ メンバーを追加",24,489,169,true);
            shared.Click+=delegate { Inside.Shell.StartMember(); };
            Caption("Gmail で招待・ファイルで受け取り",208,485,303,false);
            Caption("共有する内容は相手が選びます。",208,507,303,false);
            Rule(545);
            remove = ActionButton("手動分を削除",24,563,134,false);
            remove.ForeColor = Color.FromArgb(166,60,53);
            var cancel = ActionButton("キャンセル",282,563,110,false);
            save = ActionButton("保存",402,563,110,true);
            cancel.DialogResult = DialogResult.Cancel;
            cancel.CausesValidation = false;
            CancelButton = cancel;
            AcceptButton = save;

            provider.SelectionChangeCommitted += delegate {
                if (provider.SelectedItem!=null) provider.Text=provider.SelectedItem.ToString();
                SelectProvider();
            };
            provider.Leave += delegate { if (!cancel.Focused) SelectProvider(); };
            remove.Click += delegate { Commit(true); };
            save.Click += delegate { Commit(false); };
            track.CheckedChanged += delegate { EnableFields(); Changed(); };
            available.ValueChanged += delegate { Changed(); };
            reset.ValueChanged += delegate { Changed(); };
            state.SelectedIndexChanged += delegate { Changed(); };
            foreach (TextBox box in new[]{task,model,label}) box.TextChanged += delegate { Changed(); };
            var initial = s.Providers.FirstOrDefault(v=>String.Equals(v,selectedProvider,StringComparison.OrdinalIgnoreCase));
            LoadProvider(initial ?? "");
            ResumeLayout(true);
        }

        void Place(Control c,int x,int y,int width,int height,string accessibleName)
        {
            c.SetBounds(x,y,width,height);
            c.AccessibleName = accessibleName;
            c.TabIndex = Controls.Count;
            Controls.Add(c);
        }
        Label Caption(string text,int x,int y,int width,bool strong)
        {
            var c = new Label { Text=text, UseMnemonic=false, ForeColor=strong ? Ink : Muted,
                Font=strong ? new Font(Font,FontStyle.Bold) : new Font(Font.FontFamily,9f),
                TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true };
            Place(c,x,y,width,22,text);
            return c;
        }
        void Rule(int y) { Place(new Panel { BackColor=Divider },24,y,488,1,""); }
        Button ActionButton(string text,int x,int y,int w,bool primary)
        {
            var b=new Button { Text=text, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand,
                BackColor=primary ? Accent : Color.White, ForeColor=primary ? Color.White : Ink };
            b.FlatAppearance.BorderColor=primary ? Accent : Divider;
            b.FlatAppearance.MouseOverBackColor=primary ? Color.FromArgb(0,94,90) : Color.FromArgb(231,241,245);
            Place(b,x,y,w,38,text);
            return b;
        }
        void Changed() { if (!loading) dirty=true; }
        void EnableFields()
        {
            label.Enabled = available.Enabled = reset.Enabled = track.Checked;
        }
        void Warn(string text) { Inside.Say(this,text,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        bool Confirm(string text)
        {
            return Inside.Say(this,text,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        static string FileFor(string name)
        {
            return Path.Combine(Feeds.Folder,Feeds.ManualName(name)+".json");
        }
        static string ReadManual(string name)
        {
            if (name=="") return null;
            var f=new FileInfo(FileFor(name));
            if (!f.Exists) return null;
            if (f.Length>1048576 || (f.Attributes & FileAttributes.ReparsePoint)!=0) throw new FormatException();
            return File.ReadAllText(f.FullName);
        }
        static Map One(Map data,string key)
        {
            var array=Feeds.Get(data,key) as object[];
            if (array==null || array.Length>1 || (array.Length==1 && !(array[0] is Map))) throw new FormatException();
            return array.Length==0 ? null : (Map)array[0];
        }
        void LoadProvider(string name)
        {
            loading=true;
            try
            {
                selected=name;
                provider.Text=name;
                task.Text=model.Text="";
                state.SelectedItem="不明";
                track.Checked=false;
                available.Value=0;
                label.Text="手動枠";
                reset.Value=DateTime.Now.Date.AddDays(1);
                reset.Checked=false;
                original=null;
                blocked=false;
                status.ForeColor=Muted;
                status.Text="一覧から選ぶか、新しい名前を入力してください。名前だけでも登録できます。";
                original=ReadManual(name);
                if (original==null) return;
                Map data=Feeds.Parse(original);
                if ((Feeds.Get(data,"provider") as string)!=name) throw new FormatException();
                Map row=One(data,"sessions"), quota=One(data,"quotas");
                if (row!=null)
                {
                    if ((Feeds.Get(row,"id") as string)!="manual") throw new FormatException();
                    task.Text=Feeds.Get(row,"title") as string ?? "";
                    model.Text=Feeds.Get(row,"model") as string ?? "";
                    state.SelectedItem=Feeds.Get(row,"state") as string;
                    if (task.Text.Length==0 || state.SelectedIndex<0) throw new FormatException();
                }
                if (quota!=null)
                {
                    track.Checked=true;
                    label.Text=Feeds.Get(quota,"label") as string ?? "";
                    available.Value=(decimal)Feeds.Number(Feeds.Get(quota,"remaining"));
                    string time=Feeds.Get(quota,"resetAt") as string;
                    if (!String.IsNullOrWhiteSpace(time))
                    {
                        reset.Value=DateTimeOffset.Parse(time,CultureInfo.InvariantCulture).LocalDateTime;
                        reset.Checked=true;
                    }
                }
                status.Text="前回の手動入力を表示中です。保存すると観測時刻も更新されます。";
            }
            catch (Exception)
            {
                blocked=true;
                status.ForeColor=Color.FromArgb(166,60,53);
                status.Text="手動データを読み込めません。上書きを防ぐため、保存と削除を停止しました。";
            }
            finally
            {
                status.AccessibleName=status.Text;
                save.Enabled=!blocked;
                remove.Enabled=!blocked && original!=null;
                EnableFields();
                loading=dirty=false;
            }
        }
        bool SelectProvider()
        {
            if (loading) return false;
            string name=Feeds.Clean(provider.Text,30);
            name=provider.Items.Cast<string>().FirstOrDefault(p=>String.Equals(p,name,StringComparison.OrdinalIgnoreCase)) ?? name;
            if (name==selected) return true;
            if (dirty && selected=="" && name!="" && !File.Exists(FileFor(name)))
            {
                selected=provider.Text=name;
                return true;
            }
            if (dirty && !Confirm("入力中の変更を破棄して別の AI に切り替えますか？"))
            {
                provider.Text=selected;
                return false;
            }
            LoadProvider(name);
            return false;
        }
        void Commit(bool delete)
        {
            bool same=SelectProvider();
            if (blocked) return;
            if (selected=="") { Warn("AI 名を入力してください。"); provider.Focus(); return; }
            if (!same && (original!=null || delete || provider.Text!=selected)) return;
            string title=Feeds.Clean(task.Text,160);
            if (!delete)
            {
                if (title=="" && (model.Text.Trim()!="" || state.Text!="不明"))
                { Warn("モデルや状態を記録するにはタスクを入力してください。"); task.Focus(); return; }
                if (track.Checked && String.IsNullOrWhiteSpace(label.Text))
                { Warn("枠の名前を入力してください。"); label.Focus(); return; }
                if (track.Checked && reset.Checked && reset.Value<=DateTime.Now)
                { Warn("未来のリセット日時を指定するか、日時のチェックを外してください。"); reset.Focus(); return; }
                if (original!=null && !dirty && !Confirm("前回と同じ内容を現在の状況として記録し直しますか？")) return;
            }
            else if (original==null || !Confirm("「"+selected+"」の手動入力だけを削除しますか？\n自動取得した履歴や連携用 JSON は残ります。")) return;
            try
            {
                if (ReadManual(selected)!=original)
                {
                    Warn("編集中に手動データが変わりました。画面を開き直して確認してください。");
                    return;
                }
                if (delete) File.Delete(FileFor(selected));
                else Feeds.SaveManual(selected,title,state.Text,Feeds.Clean(model.Text,48),Feeds.Clean(label.Text,24),
                    track.Checked ? (decimal?)available.Value : null,reset.Checked ? reset.Value : DateTime.MinValue);
                SavedProvider=delete ? "" : selected;
                DialogResult=DialogResult.OK;
            }
            catch (Exception) { Warn("変更できませんでした。保存先のアクセス権とファイルを確認してください。"); }
        }
    }
}
