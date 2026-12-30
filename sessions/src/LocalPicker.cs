using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace UsageSessions
{
    // Select a path only. The original caller still verifies the content,
    // confirms disclosure where needed and creates a new file exclusively.
    internal sealed class LocalPicker : ShareForm
    {
        const int Limit=2000;
        readonly FileDialog file;
        readonly FolderBrowserDialog folder;
        readonly bool saving;
        readonly TextBox location,name;
        readonly ComboBox format;
        readonly Button up,choose;
        readonly Label status;
        readonly ListView entries;
        readonly List<string> suffixes=new List<string>();
        string current="",previous="";
        bool loading;
        static readonly StringComparison Ignore=StringComparison.OrdinalIgnoreCase;
        static readonly Regex Reserved=new Regex(
            @"\A(?:CON|PRN|AUX|NUL|CLOCK\$|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|\z)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint QueryDosDevice(string device,StringBuilder target,int length);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateDirectory(string path,IntPtr security);

        internal LocalPicker(CommonDialog picker):base(TitleFor(picker),800,495)
        {
            file=picker as FileDialog;
            folder=picker as FolderBrowserDialog;
            saving=picker is SaveFileDialog;
            if(folder==null && !saving && !(picker is OpenFileDialog))throw new ArgumentException();
            bool create=folder!=null && folder.ShowNewFolderButton;
            L(folder!=null?"フォルダーを選ぶ":saving?"保存先を選ぶ":"ファイルを開く",17,6,250,40,Heading);
            string hint=folder!=null?folder.Description:file.Title;
            if(String.IsNullOrWhiteSpace(hint))hint=saving?"新しいファイルを作成します。上書きはできません。":"この PC に保存した共有ファイルを選んでください。";
            L(hint,268,9,513,35);
            up=B("ひとつ上",17,52,96,Up);
            location=Add(new TextBox{MaxLength=260},121,57,563,27,"現在のフォルダーのフルパス");
            B("移動",693,52,90,()=>Go(location.Text));
            location.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Go(location.Text);}
            };
            L("よく使う場所",18,98,149,27,Strong);
            B("デスクトップ",17,132,146,()=>Go(Special(Environment.SpecialFolder.DesktopDirectory)));
            B("ドキュメント",17,174,146,()=>Go(Special(Environment.SpecialFolder.MyDocuments)));
            B("ユーザーフォルダー",17,216,146,()=>Go(Special(Environment.SpecialFolder.UserProfile))).Font=Small;
            B("ドライブの先頭",17,258,146,()=>Go(current==""?SystemDrive():current.Substring(0,3)));
            B("一覧を更新",17,300,146,()=>Go(current));
            entries=Add(new ListView{
                View=View.Details,HeaderStyle=ColumnHeaderStyle.Nonclickable,FullRowSelect=true,
                MultiSelect=false,HideSelection=false,ShowItemToolTips=true,BorderStyle=BorderStyle.FixedSingle,
                Font=Font,ForeColor=Ink,BackColor=Color.White,UseCompatibleStateImageBehavior=false
            },175,98,608,241,"この PC のフォルダーと対象ファイル");
            entries.Columns.Add("名前",D(340));
            entries.Columns.Add("種類",D(101));
            entries.Columns.Add("更新日時",D(140));
            entries.SelectedIndexChanged+=delegate{Selected();};
            entries.DoubleClick+=delegate{ActivateEntry();};
            entries.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;ActivateEntry();}
            };
            L(folder==null?"ファイル名":create?"新規フォルダー名（任意）":"選択する場所",17,351,153,29,create?Small:Strong);
            name=Add(new TextBox{MaxLength=245},175,352,folder==null?369:608,27,
                folder==null?"ファイル名":create?"新しく作るフォルダー名（空欄なら既存の場所）":"選択した場所");
            name.ReadOnly=folder!=null && !create;
            name.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Commit();}
            };
            format=Combo("ファイル形式",553,352,230);
            format.Visible=file!=null;
            if(file!=null)LoadFormats();
            status=L("",17,389,766,41);
            status.Padding=new Padding(D(8),0,D(4),0);
            L("ダブルクリックで移動　・　上の欄にローカルパスを入力して移動できます。",18,441,447,35);
            CancelButton=B("キャンセル",470,442,121,()=>{DialogResult=DialogResult.Cancel;});
            choose=B(folder!=null?"この場所を選択":saving?"保存先を決定":"開く",599,442,184,Commit,true);
            name.TextChanged+=delegate{if(!loading && create)FolderNote();};
            location.TextChanged+=delegate{
                if(!loading && !String.Equals(current,location.Text,Ignore))
                    Note("場所を変更するには「移動」を押してください。",false);
            };
            KeyPreview=true;
            KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Alt && e.KeyCode==Keys.Up){e.SuppressKeyPress=true;Up();}
                if(e.Control && e.KeyCode==Keys.L){e.SuppressKeyPress=true;location.Focus();location.SelectAll();}
            };
            Shown+=delegate{Start();};
        }
        static string TitleFor(CommonDialog picker)
        {
            return picker is FolderBrowserDialog?"フォルダーの選択":picker is SaveFileDialog?"新しいファイルの保存":"ファイルの選択";
        }
        static string Special(Environment.SpecialFolder kind)
        {
            try{return Environment.GetFolderPath(kind,Environment.SpecialFolderOption.DoNotVerify);}
            catch{return "";}
        }
        static string SystemDrive(){return Path.GetPathRoot(Environment.SystemDirectory);}
        void Start()
        {
            string initial=folder!=null?folder.SelectedPath:file.InitialDirectory;
            if(file!=null && !String.IsNullOrEmpty(file.FileName)){
                try{
                    string path=file.FileName;
                    if(Path.IsPathRooted(path))initial=Path.GetDirectoryName(path);
                    name.Text=Path.GetFileName(path);
                }catch{Note("初期ファイル名を確認できません。",true);}
            }
            if(!String.IsNullOrEmpty(initial))Go(initial);
            else if(!Go(Special(Environment.SpecialFolder.MyDocuments)) &&
                    !Go(Special(Environment.SpecialFolder.UserProfile)))Go(SystemDrive());
            if(saving){name.Focus();name.SelectAll();}else entries.Focus();
        }
        void LoadFormats()
        {
            string[] parts=file.Filter.Split('|');
            for(int i=0;i+1<parts.Length;i+=2){
                string pattern=parts[i+1];
                // All current callers offer explicit extensions, one per choice.
                if(!Regex.IsMatch(pattern,@"\A\*\.[A-Za-z0-9.-]{1,32}\z"))throw new ArgumentException();
                suffixes.Add(pattern.Substring(1));
                format.Items.Add(parts[i]);
            }
            if(suffixes.Count==0)throw new ArgumentException();
            format.SelectedIndex=Math.Max(0,Math.Min(file.FilterIndex-1,suffixes.Count-1));
            previous=Extension;
            format.Enabled=suffixes.Count>1;
            format.SelectedIndexChanged+=delegate{
                if(saving && name.Text.EndsWith(previous,Ignore))
                    name.Text=name.Text.Substring(0,name.TextLength-previous.Length)+Extension;
                previous=Extension;
                if(current!="")Go(current);
            };
        }
        string Extension{get{return file==null?"":suffixes[format.SelectedIndex];}}
        static bool Leaf(string s)
        {
            return !String.IsNullOrWhiteSpace(s) && s.Length<=245 && !s.EndsWith(" ",StringComparison.Ordinal) &&
                !s.EndsWith(".",StringComparison.Ordinal) && s.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
                !Reserved.IsMatch(s) && !Regex.IsMatch(s,@"[\u202a-\u202e\u2066-\u2069\u200b\ufeff]");
        }
        static void Drive(string root)
        {
            // Check the local DOS device name before touching any file system.
            // SUBST aliases and network redirectors are not local volumes.
            var device=new StringBuilder(1024);
            if(QueryDosDevice(root.Substring(0,2),device,device.Capacity)==0)throw new IOException();
            string value=device.ToString();
            if(!value.StartsWith(@"\Device\Harddisk",Ignore) && !value.StartsWith(@"\Device\Ramdisk",Ignore))
                throw new IOException();
            var type=new DriveInfo(root).DriveType;
            if(type!=DriveType.Fixed && type!=DriveType.Removable && type!=DriveType.Ram)throw new IOException();
        }
        static string DirectoryPath(string input)
        {
            string s=(input??"").Replace('/','\\');
            if(s.Length>246 || !Regex.IsMatch(s,@"\A[A-Za-z]:\\"))throw new IOException();
            if(s.Length>3 && s.EndsWith("\\",StringComparison.Ordinal))s=s.Substring(0,s.Length-1);
            if(s.Length>245 || (s.Length>3 && !s.Substring(3).Split('\\').All(Leaf)))throw new IOException();
            Drive(s.Substring(0,3));
            if(!String.Equals(Path.GetFullPath(s),s,Ignore))throw new IOException();
            if(s.Length>3)Sharing.ValidateSource(s);
            if((File.GetAttributes(s)&FileAttributes.Directory)==0)throw new IOException();
            return s;
        }
        static string Child(string parent,string leaf)
        {
            if(!Leaf(leaf))throw new IOException();
            string s=Path.Combine(parent,leaf);
            if(s.Length>245 || !String.Equals(Path.GetFullPath(s),s,Ignore))throw new IOException();
            return s;
        }
        static bool Unused(string path)
        {
            try{File.GetAttributes(path);return false;}
            catch(FileNotFoundException){return true;}
        }
        void Note(string text,bool problem)
        {
            status.Text=text;
            status.ForeColor=problem?Color.FromArgb(145,55,24):Ink;
            status.BackColor=problem?Color.FromArgb(255,237,225):Color.FromArgb(235,236,254);
        }
        void Up()
        {
            if(current.Length<=3)return;
            Go(Path.GetDirectoryName(current));
        }
        bool Go(string input)
        {
            loading=true;
            try{
                string path=DirectoryPath(input);
                var items=new List<ListViewItem>();
                bool capped=false;
                int inspected=0;
                foreach(var f in new DirectoryInfo(path).EnumerateFileSystemInfos()){
                    if(++inspected>12000 || items.Count>=Limit){capped=true;break;}
                    try{
                        FileAttributes attr=f.Attributes;
                        if((attr&(FileAttributes.Hidden|FileAttributes.System|FileAttributes.Device|FileAttributes.Offline))!=0 ||
                            ((uint)attr&0x00440000u)!=0 || !Leaf(f.Name))continue;
                        bool dir=(attr&FileAttributes.Directory)!=0;
                        if(!dir && (folder!=null || !f.Name.EndsWith(Extension,Ignore)))continue;
                        string full=Child(path,f.Name);
                        if((attr&FileAttributes.ReparsePoint)!=0)Sharing.ValidateSource(full);
                        var item=new ListViewItem(new[]{f.Name,dir?"フォルダー":Extension,
                            f.LastWriteTime.ToString("yyyy/M/d HH:mm")});
                        item.Tag=dir;item.ToolTipText=f.Name;
                        item.ForeColor=dir?Teal:Ink;
                        items.Add(item);
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
                entries.BeginUpdate();
                try{
                    entries.Items.Clear();
                    entries.Items.AddRange(items.OrderByDescending(t=>(bool)t.Tag)
                        .ThenBy(t=>t.Text,StringComparer.CurrentCultureIgnoreCase).ToArray());
                }finally{entries.EndUpdate();}
                current=path;location.Text=path;
                location.Select(location.TextLength,0);location.ScrollToCaret();
                up.Enabled=path.Length>3;
                if(folder!=null){name.Text=folder.ShowNewFolderButton?"":path;FolderNote();}
                else{
                    if(!saving)name.Clear();
                    Note(saving?"新しいファイル名を入力してください。同じ名前のファイルには上書きしません。":
                        "読み込む "+Extension+" ファイルを選択してください。",false);
                }
                if(capped)Note("一覧を一部に絞りました。表示されない場所にはフルパスを入力して移動してください。",false);
                return true;
            }catch{
                location.Text=current;
                Note("この場所は開けません。リンク先やオンライン専用の場所を避け、PC に保存したフォルダーを指定してください。",true);
                return false;
            }finally{loading=false;}
        }
        ListViewItem Item{get{return entries.SelectedItems.Count==1?entries.SelectedItems[0]:null;}}
        void Selected()
        {
            if(loading)return;
            var item=Item;
            if(folder!=null){FolderNote();return;}
            if(item==null)return;
            if((bool)item.Tag){Note("このフォルダーを開くには、ダブルクリックしてください。",false);return;}
            if(!saving)name.Text=item.Text;
            else Note("既存のファイルには上書きできません。新しい名前を指定してください。",false);
        }
        void FolderNote()
        {
            bool create=folder.ShowNewFolderButton && name.TextLength!=0;
            choose.Text=create?"作成して選択":"この場所を選択";
            var item=Item;
            string parent=item==null?current:Path.Combine(current,item.Text);
            if(!folder.ShowNewFolderButton)name.Text=parent;
            Note(create?"次の場所に新しいフォルダーを作成します　"+parent:
                "選択先　"+parent,false);
        }
        void ActivateEntry()
        {
            var item=Item;
            if(item==null)return;
            if((bool)item.Tag)Go(Path.Combine(current,item.Text));
            else if(!saving){name.Text=item.Text;Commit();}
        }
        void Commit()
        {
            if(loading)return;
            if(!String.Equals(current,location.Text,Ignore)){Go(location.Text);return;}
            try{
                string parent=DirectoryPath(current);
                if(folder!=null){
                    var item=Item;
                    if(item!=null)parent=DirectoryPath(Child(parent,item.Text));
                    if(folder.ShowNewFolderButton && name.TextLength!=0){
                        string path=Child(parent,name.Text);
                        if(!Unused(path) || !CreateDirectory(path,IntPtr.Zero)){
                            Note("作成できません。同じ名前の項目がないか、保存先の権限をご確認ください。",true);return;
                        }
                        parent=DirectoryPath(path);
                    }
                    if(parent.Length<=3){Note("ドライブ全体ではなく、この中の専用フォルダーを選択してください。",true);return;}
                    folder.SelectedPath=parent;
                }else{
                    string leaf=name.Text;
                    if(!Leaf(leaf)){Note("使用できるファイル名を入力してください。パスは上の欄に入力します。",true);return;}
                    if(saving && !leaf.EndsWith(Extension,Ignore) && Path.GetExtension(leaf)=="")leaf+=Extension;
                    if(!leaf.EndsWith(Extension,Ignore) || leaf.Length<=Extension.Length){
                        Note("ファイル名の末尾を "+Extension+" にしてください。",true);return;
                    }
                    string path=Child(parent,leaf);
                    if(saving){
                        if(!Unused(path)){Note("同じ名前の項目があります。上書きせずに別のファイル名を指定してください。",true);return;}
                    }else{
                        Sharing.ValidateSource(path);
                        if((File.GetAttributes(path)&FileAttributes.Directory)!=0)throw new IOException();
                    }
                    file.FileName=path;
                    file.FilterIndex=format.SelectedIndex+1;
                }
                DialogResult=DialogResult.OK;
            }catch{
                Note("選択できません。名前、保存場所、アクセス権、PC に保存済みかどうかをご確認ください。",true);
            }
        }
    }
}
