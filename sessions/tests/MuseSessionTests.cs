using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    internal static class MuseSessionTests
    {
        static readonly DateTime Now=new DateTime(2027,1,3,12,30,0,DateTimeKind.Utc);
        static int count;
        static void Check(bool ok,string name){
            if(!ok)throw new Exception("Muse sessions: "+name);
            count++;
        }
        static string Line(string message,int seconds=0){
            return "{\"ts\":\""+Now.AddSeconds(seconds).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture)+
                "\",\"type\":\"text\",\"level\":\"INFO\",\"message\":\""+message+"\",\"pid\":17}\r\n";
        }
        const string Task="[Chat] task_status status=";
        static Row Read(string dir,string body){
            File.WriteAllText(Path.Combine(dir,"debug.jsonl"),body,new UTF8Encoding(false));
            var items=MuseSessions.ScanAt(dir,Now);
            Check(items.Count<=1,"at most one desktop row");
            var first=items.SingleOrDefault();
            if(first!=null){
                Check(MuseSessions.IsLocal(first) && first.Model=="" && first.Utc.Kind==DateTimeKind.Utc,"local only");
                Check(!(first.Title+first.Model+first.Detail+first.Id).Contains("PRIVATE"),"no free-form data");
            }
            return first;
        }
        static void Test(string dir){
            Check(MuseSessions.ScanAt(dir,Now).Count==0,"absent");
            Check(MuseSessions.ScanAt(@"\\invalid\test",Now).Count==0,"reject network");
            Check(!MuseSessions.IsLocal(null) && !MuseSessions.IsLocal(new Row{Provider="Muse",Id="feed:demo"}),"custom feed");
            string running=Line(Task+"running",-30),finished=Line(Task+"completed",-10);
            string noise=Line("[Embed] action approvalStatus #1")+Line("[Node] supervisor Registered")+
                Line(Task+"other")+Line("PRIVATE "+Task+"running")+Line(Task+"completed PRIVATE")+
                Line(Task+"blocked",300)+Line(Task+"running").Replace("text","custom");
            Check(Read(dir,noise)==null,"no work in app or approval state callbacks");
            var row=Read(dir,running+running);
            Check(row.State=="作業中" && row.Utc==Now.AddSeconds(-30),"duplicate running updates");
            var locked=Read(dir,running+Line("[Embed] action modelLockState #31")+Line("[UI] model=demo effort=high"));
            Check(locked.State=="作業中" && locked.Model=="" && locked.Effort=="","model lock and UI settings are not turn metadata");
            Check(Read(dir,running+finished+noise).State=="完了","other does not erase a completion");
            Check(Read(dir,finished+Line(Task+"running",-301)).State=="不明","no stale active claims");
            Check(Read(dir,running+Line(Task+"other")).State=="不明","ambiguous latest status");
            Check(Read(dir,Line("[Embed] action localUserMessageSubmitted #19")).State=="待機","user submission");
            Check(Read(dir,Line("[Embed] action chatTurnStarted #20")).State=="作業中","turn start");
            foreach(string message in new[]{"[Embed] action turnFinished #21","[Embed] A turn finished out of sight; notifying",
                "[Notify] Suppressed a finished turn: the chat is in front"})
                Check(Read(dir,running+Line(message)).State=="完了","turn finish");
            foreach(string state in new[]{"failed","blocked","error","waiting_for_input","waiting_for_approval"})
                Check(Read(dir,Line(Task+state)).State=="要確認","attention");
            Check(Read(dir,Line(Task+"queued")).State=="待機","waiting");
            Check(Read(dir,Line(Task+"canceled")).State=="中断","cancel");
            Check(Read(dir,Line(Task+"waiting_for_input",-301)).State=="不明","stale alert");
            Check(Read(dir,running+finished.TrimEnd()).State=="作業中","ignore partial write");
            Check(Read(dir,running+"{[Chat] task_status status=completed}\n").State=="作業中","malformed");
            Check(Read(dir,running+new string('X',530000)+"\n")==null,"bounded tail");
            File.WriteAllText(Path.Combine(dir,"debug.1.jsonl"),finished);
            Check(Read(dir,"").State=="完了","recover after rotation");
            Check(Read(dir,running).State=="作業中","current file wins");
        }
        public static int Main(){
            string dir=Path.Combine(Path.GetTempPath(),"usage-muse-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try{
                Test(dir);
                Console.WriteLine("Muse desktop activity: "+count+" offline checks passed.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{
                File.Delete(Path.Combine(dir,"debug.jsonl"));
                File.Delete(Path.Combine(dir,"debug.1.jsonl"));
                Directory.Delete(dir);
            }
        }
    }
}
