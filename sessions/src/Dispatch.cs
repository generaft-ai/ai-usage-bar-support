using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace UsageSessions {
 internal sealed class Assignment {
    public string Id="",Provider="",Role="",Project="",Input="",Output="",State="",Note="",Batch="";
    public long Stamp;
    public string Decision="";
    internal string Backup,BackupTool;
    internal string Key {get{return Provider+"\nrun:"+Id;}}
    internal Row AsRow(){
        return new Row{Provider=Provider,Id="run:"+Id,State=State,Title=(Project!=""?Project+" / ":"")+Role+" ・ "+Feeds.Clean(Input,70),
            Utc=new DateTime(Stamp,DateTimeKind.Utc),Detail="共同作業 ・ "+Note,Model="Sessions",WorkProject=Project};
    }
 }
 internal static class Route {
    internal static string Guard(string text){
        string msg=Sharing.CheckBase(new PromptItem{Provider="Sessions",Text=text,Utc=DateTime.UtcNow});
        if(msg!="")return msg;
        if(Regex.IsMatch(text,@"(?i)(?:\+81|0)\s*[- ()ー]*\d{1,4}[- ()ー]+\d{1,4}[- ()ー]+\d{3,4}|(?:\d[ -]?){13,19}|(?:顧客名|住所|顧客番号|氏名|マイナンバー|電話番号|生年月日|口座番号)\s*[:：=]\s*\S|(?:^|\n)\s*/[a-z]"))
            return "電話・顧客情報・長い番号・コマンドの可能性があります。除いてから再確認してください。";
        return "";
    }
    internal static string[] Roles={"実装案とコード例","論理と安全性のレビュー","比較と調査計画","要件整理と仕様書","動作検証とテスト設計","代替案と改善案"};
    static string[] Skills={"コード|実装|修正|デバッグ|開発|code|fix","レビュー|監査|校正|安全|review","比較|市場|競合|調査|research","長文|資料|仕様|要約|文書|企画","検証|テスト|動作|test","別案|改善|発想|代替|アイデア"};
    internal static double? Left(Snapshot s,string p){
        var values=s.Quotas.Where(x=>x.Provider==p && x.Fresh(DateTime.UtcNow) && x.Detail!="手動入力" && x.Detail!="JSON" && !ClaudeWeb.IsWeb(x)).Select(x=>(double?)x.Remaining);
        return values.Min();
    }
    internal static int Score(int i,string task,double? percent,bool connected,int busy){
        if(percent.HasValue && percent<=0)return -1000;
        return (connected?35:0)+(Regex.IsMatch(task??"",Skills[i],RegexOptions.IgnoreCase)?42:0)
            +(percent.HasValue?(int)(percent.Value*.48):5)-(percent<15?35:0)-Math.Min(busy,5)*4;
    }
    internal static string Compose(string role,string prompt){
        if(role=="")role="個別依頼";
        return "担当は「"+role+"」です。文章で回答してください。外部への送信、ファイル操作、コマンドの実行はしないでください。\n\n"+prompt;
    }
    internal static string Explain(string provider){
        switch(provider){
            case "Sakana":return "Fugu API";
            case "Codex":return "exec / 読み取り専用";
            case "Claude Code":return "print / ツールなし";
            case "Kimi":case "Grok":case "Antigravity":return "計画モード";
            default:return "個別引き継ぎ";
        }
    }
 }
 internal static class Dispatch {
    internal const string Limit="利用枠の上限に到達";
    internal static bool LimitError(string diagnostic){
        return !String.IsNullOrWhiteSpace(diagnostic) && diagnostic.Length<2400 &&
          Regex.IsMatch(diagnostic,@"(?i)\A\s*(?:(?:error|api error|http)[: ]+)?(?:429(?:\s|:|$)|rate_limit_exceeded\b|usage_limit_reached\b|quota_exceeded\b|you(?:'|’)?ve hit your (?:usage |weekly )?limit|rate limit (?:reached|exceeded)\b|usage limit reached\b)");
    }
    static object gate=new object();
    static string FilePath {get{return Path.Combine(Feeds.Root,"assignments-v1.bin");}}
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=8000000,RecursionLimit=20};}
    static List<Assignment> all;
    internal static volatile bool Failed,Unsaved;
    static HashSet<string> cancelled=new HashSet<string>();
    static HashSet<string> active=new HashSet<string>();
    static Dictionary<string,string> paths=new Dictionary<string,string>();
    static void Init(){
        if(all!=null)return;
        all=new List<Assignment>();
        try{
            var f=new FileInfo(FilePath);
            if(!f.Exists)return;
            if(f.Length>9000000 || (f.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            var a=Json().Deserialize<List<Assignment>>(Desk.Unseal(File.ReadAllBytes(f.FullName)));
            if(a==null || a.Count>80 || a.Any(x=>x==null || x.Id.Length!=32 || x.Stamp<=0 || x.Stamp>DateTime.MaxValue.Ticks))throw new FormatException();
            foreach(var x in a.Where(z=>z.State=="作業中" || z.State=="待機")){
                x.State="中断";x.Note="前回終了時に未完了 ・ 再実行には確認が必要";
            }
            all=a;
        }catch{Failed=true;}
    }
    static void Save(){
        if(Failed)throw new IOException();
        Desk.Write(FilePath,Desk.Seal(Json().Serialize(all)));
        Unsaved=false;
    }
    static void SafeSave(){try{Save();}catch{Unsaved=true;}}
    internal static List<Assignment> Items(){
        lock(gate){ Init();return all.Select(x=>new Assignment{Id=x.Id,Batch=x.Batch,Project=x.Project,Provider=x.Provider,Role=x.Role,Input=x.Input,Output=x.Output,Stamp=x.Stamp,State=x.State,Note=x.Note,Decision=x.Decision}).ToList(); }
    }
    internal static void Merge(Snapshot snap){
        lock(gate){
            Init();
            if(Failed || Unsaved)snap.Errors++;
            foreach(var a in all){
                snap.Rows.RemoveAll(r=>r.Key==a.Key);
                snap.Rows.Add(a.AsRow());
            }
        }
    }
    internal static bool Running {get{lock(gate)return active.Count!=0;}}
    internal static string Tool(string provider){
        // Do not load a command, executable path or arguments from a conversation or data feed.
        try{
            if(provider=="Claude Code" || provider=="Grok")return Allowance.Executable(provider=="Claude Code");
            if(provider=="Kimi")return Kimi.Executable();
            if(provider=="Antigravity")return Antigravity.Executable();
            if(provider=="Codex"){
                var prefix=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps","OpenAI.Codex_");
                foreach(var proc in Process.GetProcessesByName("codex"))
                using(proc)try{
                    string p=proc.MainModule.FileName;
                    if(p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&p.EndsWith(@"\app\resources\codex.exe",StringComparison.OrdinalIgnoreCase))return p;
                }catch{}
                var path=Environment.GetEnvironmentVariable("PATH")??"";
                foreach(var d in path.Split(';')){
                    if(d.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && d.EndsWith(@"\app\resources",StringComparison.OrdinalIgnoreCase)){
                        var exe=Path.GetFullPath(Path.Combine(d,"codex.exe"));
                        if(exe.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && File.Exists(exe))return exe;
                    }
                }
            }
            if(provider=="Sakana")return SakanaDispatch.Configured?SakanaDispatch.Endpoint:null;
        }catch{}
        return null;
    }
    internal static string Args(string provider){
        switch(provider){
            case "Codex":return "exec --skip-git-repo-check --ephemeral --ignore-user-config --sandbox read-only --color never -";
            case "Claude Code":return "--safe-mode --strict-mcp-config --no-chrome --print --tools \"\" --disable-slash-commands --no-session-persistence --output-format text";
            case "Grok":return "--prompt-file request.txt --permission-mode plan --no-memory --no-subagents --disable-web-search --max-turns 1";
            case "Kimi":return "--plan --prompt --stdin --output-format text";
            case "Antigravity":return "--mode plan --disable-slash-commands --input-format stream-json --output-format stream-json --print-timeout 15m";

            default:throw new ArgumentException();
        }
    }
    internal static string Encode(string provider,string value){
        return provider=="Antigravity"?Json().Serialize(new {@event="user",message=new {content=value}})+"\n":value;
    }
    internal static string Decode(string provider,string value){
        if(provider!="Antigravity")return value.Trim();
        foreach(var line in value.Split('\n').Reverse()){
            if(line.Trim().Length==0)continue;
            var ev=Json().DeserializeObject(line) as Map;
            if(Feeds.Get(ev,"event") as string!="result")continue;
            var result=Feeds.Get(ev,"result") as Map;
            var status=Feeds.Get(result,"status") as string;
            if(status!=null && status!="SUCCESS")return "";
            return (Feeds.Get(result,"response") as string??"").Trim();
        }
        return "";
    }
    internal static Assignment Prepare(string ai,string role,string project,string prompt,string group){
        if(!Feeds.Sources.Contains(ai) || Route.Guard(prompt)!="")throw new ArgumentException();
        return new Assignment{Id=Guid.NewGuid().ToString("N"),Provider=ai,Role=Feeds.Clean(role,56),Project=Feeds.Clean(project,50),
            Input=prompt,Batch=group,State="待機",Note="実行前",Stamp=DateTime.UtcNow.Ticks};
    }
    internal static void Queue(List<Assignment> requests,Action changed,Dictionary<string,string> reviewed){
        lock(gate){
            Init();
            if(Failed || requests.Count==0 || requests.Count>12 || all.Count+requests.Count>80 || active.Count+requests.Count>12)throw new InvalidOperationException();
            var tools=new Dictionary<string,string>(reviewed);
            if(requests.Any(x=>tools[x.Id]!=Tool(x.Provider)))throw new InvalidOperationException();
            foreach(var a in requests){
                if(a.Backup!=null && (tools[a.Id]==null || a.Provider==a.Backup || !Feeds.Sources.Contains(a.Backup) || a.BackupTool==null || Tool(a.Backup)!=a.BackupTool))throw new InvalidOperationException();
                if(!Feeds.Sources.Contains(a.Provider) || Route.Guard(a.Input)!="" || all.Any(x=>x.Id==a.Id))throw new ArgumentException();
                if(tools[a.Id]==null){a.State="要確認";a.Note="未連携 ・ 手動引き継ぎ";}
            }
            all.InsertRange(0,requests);
            try{Save();}catch{all.RemoveRange(0,requests.Count);throw;}
            foreach(var a in requests.Where(x=>x.State=="待機")){
                active.Add(a.Id);paths[a.Id]=tools[a.Id];
                var task=a;
                ThreadPool.QueueUserWorkItem(delegate{Work(task,changed);});
            }
        }
        changed();
    }
    internal static void Stop(IEnumerable<string> ids){
        lock(gate){
            foreach(var id in ids.Where(active.Contains))cancelled.Add(id);
        }
    }
    internal static bool Finish(){
        lock(gate)foreach(var id in active)cancelled.Add(id);
        var clock=Stopwatch.StartNew();
        while(Running && clock.ElapsedMilliseconds<5000)Thread.Sleep(50);
        return !Running;
    }
    internal static void Remove(string id){
        lock(gate){
            Init(); if(active.Contains(id))throw new InvalidOperationException();
            var old=all;all=all.Where(a=>a.Id!=id).ToList();
            try{Save();}catch{all=old;throw;}
        }
    }
    internal static void Manual(string id,string output){
        lock(gate){
            Init();if(active.Contains(id) || String.IsNullOrWhiteSpace(output) || output.Length>24000)throw new InvalidOperationException();
            var x=all.Single(a=>a.Id==id && a.State!="完了");
            x.Output=output;x.Note="本人が結果を登録";x.State="完了";x.Stamp=DateTime.UtcNow.Ticks;SafeSave();
        }
    }
    static Semaphore slots=new Semaphore(3,3);
    static bool Cancelled(string id){lock(gate)return cancelled.Contains(id);}
    static void Work(Assignment a,Action changed){
        bool held=false;
        string answer="",note="実行を確認できません。認証・CLI 版を確認",state="要確認";
        try{
            while(!Cancelled(a.Id) && !(held=slots.WaitOne(200))){}
            if(!held || Cancelled(a.Id))return;
            string exe;
            lock(gate){exe=paths[a.Id];a.State="作業中";a.Note="応答待ち";a.Stamp=DateTime.UtcNow.Ticks;Save();}
            changed();
            if(Tool(a.Provider)!=exe)throw new InvalidOperationException();
            answer=a.Provider=="Sakana"?SakanaDispatch.Ask(a.Input,()=>Cancelled(a.Id),out note):Run(exe,a,()=>Cancelled(a.Id),out note);
            if(note==Limit && answer=="" && a.Backup!=null && !Cancelled(a.Id)){
                string original=a.Provider;
                if(Tool(a.Backup)!=a.BackupTool)throw new InvalidOperationException();
                lock(gate){
                    if(cancelled.Contains(a.Id))return;
                    a.Provider=a.Backup;a.Note=original+" が上限 ・ 承認済みの代替先で実行中";
                    a.Decision=original+" で上限を確認し、"+a.Provider+" に再送";
                    a.Stamp=DateTime.UtcNow.Ticks;Save();
                }
                changed();
                answer=a.Provider=="Sakana"?SakanaDispatch.Ask(a.Input,()=>Cancelled(a.Id),out note):Run(a.BackupTool,a,()=>Cancelled(a.Id),out note);
                lock(gate)a.Role=Feeds.Clean(a.Role+"（"+original+" から引き継ぎ）",90);
            }
            bool cleanup=note=="一時ファイルの削除を確認できません";
            if(!String.IsNullOrWhiteSpace(answer)){state="完了";note="応答を受信 ・ 内容は要確認";if(answer.Length>24000){answer=answer.Substring(0,23999)+"…";note+="（長文を省略）";}}
            else state="要確認";
            if(cleanup){note="Grok 一時ファイルの削除を確認できません";state="要確認";}
        }catch{note="実行に失敗 ・ 認証と対応 CLI を確認";}
        finally{
            lock(gate){
                if(cancelled.Remove(a.Id) && !note.Contains("一時ファイル")){state="中断";note="本人が停止 ・ サービス側の処理は要確認";}
                active.Remove(a.Id);paths.Remove(a.Id);
                a.Output=answer;a.State=state;a.Note=note;a.Stamp=DateTime.UtcNow.Ticks;SafeSave();
            }
            if(held)slots.Release();
            changed();
        }
    }
    // The job object contains only the CLI launched here. Never match a task to another process by name.
    [StructLayout(LayoutKind.Sequential)]struct Limits{
        internal long p,j;internal uint flags;internal UIntPtr min,max;internal uint n;internal UIntPtr affinity;internal uint priority,scheduling;
        internal ulong a,b,c,d,e,f;internal UIntPtr g,h,i,k;
    }
    [DllImport("kernel32.dll")]static extern IntPtr CreateJobObject(IntPtr sa,string name);
    [DllImport("kernel32.dll")]static extern bool SetInformationJobObject(IntPtr job,int code,ref Limits limits,int size);
    [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    internal static string Run(string exe,Assignment a,Func<bool> cancel,out string note){
        note="応答なし ・ 認証、利用枠、CLI の版を確認";
        var cwd=Path.Combine(Feeds.Root,"Run-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cwd);
        var request=Path.Combine(cwd,"request.txt");
        IntPtr job=IntPtr.Zero;
        var psi=new ProcessStartInfo(exe,Args(a.Provider)){
            WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true,
            StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)
        };
        using(var proc=new Process{StartInfo=psi})
        try{
            for(var dir=new DirectoryInfo(cwd);dir!=null;dir=dir.Parent)
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            if(Directory.EnumerateFileSystemEntries(cwd).Any())throw new IOException();
            if(a.Provider=="Grok")File.WriteAllText(request,a.Input,new UTF8Encoding(false));
            job=CreateJobObject(IntPtr.Zero,null);
            var limits=new Limits{flags=0x2000};
            if(job==IntPtr.Zero || !SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(typeof(Limits))))throw new IOException();
            if(cancel())return "";
            proc.Start();
            if(!AssignProcessToJobObject(job,proc.Handle)){try{proc.Kill();}catch{}return "";}
            var data=new StringBuilder();
            bool overflow=false,quotaError=false;
            proc.OutputDataReceived+=(s,e)=>{if(e.Data!=null)lock(data){if(data.Length+e.Data.Length<1048576)data.AppendLine(e.Data);else overflow=true;}};
            proc.ErrorDataReceived+=(s,e)=>{if(LimitError(e.Data))quotaError=true;};
            proc.BeginOutputReadLine();proc.BeginErrorReadLine();
            var bytes=new UTF8Encoding(false).GetBytes(Encode(a.Provider,a.Input));
            var input=proc.StandardInput.BaseStream;
            ThreadPool.QueueUserWorkItem(delegate{try{if(a.Provider!="Grok")input.Write(bytes,0,bytes.Length);}catch{}finally{try{input.Close();}catch{}}});
            var watch=Stopwatch.StartNew();
            while(!proc.WaitForExit(200)){
                if(cancel() || watch.Elapsed.TotalMinutes>=15){note="停止または15分の制限に到達";return "";}
            }
            int code=proc.ExitCode;
            CloseHandle(job);job=IntPtr.Zero;
            proc.WaitForExit();
            if(code!=0 && quotaError && !overflow){note=Limit;return "";}
            if(code!=0 || overflow){note=overflow?"応答が上限を超えました":"CLI 終了コード "+code+" ・ 認証、権限、利用枠を確認";return "";}
            lock(data)return Decode(a.Provider,data.ToString());
        }finally{
            if(job!=IntPtr.Zero)CloseHandle(job);
            try{if(a.Provider=="Grok")File.Delete(request);}catch{note="一時ファイルの削除を確認できません";}
            try{Directory.Delete(cwd,false);}catch{}
        }
    }
 }
}
