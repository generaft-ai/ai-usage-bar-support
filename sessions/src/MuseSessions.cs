using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // Muse Desktop's task signals have neither a conversation ID nor a title.
    // Show the latest observation once, locally. It is not a conversation count.
    internal static class MuseSessions
    {
        internal const string Id="muse:desktop";
        internal static bool IsLocal(Row r){return r!=null && r.Provider=="Muse" && r.Id==Id;}
        const int TailBytes=512*1024;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly Regex Action=new Regex(@"\A\[Embed\] action (chatTurnStarted|turnFinished|localUserMessageSubmitted) #[0-9]{1,12}\z");

        internal static List<Row> Scan(){
            string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return ScanAt(Path.Combine(root,@"Packages\Facebook.Muse_8xx8rvfyw5nnt\LocalState\logs"),DateTime.UtcNow);
        }

        static bool Safe(string path){
            if(!Regex.IsMatch(path??"",@"\A[A-Za-z]:[\\/]") || path.IndexOf(':',2)>=0)return false;
            var d=new DirectoryInfo(path);
            if(new DriveInfo(d.Root.FullName).DriveType!=DriveType.Fixed)return false;
            var chain=new Stack<DirectoryInfo>();
            for(;d!=null;d=d.Parent)chain.Push(d);
            foreach(var p in chain)
                if(!p.Exists || (p.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return false;
            return true;
        }
        static string State(string message){
            switch(message){
                case "[Chat] task_status status=running":return "作業中";
                case "[Chat] task_status status=completed":
                case "[Embed] A turn finished out of sight; notifying":
                case "[Notify] Suppressed a finished turn: the chat is in front":return "完了";
                case "[Chat] task_status status=waiting_for_input":
                case "[Chat] task_status status=waiting_for_approval":
                case "[Chat] task_status status=blocked":
                case "[Chat] task_status status=failed":
                case "[Chat] task_status status=error":return "要確認";
                case "[Chat] task_status status=cancelled":
                case "[Chat] task_status status=canceled":return "中断";
                case "[Chat] task_status status=queued":
                case "[Chat] task_status status=waiting":
                case "[Chat] task_status status=idle":return "待機";
                case "[Chat] task_status status=other":return "不明";
            }
            var m=Action.Match(message);
            if(!m.Success)return "";
            string action=m.Groups[1].Value;
            return action=="chatTurnStarted"?"作業中":action=="turnFinished"?"完了":"待機";
        }

        // Ignore free-form debug output, login events, process activity and
        // connection retries. In particular, an approvalStatus callback on
        // startup does not indicate a pending permission request.
        static Row Parse(string line,DateTime now){
            if(line.Length>1024 || (line.IndexOf("[Chat] task_status ",StringComparison.Ordinal)<0 &&
                line.IndexOf("[Embed] ",StringComparison.Ordinal)<0 && line.IndexOf("[Notify] ",StringComparison.Ordinal)<0))return null;
            try{
                var m=Feeds.Parse(line);
                if(Feeds.Get(m,"type") as string!="text")return null;
                string message=Feeds.Get(m,"message") as string;
                if(String.IsNullOrEmpty(message))return null;
                string state=State(message);
                DateTime ts;
                if(state=="" || !DateTime.TryParseExact(Feeds.Get(m,"ts") as string,
                    "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out ts) ||
                    ts>now.AddMinutes(2) || ts==DateTime.MinValue)return null;
                return new Row {Provider="Muse",Id=Id,Title="Muse デスクトップ ・ 直近の作業",Model="",
                    Utc=ts,State=state};
            }
            catch(ArgumentException){return null;}
            catch(InvalidOperationException){return null;}
            catch(FormatException){return null;}
        }

        // Walk complete records backwards. No transcripts, application secrets
        // or WebView profiles. Bound work even while a debug file is growing.
        static Row Read(FileInfo file,DateTime now,ref Row unknown){
            if(!file.Exists || (file.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return null;
            byte[] buffer;
            long start;
            using(var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long length=input.Length;
                start=Math.Max(0,length-TailBytes);
                input.Position=start;
                buffer=new byte[(int)(length-start)];
                int n=0;
                while(n<buffer.Length){
                    int got=input.Read(buffer,n,buffer.Length-n);
                    if(got==0)return null;
                    n+=got;
                }
            }
            int end=-1;
            for(int i=buffer.Length-1;i>=-1;i--){
                if(i>=0 && buffer[i]!=10)continue;
                int len=end-i-1;
                if(len>0 && len<=1024 && (i>=0 || start==0)){
                    Row r;
                    try{r=Parse(Utf8.GetString(buffer,i+1,len).TrimStart('\uFEFF'),now);}
                    catch(DecoderFallbackException){r=null;}
                    if(r!=null){
                        // "other" is also emitted when the app merely reconnects.
                        // It cannot open a row or replace a recorded completion.
                        if(r.State!="不明")return unknown!=null && r.State!="完了" && r.State!="中断"?unknown:r;
                        if(unknown==null)unknown=r;
                    }
                }
                end=i;
            }
            return null;
        }
        internal static List<Row> ScanAt(string logs,DateTime now){
            var result=new List<Row>();
            try{
                if(!Safe(logs))return result;
                var current=new FileInfo(Path.Combine(logs,"debug.jsonl"));
                Row unknown=null;
                var row=Read(current,now,ref unknown);
                if(row==null && current.Exists && current.Length<TailBytes)
                    row=Read(new FileInfo(Path.Combine(logs,"debug.1.jsonl")),now,ref unknown);
                if(row!=null){
                    string state=row.State;
                    bool stale=(state=="作業中" || state=="待機" || state=="要確認") && row.Utc<now.AddMinutes(-5);
                    if(stale)row.State="不明";
                    row.Detail=(stale?"最終記録は「"+state+"」。現在の状態は未確認":
                        state=="完了"?"直近の応答が終了":state=="不明"?"現在の状態は未確認":"直近の記録は「"+state+"」")+
                        "（端末全体の記録。会話ごとの区別なし）";
                    result.Add(row);
                }
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(ArgumentException){}
            catch(NotSupportedException){}
            return result;
        }
    }
}
