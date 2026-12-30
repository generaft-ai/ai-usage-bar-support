using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class ArtifactFolder
    {
        public string AI="",Folder="";
        public override string ToString(){return AI+"    /    "+Folder;}
    }

    internal sealed class ArtifactFile
    {
        internal string AI,Full,Name,Type,Extension;
        internal DateTime Changed;
        internal long Bytes;
        internal string Size
        {
            get{return Bytes<1024?Bytes+" B":Bytes<1048576?(Bytes/1024d).ToString("N1")+" KB":(Bytes/1048576d).ToString("N1")+" MB";}
        }
        internal bool Match(string[] words)
        {
            if(words.Length==0)return true;
            var label=AI+" "+Type+" "+Full+" "+Changed.ToString("yyyy-MM-dd yyyy/MM/dd HH:mm",Activity.Iso);
            return words.All(t=>label.IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0);
        }
    }

    internal sealed class ArtifactScan
    {
        internal readonly List<ArtifactFile> Files=new List<ArtifactFile>();
        internal int Skipped;
        internal bool Limited;
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly CancellationToken stop;
        int count;
        const int MaxEntries=60000, MaxFiles=6000;
        static readonly string[] Skip={"node_modules","__pycache__","venv","obj","bin","target","cache","AppData","Windows","Program Files","Program Files (x86)"};
        static readonly Dictionary<string,string> Types=MakeTypes();
        static Dictionary<string,string> MakeTypes()
        {
            var d=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            Action<string,string> add=(name,all)=>{foreach(var s in all.Split(' '))d["."+s]=name;};
            add("文書","pdf docx doc odt rtf txt md tex html htm epub");
            add("表・データ","xlsx xls ods csv tsv json xml parquet");
            add("スライド","pptx ppt odp");
            add("画像","png jpg jpeg webp gif tif tiff bmp svg heic avif psd");
            add("音声・動画","mp4 webm avi mov m4v mp3 m4a wav flac ogg");
            add("コード","py js jsx ts tsx css cs cpp c go rb rs java ipynb sql ps1 sh");
            add("配布物・その他","zip 7z tar gz exe msi apk stl obj glb blend");
            return d;
        }
        internal static List<string> Categories {get{return Types.Values.Distinct().ToList();}}
        internal static bool SkipName(string s)
        {
            return s.StartsWith(".") || s.StartsWith("~") || Skip.Contains(s,StringComparer.OrdinalIgnoreCase) ||
                Regex.IsMatch(s,@"[\p{Cc}\p{Cf}]|^(?:credentials?|secrets?|tokens?|auth|passwords?)\.|\.ai-share\.json\z",RegexOptions.IgnoreCase);
        }
        internal static bool Local(uint a)
        {
            const uint deny=0x00040000|0x00400000|(uint)(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Device|FileAttributes.Hidden|FileAttributes.System);
            return (a & deny)==0;
        }
        internal static bool Shape(string path)
        {
            if(string.IsNullOrWhiteSpace(path) || path.Length>247 || !Regex.IsMatch(path,@"\A[A-Za-z]:\\") ||
                path.Length<=3 || path.Substring(3).Contains(":") || path.IndexOf('/')>=0 || Regex.IsMatch(path,@"[\p{Cc}\p{Cf}]"))return false;
            foreach(var part in path.Substring(3).Split('\\')){
                if(part.Length==0 || part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    Regex.IsMatch(part,@"^(?:nul|prn|con|aux|com[0-9]|lpt[0-9])(?:\.|$)",RegexOptions.IgnoreCase))return false;
            }
            return string.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase);
        }
        // Verify each component before enumeration. No content stream, preview or shortcut resolution.
        internal static bool Safe(string path,bool folder)
        {
            try{
                if(!Shape(path))return false;
                string p=path.Substring(0,3);
                if(new DriveInfo(p).DriveType!=DriveType.Fixed)return false;
                foreach(var part in path.Substring(3).Split('\\')){
                    p=Path.Combine(p,part);
                    var attr=File.GetAttributes(p);
                    if(!Local((uint)attr) || ((attr&FileAttributes.Directory)!=0)!=(folder || p.Length<path.Length))return false;
                }
                return true;
            }catch{return false;}
        }
        ArtifactScan(CancellationToken token){stop=token;}
        // stage 3 = date, 2 = session, 1 = Codex outputs, 0 = collect files.
        void Walk(string folder,string ai,int stage,int remaining,bool codex)
        {
            if(Limited || stop.IsCancellationRequested)return;
            if(!Safe(folder,true)){Skipped++;return;}
            try{
                var next=new List<string>();
                foreach(var f in new DirectoryInfo(folder).EnumerateFileSystemInfos()){
                    if(stop.IsCancellationRequested)return;
                    if(++count>MaxEntries || Files.Count>=MaxFiles){Limited=true;return;}
                    try{
                        if(SkipName(f.Name) || !Shape(f.FullName) || !Local((uint)f.Attributes))continue;
                        if(f is DirectoryInfo){
                            if(stage==3 && !Regex.IsMatch(f.Name,@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}\z"))continue;
                            if(stage==1 && !string.Equals(f.Name,"outputs",StringComparison.OrdinalIgnoreCase))continue;
                            if(stage>0 || remaining>0)next.Add(f.FullName);
                            continue;
                        }
                        string category;
                        if(stage!=0 || !Types.TryGetValue(f.Extension,out category) || !seen.Add(f.FullName))continue;
                        Files.Add(new ArtifactFile{Full=f.FullName,AI=ai,Type=category,Name=f.Name,Extension=f.Extension,
                            Changed=f.LastWriteTimeUtc.ToLocalTime(),Bytes=((FileInfo)f).Length});
                    }catch{Skipped++;}
                }
                foreach(var path in next.OrderByDescending(x=>x,StringComparer.OrdinalIgnoreCase)){
                    if(Limited || stop.IsCancellationRequested)return;
                    Walk(path,ai,stage==2 && !codex?0:Math.Max(0,stage-1),stage>0?remaining:remaining-1,codex);
                }
            }catch{Skipped++;}
        }
        internal static ArtifactScan LocalFolders(List<ArtifactFolder> extra,CancellationToken stop)
        {
            return Run(new[]{
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile,Environment.SpecialFolderOption.DoNotVerify),"Documents"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,Environment.SpecialFolderOption.DoNotVerify)},extra,stop);
        }
        internal static ArtifactScan Run(IEnumerable<string> docs,List<ArtifactFolder> extra,CancellationToken stop)
        {
            var result=new ArtifactScan(stop);
            foreach(var dir in docs.Where(d=>!string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase)){
                if(!Safe(dir,true))continue;
                foreach(var ai in new[]{"Codex","Kimi"}){
                    string path=ai=="Codex"?Path.Combine(dir,"Codex"):Path.Combine(dir,"kimi","tasks");
                    if(Safe(path,true))result.Walk(path,ai,3,4,ai=="Codex");
                }
            }
            foreach(var item in extra)result.Walk(item.Folder,item.AI,0,4,false);
            result.Files.Sort((a,b)=>b.Changed.CompareTo(a.Changed));
            return result;
        }
    }

    internal static class Artifacts
    {
        static readonly byte[] Purpose=Encoding.UTF8.GetBytes("Sessions.ArtifactFolders.1");
        static string Settings(string root){return Path.Combine(root,"artifact-folders.json");}
        static void Validate(List<ArtifactFolder> records)
        {
            if(records==null || records.Count>24)throw new FormatException();
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var x in records){
                if(x==null || string.IsNullOrWhiteSpace(x.AI) || Feeds.Clean(x.AI,32)!=x.AI || !ArtifactScan.Shape(x.Folder) || !used.Add(x.Folder))throw new FormatException();
            }
        }
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=64000,RecursionLimit=6};}
        internal static List<ArtifactFolder> Load(string root)
        {
            var path=Settings(root);
            if(!File.Exists(path))return new List<ArtifactFolder>();
            var map=Feeds.Parse(Sharing.ReadPrivate(path));
            var data=Convert.FromBase64String((string)Feeds.Get(map,"folders"));
            var value=ProtectedData.Unprotect(data,Purpose,DataProtectionScope.CurrentUser);
            var result=Json().Deserialize<List<ArtifactFolder>>(new UTF8Encoding(false,true).GetString(value));
            Validate(result);return result;
        }
        internal static void Save(string root,List<ArtifactFolder> list)
        {
            Validate(list);
            var bytes=Encoding.UTF8.GetBytes(Json().Serialize(list));
            string encoded=Convert.ToBase64String(ProtectedData.Protect(bytes,Purpose,DataProtectionScope.CurrentUser));
            Sharing.WritePrivate(Settings(root),new Dictionary<string,string>{{"folders",encoded}});
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHParseDisplayName(string file,IntPtr bind,out IntPtr id,uint flags,IntPtr attrs);
        [DllImport("shell32.dll",ExactSpelling=true)]
        static extern int SHOpenFolderAndSelectItems(IntPtr id,uint count,IntPtr children,uint flags);
        internal static void Reveal(ArtifactFile x)
        {
            if(x==null || !ArtifactScan.Safe(x.Full,false) || ArtifactScan.SkipName(Path.GetFileName(x.Full)))throw new IOException();
            IntPtr id=IntPtr.Zero;
            try{
                int code=SHParseDisplayName(x.Full,IntPtr.Zero,out id,0,IntPtr.Zero);
                if(code<0 || id==IntPtr.Zero || !ArtifactScan.Safe(x.Full,false) || SHOpenFolderAndSelectItems(id,0,IntPtr.Zero,0)<0)throw new IOException();
            }finally{if(id!=IntPtr.Zero)Marshal.FreeCoTaskMem(id);}
        }
        internal static void Open(IWin32Window owner,Snapshot snap,string term)
        {
            try{using(var form=new ArtifactWindow(snap??new Snapshot(),term??""))Inside.Show(form,owner);}
            catch{Inside.Say(owner,"成果物の一覧を開けません。","成果物",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        }
    }

    internal sealed class ArtifactWindow:ShareForm
    {
        readonly List<string> providers;
        readonly TextBox query,location;
        readonly ComboBox ai,type,when;
        readonly Button refresh,reveal,manage;
        readonly Label count,active;
        readonly DataGridView table;
        List<ArtifactFolder> custom=new List<ArtifactFolder>();
        ArtifactScan items;
        readonly CancellationTokenSource close=new CancellationTokenSource();
        bool busy,invalid,scanning;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=230};
        ArtifactFile Current {get{return table.CurrentRow==null?null:table.CurrentRow.Tag as ArtifactFile;}}
        internal ArtifactWindow(Snapshot snap,string term):base("成果物  |  AI Usage Bar Sessions",1060,665)
        {
            providers=Feeds.Sources.Concat(snap.Providers).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct().ToList();
            L("成果物",22,14,132,39,Heading);
            count=L("",152,16,528,36);
            manage=B("作業フォルダーを管理",699,16,206,Folders);
            refresh=B("更新",916,16,122,Scan,true);
            L("ファイル名・場所・拡張子・更新日",22,62,412,23);
            L("AI",466,62,175,23);L("種類",670,62,168,23);L("更新期間",864,62,168,23);
            query=Add(new TextBox{Text=Feeds.Clean(term,128),MaxLength=128},22,89,429,28,"成果物を検索");
            ai=Combo("AI",466,89,188);ai.Items.Add("すべての AI");ai.SelectedIndex=0;
            type=Combo("種類",670,89,178);type.Items.Add("すべての種類");type.Items.AddRange(ArtifactScan.Categories.ToArray());type.SelectedIndex=0;
            when=Combo("更新期間",864,89,174);when.Items.AddRange(new[]{"全期間","今日","過去 7 日","過去 30 日","過去 90 日"});when.SelectedIndex=0;
            table=Table("ローカルの成果物候補",22,131,1016,316,
                new[]{"更新日時","AI","ファイル名","種類","サイズ"},new[]{166,127,0,145,120});table.ShowCellToolTips=true;
            table.Columns[4].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
            active=L("",22,455,1016,31,Strong);
            location=BodyBox("選択したファイルの場所",22,489,1016,58);
            L("標準の Codex の outputs、Kimi のタスクフォルダーと追加した場所を検索します。\nフォルダーをもとに分類した候補です。作成者や会話との関連は未確認です。\nファイル本文は読みません。オンライン専用・リンク・隠し項目は対象外です。",22,558,649,87);
            B("閉じる",681,583,112,Close);
            reveal=B("フォルダーで選択",804,583,234,ShowSelected,true);reveal.Enabled=false;
            query.TextChanged+=delegate{timer.Stop();timer.Start();};
            timer.Tick+=delegate{timer.Stop();Filter();};
            foreach(var c in new[]{ai,type,when})c.SelectedIndexChanged+=delegate{Filter();};
            table.CurrentCellChanged+=delegate{if(!busy)Preview();};
            table.CellDoubleClick+=delegate(object sender,DataGridViewCellEventArgs arg){if(arg.RowIndex>=0)ShowSelected();};
            Shown+=delegate{
                try{custom=Artifacts.Load(Feeds.Root);}catch{invalid=true;}
                Scan();
            };
            FormClosed+=delegate{close.Cancel();timer.Stop();timer.Dispose();};
            KeyPreview=true;
            KeyDown+=delegate(object sender,KeyEventArgs arg){
                if(arg.KeyCode==Keys.F5)Scan();
                if(arg.KeyCode==Keys.Escape)Close();
                if(arg.Control && arg.KeyCode==Keys.F){query.Focus();query.SelectAll();arg.SuppressKeyPress=true;}
            };
        }
        void ShowSelected()
        {
            if(Current==null || scanning)return;
            try{Artifacts.Reveal(Current);}catch{Warn("場所を確認できません。ファイルが移動した可能性があります。更新してください。");}
        }
        void Preview()
        {
            var x=Current;
            active.Text=x==null?"該当する成果物はありません":x.Name;
            ShowText(location,x==null?"検索語、期間、追加フォルダーを確認してください。":x.Full);
            reveal.Enabled=x!=null && !scanning;
        }
        void Folders()
        {
            if(invalid || scanning)return;
            using(var f=new ArtifactFolders(custom,providers)){
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                custom=f.Saved;
            }
            Scan();
        }
        async void Scan()
        {
            if(scanning || IsDisposed)return;
            scanning=true;refresh.Enabled=manage.Enabled=reveal.Enabled=false;
            count.Text="ファイル名と更新日時を確認しています…";
            var list=custom.ToList();var token=close.Token;
            try{
                items=await Task.Run(()=>ArtifactScan.LocalFolders(list,token));
                if(token.IsCancellationRequested || IsDisposed)return;
                busy=true;
                var old=ai.Text;
                ai.Items.Clear();ai.Items.Add("すべての AI");
                ai.Items.AddRange(items.Files.Select(x=>x.AI).Distinct().OrderBy(x=>x).ToArray());
                ai.SelectedIndex=Math.Max(0,ai.Items.IndexOf(old));
            }catch{items=null;}
            finally{
                scanning=busy=false;
                if(!IsDisposed && !token.IsCancellationRequested){refresh.Enabled=true;manage.Enabled=!invalid;Filter();}
            }
        }
        void Filter()
        {
            if(scanning || busy || IsDisposed)return;
            busy=true;table.SuspendLayout();
            try{
                table.Rows.Clear();
                if(items==null){count.Text="読み取れません。接続と作業フォルダーを確認してください。";return;}
                DateTime from=when.SelectedIndex==0?DateTime.MinValue:DateTime.Today.AddDays(1-new[]{0,1,7,30,90}[when.SelectedIndex]);
                var parts=query.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                var result=items.Files.Where(x=>(ai.SelectedIndex==0 || ai.Text==x.AI) && (type.SelectedIndex==0 || type.Text==x.Type) && x.Changed>=from && x.Match(parts)).ToList();
                foreach(var x in result.Take(500)){
                    var r=table.Rows[table.Rows.Add(x.Changed.ToString("yyyy/MM/dd HH:mm"),x.AI,x.Name,x.Type,x.Size)];
                    r.Tag=x;r.Cells[2].ToolTipText=x.Full;
                }
                count.Text=result.Count.ToString("N0")+" 件"+(result.Count>500?"（新しい順に 500 件表示）":"  /  "+items.Files.Count.ToString("N0")+" 件")+
                    (items.Skipped>0?"   一部取得不可":"")+(items.Limited?"   検索上限":"")+(invalid?"   追加設定を確認できません":"");
            }finally{table.ResumeLayout();busy=false;Preview();}
        }
    }

    internal sealed class ArtifactFolders:ShareForm
    {
        internal List<ArtifactFolder> Saved;
        readonly ComboBox ai;
        readonly ListBox list;
        readonly TextBox path;
        internal ArtifactFolders(List<ArtifactFolder> folders,List<string> providers):base("成果物の作業フォルダー",700,489)
        {
            L("作業フォルダーを管理",22,16,421,37,Heading);
            L("標準フォルダーに加えて、この PC の専用フォルダーを 24 件まで追加できます。\nフォルダーの登録だけを管理します。元のファイルの移動や削除は行いません。",22,59,654,60);
            ai=Combo("分類先の AI",22,125,248);
            ai.Items.AddRange(providers.Concat(new[]{"その他"}).Distinct().ToArray());
            ai.SelectedIndex=0;
            B("フォルダーを追加",280,121,183,Pick,true);
            B("選択した登録を外す",471,121,202,()=>{if(list.SelectedIndex>=0)list.Items.RemoveAt(list.SelectedIndex);});
            list=Add(new ListBox{IntegralHeight=false,HorizontalScrollbar=true,BorderStyle=BorderStyle.FixedSingle},22,168,651,151,"追加したフォルダー");
            list.Items.AddRange(folders.Cast<object>().ToArray());
            path=BodyBox("選択したフォルダー",22,328,651,57);
            list.SelectedIndexChanged+=delegate{ShowText(path,list.SelectedItem==null?"":list.SelectedItem.ToString());};
            L("4 階層下まで。フォルダーの場所は Windows のユーザーごとに保護して保存します。",22,391,651,28);
            B("キャンセル",382,435,129,Close);
            B("保存",523,435,150,Commit,true);
        }
        void Pick()
        {
            if(list.Items.Count>=24){Warn("24 件まで登録できます。");return;}
            using(var f=new FolderBrowserDialog{Description="この PC の成果物専用フォルダーを選択してください。",ShowNewFolderButton=false}){
                if(Inside.Show(f,this)!=DialogResult.OK)return;
                if(!ArtifactScan.Safe(f.SelectedPath,true)){Warn("ローカルディスク上の専用フォルダーを選択してください。リンク・オンライン専用の場所は対象外です。");return;}
                if(list.Items.Cast<ArtifactFolder>().Any(x=>string.Equals(x.Folder,f.SelectedPath,StringComparison.OrdinalIgnoreCase))){Warn("登録済みです。");return;}
                list.SelectedIndex=list.Items.Add(new ArtifactFolder{AI=ai.Text,Folder=f.SelectedPath});
            }
        }
        void Commit()
        {
            var next=list.Items.Cast<ArtifactFolder>().ToList();
            try{Artifacts.Save(Feeds.Root,next);Saved=next;DialogResult=DialogResult.OK;}
            catch{Warn("設定を保存できません。フォルダーを確認してください。");}
        }
    }
}
