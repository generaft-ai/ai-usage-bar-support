using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    // Edits one local account cell. Nothing is written or fetched by this page.
    internal sealed class PersonalEditor : ShareForm
    {
        readonly int slot;
        readonly PersonalBook book;
        readonly ComboBox ai,method;
        readonly TextBox nickname,path,secret;
        readonly Label guide,sourceTitle,record;
        readonly Button browse,remove;
        readonly CheckBox second;
        readonly ComboBox[] labels=new ComboBox[2];
        readonly TextBox[] values=new TextBox[2];
        readonly DateTimePicker[] resets=new DateTimePicker[2];
        readonly List<Control> manual=new List<Control>();
        readonly List<string> methods=new List<string>();
        PersonalEntry original;
        internal PersonalEntry Result;
        internal bool Remove;
        string Service {get{return ai.SelectedItem as string??"";}}
        string Mode {get{return method.SelectedIndex<0?"":methods[method.SelectedIndex];}}

        internal PersonalEditor(int slot,string provider,List<string> providers,PersonalBook book,PersonalReading reading)
            :base("自分のアカウント "+slot.ToString("00"),704,474)
        {
            this.slot=slot;
            this.book=book;
            bool fixedAI=!String.IsNullOrEmpty(provider);
            L("自分のアカウント  "+slot.ToString("00"),22,11,284,39,Heading);
            L("ここで追加した残量は、この PC だけに表示します。",311,13,372,36);
            L("AI",23,61,217,24,Strong);
            ai=Combo("残量を見る AI",23,89,220);
            ai.Items.AddRange((fixedAI?new[]{provider}:providers.Distinct().ToArray()));
            ai.Enabled=!fixedAI;
            L("行の表示名",261,61,145,24,Strong);
            L("任意 ・ 同じ行の AI に共通です",417,61,265,24);
            nickname=Add(new TextBox{MaxLength=14,Text=book.RowName(slot)??""},261,89,420,27,"行の表示名（14 文字まで）");
            L("残量の取得方法",23,128,215,24,Strong);
            method=Combo("残量の取得方法",23,156,220);
            guide=L("",261,127,420,63);
            Add(new Panel{BackColor=Line},23,199,658,1);

            manual.Add(L("利用枠",23,211,213,26,Strong));
            manual.Add(L("残り（%）",249,211,114,26,Strong));
            manual.Add(L("次のリセット日時（任意）",383,211,279,26,Strong));
            manual.Add(L("1",26,245,24,26,Strong));
            for(int i=0;i<2;i++){
                int y=245+46*i;
                if(i==1){
                    second=Add(new CheckBox{Text="2",Cursor=Cursors.Hand},25,y,42,26,"2 つ目の利用枠を追加");
                    manual.Add(second);
                }
                string n=(i+1)+" つ目の";
                labels[i]=Add(new ComboBox{DropDownStyle=ComboBoxStyle.DropDown,MaxLength=24},68,y,163,26,n+"利用枠の名前");
                values[i]=Add(new TextBox{MaxLength=7,TextAlign=HorizontalAlignment.Right},249,y,113,26,n+"残りの割合（%）");
                resets[i]=Add(new DateTimePicker{ShowCheckBox=true,Format=DateTimePickerFormat.Custom,
                    CustomFormat="yyyy/MM/dd  HH:mm",Checked=false},383,y,297,27,n+"リセット日時");
                manual.AddRange(new Control[]{labels[i],values[i],resets[i]});
            }
            second.CheckedChanged+=delegate{ToggleSecond();};
            manual.Add(L("「2」にチェックで 2 枠目を追加。表示は日時の指定がなければ 30 分、指定するとリセットまで（最長 24 時間）です。",23,321,658,38));

            sourceTitle=L("",23,216,659,29,Strong);
            path=Add(new TextBox{MaxLength=255},23,258,524,28,"この PC の取得先");
            browse=B("選択",560,253,121,Choose);
            secret=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=4096},23,258,658,28,"残量の確認用 Sakana API キー");
            record=L("",23,361,658,35);
            record.BackColor=Color.FromArgb(244,246,252);
            record.Padding=new Padding(D(9),0,D(8),0);
            Add(new Panel{BackColor=Line},23,408,658,1);
            remove=B("この AI の登録を外す",23,424,191,Unlink);
            CancelButton=B("キャンセル",393,424,129,()=>{DialogResult=DialogResult.Cancel;});
            B("保存してホームへ",531,424,150,SaveCell,true);
            method.SelectedIndexChanged+=delegate{SetMode();};
            ai.SelectedIndexChanged+=delegate{LoadCell(fixedAI?reading:null);};
            if(ai.Items.Count>0)ai.SelectedIndex=0;
        }
        void ToggleSecond(){
            labels[1].Enabled=values[1].Enabled=resets[1].Enabled=second.Checked;
        }
        void AddMethod(string id,string name){
            methods.Add(id);method.Items.Add(name);
        }
        void LoadCell(PersonalReading reading){
            original=book.Get(slot,Service);
            remove.Visible=original!=null;
            method.Items.Clear();methods.Clear();
            if(Service=="Codex")AddMethod("codex","自動 ・ Codex の履歴");
            if(Service=="Claude Code")AddMethod("claude","自動 ・ Claude の履歴");
            if(Service=="Sakana")AddMethod("sakana","自動 ・ 残量キー");
            AddMethod("manual","残りの割合を入力");
            AddMethod("json","自動 ・ JSON ファイル");
            var limits=original==null?null:original.Manual;
            for(int i=0;i<2;i++){
                var item=limits!=null && limits.Count>i?limits[i]:null;
                labels[i].Items.Clear();
                labels[i].Items.AddRange(new[]{"5時間","週間","月間"});
                if(Service=="Claude Code")labels[i].Items.AddRange(new[]{"Opus 週間","Fable/Mythos 週間"});
                if(Service=="Antigravity")labels[i].Items.AddRange(new[]{"Gemini 5時間","Gemini 週間","Claude/GPT 5時間","Claude/GPT 週間"});
                labels[i].Text=item==null?(i==0?"週間":"5時間"):item.Label;
                values[i].Text=item==null?"":item.Remaining.ToString("0.###",CultureInfo.InvariantCulture);
                bool dated=item!=null && item.ResetUtc!=DateTime.MinValue;
                resets[i].Value=dated?item.ResetUtc.ToLocalTime():DateTime.Today.AddDays(1);
                resets[i].Checked=dated;
            }
            second.Checked=limits!=null && limits.Count>1;
            ToggleSecond();
            secret.Clear();
            record.Text=original==null?"未登録　保存するとホームの "+slot.ToString("00")+" 行目に表示されます。":"登録済み　"+Service;
            if(reading!=null && original!=null){
                if(reading.Quotas!=null && reading.Quotas.Count>0)
                    record.Text="残り　"+String.Join("　　",reading.Quotas.Select(q=>q.DisplayLabel+"  "+q.Percent));
                else if(!String.IsNullOrWhiteSpace(reading.Status))record.Text=reading.Status;
            }
            method.SelectedIndex=original==null?0:Math.Max(0,methods.IndexOf(original.Kind));
        }
        void SetMode(){
            string mode=Mode;
            if(mode=="")return;
            bool typed=mode=="manual",key=mode=="sakana";
            foreach(var c in manual)c.Visible=typed;
            sourceTitle.Visible=!typed;
            path.Visible=browse.Visible=!typed && !key;
            secret.Visible=key;
            bool same=original!=null && original.Kind==mode;
            path.Text=same && !key && !typed?original.Path:"";
            if(!key)secret.Clear();
            switch(mode){
                case "manual":
                    guide.Text="枠の名前を選ぶか入力して、残りの割合を入れてください。使用した割合を入れないようにご注意ください。";
                    break;
                case "codex":
                    guide.Text="このアカウント専用の Codex ホームを選びます。sessions フォルダーが入っている場所です。";
                    sourceTitle.Text="Codex ホームのフォルダー";
                    break;
                case "claude":
                    guide.Text="このアカウント専用の Claude アプリの履歴から確認します。別のアカウントと同じ保存場所は使えません。";
                    sourceTitle.Text="plan-usage-history.json が入っているフォルダー";
                    break;
                case "json":
                    guide.Text="別のツールがこの PC で更新する残量ファイルを選びます。メイン用の feeds フォルダー以外に置いてください。";
                    sourceTitle.Text="残量ファイル（provider、updatedAt、quotas を含む JSON）";
                    break;
                case "sakana":
                    guide.Text="本人のキーを Windows ユーザーごとに暗号化し、残量の照会だけに使います。キー自体は有料の実行にも使える場合があります。";
                    sourceTitle.Text=same?"残量キーは登録済みです。変更するときだけ新しいキーを入力してください。":"このアカウントの Sakana API キー";
                    break;
            }
        }
        void Choose(){
            if(Mode=="json"){
                using(var f=new OpenFileDialog{Title="このアカウントの残量ファイルを選択",Filter="残量ファイル (*.json)|*.json"}){
                    if(Inside.Show(f,this)==DialogResult.OK)path.Text=f.FileName;
                }
            }else{
                using(var f=new FolderBrowserDialog{ShowNewFolderButton=false,Description=sourceTitle.Text}){
                    if(Inside.Show(f,this)==DialogResult.OK)path.Text=f.SelectedPath;
                }
            }
        }
        void Unlink(){
            if(original==null || !Confirm("自分の "+slot.ToString("00")+" 行目から "+Service+" の登録だけを外しますか？\n元のファイルや契約、ほかの AI の登録は残ります。"))return;
            Finish(original,true);
        }
        void Finish(PersonalEntry item,bool unlink){
            try{book.Check(item,unlink);}
            catch(InvalidOperationException ex){Warn(ex.Message);return;}
            catch{Warn("登録内容を確認できません。入力した内容と保存先を確認してください。");return;}
            Result=item;Remove=unlink;DialogResult=DialogResult.OK;
        }
        void SaveCell(){
            if(Service=="" || Mode=="")return;
            var item=new PersonalEntry{Slot=slot,Provider=Service,Name=nickname.Text.Trim(),Kind=Mode,
                Key="",Path="",Manual=new List<PersonalLimit>()};
            if(Mode=="manual"){
                for(int i=0;i<(second.Checked?2:1);i++){
                    string label=labels[i].Text.Trim();
                    if(label=="" || item.Manual.Any(q=>String.Equals(q.Label,label,StringComparison.OrdinalIgnoreCase))){
                        Warn("利用枠ごとに違う名前を入れてください。");labels[i].Focus();return;
                    }
                    double percent;
                    if(!Double.TryParse(values[i].Text.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out percent)
                        || Double.IsNaN(percent) || percent<0 || percent>100){
                        Warn("残りの割合を 0 ～ 100 の数字で入れてください。");values[i].Focus();return;
                    }
                    DateTime reset=resets[i].Checked?resets[i].Value.ToUniversalTime():DateTime.MinValue;
                    if(reset!=DateTime.MinValue && reset<=DateTime.UtcNow){
                        Warn("リセット日時は今より後にするか、チェックを外してください。");resets[i].Focus();return;
                    }
                    item.Manual.Add(new PersonalLimit{Label=label,Remaining=percent,ResetUtc=reset});
                }
            }else if(Mode=="sakana"){
                item.Key=secret.Text.Trim();
                if(item.Key=="" && original!=null && original.Kind==Mode)item.Key=original.Key;
                if(!SakanaLink.Valid(item.Key)){Warn("残量を確認する API キーを入力してください。");secret.Focus();return;}
            }else{
                item.Path=path.Text.Trim();
                if(item.Path==""){Warn("「選択」でこのアカウント専用の場所を選んでください。");path.Focus();return;}
            }
            Finish(item,false);
        }
    }
}
