// Compile in a separate executable together with Collectors.cs and Model.cs.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
namespace UsageSessions
{
    internal static class CollectorTests
    {
        static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception(what);
        }
        static void Write(string file,string data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file,data,new UTF8Encoding(false));
        }
        static void QuotaSamples(string root)
        {
            var now=DateTime.UtcNow.AddMinutes(-1);
            string logs=Path.Combine(root,"snapshots","sessions");
            Action<DateTime,string> sample=(at,windows)=>Write(Path.Combine(logs,"rollout-"+Guid.NewGuid()+".jsonl"),
                "{\"type\":\"event_msg\",\"timestamp\":\""+at.ToString("o")+"\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":{"+windows+"}}}\n");
            const string shortWindow="\"primary\":{\"used_percent\":18,\"window_minutes\":300}";
            const string weekly="\"secondary\":{\"used_percent\":67,\"window_minutes\":10080}";
            sample(now.AddTicks(-1),shortWindow+","+weekly.Replace("67","19"));
            sample(now,"\"limit_id\":\"codex\","+weekly);
            sample(now.AddSeconds(-1),"\"limit_id\":\"codex-spark\","+shortWindow+","+weekly);
            sample(now.AddHours(1),shortWindow);
            var home=Path.Combine(root,"snapshots");
            Collectors.ScanRoots(home,home,home);
            var limits=Collectors.Quotas();
            Check(limits.Count==3 && limits.Single(q=>q.Label=="7日").Remaining==33 &&
                !limits.Any(q=>q.Label=="5時間") && limits.Count(q=>q.Label.StartsWith("codex-spark "))==2,
                "the newest event replaces a different session's pair, not the other limit group");
            sample(now,shortWindow);
            Collectors.ScanRoots(home,home,home);
            Check(Collectors.Quotas().Count==3,"equal timestamps in separate files are not one event");
            sample(now.AddSeconds(1),shortWindow+","+weekly);
            Collectors.ScanRoots(home,home,home);
            Check(Collectors.Quotas().Count==4,"both windows in a single sample are retained");
        }
        static void Main(string[] args)
        {
            if (args.Contains("--local-counts"))
            {
                for (int trial=0; trial<2; trial++)
                {
                    Stopwatch timer=Stopwatch.StartNew();
                    var rows=Collectors.Scan();
                    Console.WriteLine("Scan took {0} ms, peak working set {1} MB",timer.ElapsedMilliseconds,Process.GetCurrentProcess().PeakWorkingSet64/1048576);
                    foreach (var group in rows.GroupBy(r=>r.Provider))
                    {
                        Console.WriteLine("{0}: {1} rows ({2} children), {3} quota windows",group.Key,group.Count(),group.Count(r=>Collectors.IsChild(r.Provider,r.Id)),Collectors.Quotas().Count(q=>q.Provider==group.Key));
                        foreach (var state in group.GroupBy(r=>r.State))
                            Console.WriteLine("  {0}: {1} ({2} model, {3} named, {4} live, {5} context)",state.Key,state.Count(),
                                state.Count(r=>r.Model!=""),state.Count(r=>!r.Title.StartsWith(r.Provider+" · ")),state.Count(r=>Collectors.IsLive(r.Provider,r.Id)),state.Count(r=>r.Detail.Contains("文脈")));
                    }
                }
                return;
            }
            string root=Path.Combine(Environment.CurrentDirectory,"synthetic-"+Guid.NewGuid().ToString("N"));
            string a=Path.Combine(root,"a"), b=Path.Combine(root,"b"), c=Path.Combine(root,"c");
            try
            {
                Check(Collectors.ScanRoots(a,b,c).Count==0,"empty");
                string id=Guid.NewGuid().ToString();
                string file=Path.Combine(a,"sessions","2026","01","01","rollout-"+id+"_"+Guid.NewGuid()+".jsonl");
                string now=DateTime.UtcNow.ToString("o");
                Write(file,new string('x',200000)+"\n"+
                    "{\"type\":\"turn_context\",\"payload\":{\"model\":\"sample\"}}\n"+
                    "{\"type\":\"event_msg\",\"timestamp\":\""+now+"\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":{\"primary\":{\"used_percent\":25,\"window_minutes\":300},\"secondary\":{\"used_percent\":50,\"resets_at\":2}}}}\n"+
                    "{\"type\":\"event_msg\",\"timestamp\":\""+now+"\",\"payload\":{\"type\":\"task_complete\"}}\n{partial");
                Write(Path.Combine(a,"session_index.jsonl"),"{\"id\":\""+id+"\",\"thread_name\":\"テスト\"}");
                Write(Path.Combine(a,"sessions","rollout-"+Guid.NewGuid()+".jsonl.zst"),"compressed");
                Write(Path.Combine(b,"sessions",Process.GetCurrentProcess().Id+".json"),"{\"pid\":"+Process.GetCurrentProcess().Id+",\"status\":\"idle\",\"sessionId\":\""+id+"\",\"name\":\"テスト\"}");
                Write(Path.Combine(b,"projects","foo",id+".jsonl"),"{\"type\":\"assistant\",\"message\":{\"model\":\"sample\",\"stop_reason\":\"end_turn\"}}");
                Write(Path.Combine(b,"projects","foo",id,"subagents","agent-x.jsonl"),"{\"type\":\"assistant\",\"message\":{\"model\":\"sample\",\"stop_reason\":\"end_turn\"}}");
                string grok=Path.Combine(c,"sessions","foo",id);
                Write(Path.Combine(grok,"summary.json"),"{\"info\":{\"id\":\""+id+"\"},\"generated_title\":\"テスト\"}");
                Write(Path.Combine(grok,"signals.json"),"{\"contextTokensUsed\":30,\"contextWindowTokens\":100}");
                Write(Path.Combine(grok,"events.jsonl"),"{\"type\":\"permission_requested\",\"ts\":\""+now+"\"}");
                var rows=Collectors.ScanRoots(a,b,c);
                Check(rows.Count==5,"row count including subagents and compressed files");
                Check(rows.Any(r=>r.Provider=="Codex" && r.Title=="テスト" && r.Model=="sample" && r.State=="完了"),"codex");
                Check(rows.Any(r=>r.Provider=="Claude Code" && r.Title=="テスト" && r.State=="待機" && r.Model=="sample"),"claude");
                Check(Collectors.IsLive("Claude Code",id) && !Collectors.IsLive("Grok",id),"process marker");
                Check(Collectors.IsChild("Claude Code","agent-x"),"child marker");
                Check(rows.Any(r=>r.Provider=="Grok" && r.State=="要確認" && r.Detail.Contains("70 / 100")),"grok");
                Check(Collectors.Quotas().Count==1 && Collectors.Quotas()[0].Remaining==75,"quota");
                string index=Path.Combine(a,"session_index.jsonl");
                DateTime original=File.GetLastWriteTimeUtc(index);
                Check(Collectors.ScanRoots(a,b,c).Any(r=>r.Provider=="Codex" && r.Title=="テスト"),"unchanged index");
                Write(index,"{\"id\":\""+id+"\",\"thread_name\":\"テス二\"}");
                File.SetLastWriteTimeUtc(index,original);
                Check(Collectors.ScanRoots(a,b,c).Any(r=>r.Provider=="Codex" && r.Title=="テス二"),"same size, same timestamp, new title");
                File.AppendAllText(index,"\n{\"id\":\""+id+"\",\"thread_name\":\"password=example\"}\n");
                Check(Collectors.ScanRoots(a,b,c).Any(r=>r.Provider=="Codex" && r.Id==id && r.Title=="Codex · "+id.Substring(0,8)),"sensitive replacement hides old title");
                Write(index,"{\"id\":\""+id+"\",\"thread_name\":\"Before removal\"}");
                Check(Collectors.ScanRoots(a,b,c).Any(r=>r.Provider=="Codex" && r.Title=="Before removal"),"restored title");
                File.Delete(index);
                Check(!Collectors.ScanRoots(a,b,c).Any(r=>r.Title=="Before removal"),"missing index clears cached titles");
                File.AppendAllText(file,"\n{\"type\":\"event_msg\",\"timestamp\":\""+now+"\",\"payload\":{\"type\":\"turn_aborted\"}}\n");
                Write(Path.Combine(grok,"events.jsonl"),"{\"type\":\"turn_started\",\"ts\":\"2001-01-01T00:00:00Z\"}");
                rows=Collectors.ScanRoots(a,b,c);
                Check(rows.Any(r=>r.Provider=="Grok" && r.State=="不明"),"stale");
                Check(rows.Any(r=>r.Provider=="Codex" && r.State=="中断"),"refresh");
                Func<Row> latest=()=>Collectors.ScanRoots(a,b,c).Single(r=>r.Provider=="Codex" && r.Id==id);
                string turn="{\"type\":\"turn_context\",\"payload\":{\"turn_id\":\"b\",\"model\":\"sample-b\",\"effort\":\"ultra\"}}\n";
                string usage="{\"type\":\"token_usage_record\",\"payload\":{\"turn_id\":\"b\",\"model\":\"sample-b\"}}\n";
                File.AppendAllText(file,turn+usage);
                var last=latest();
                Check(last.Model=="sample-b" && last.EffortName=="Ultra" && last.ModelSource.Contains("利用") &&
                    latest().EffortSource.Contains("ターン"),"cached latest usage and effort");
                File.AppendAllText(file,usage.Replace("sample-b","sample-c"));
                Check(latest().Model=="sample-c" && latest().Effort=="","different model in the same turn");
                File.AppendAllText(file,usage.Replace("\"b\"","\"c\""));
                Check(latest().Effort=="","different turn with same model");
                File.AppendAllText(file,turn.Replace("ultra","private user text"));
                Check(latest().Effort=="","effort enum only");
                File.AppendAllText(file,turn.Replace("\"effort\":\"ultra\"","\"collaboration_mode\":{\"settings\":{\"model\":\"sample-b\",\"reasoning_effort\":\"xhigh\"}}"));
                Check(latest().Effort=="xhigh" && Row.FromSetting(latest().EffortSource),"matching turn setting");
                File.AppendAllText(file,"{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\"}}\n");
                Check(latest().Model=="" && latest().Effort=="","new turn without usage");
                File.AppendAllText(file,turn+new string('x',180000)+"\n"+usage);
                Check(latest().Effort=="ultra","long answer with matching turn and model");
                File.AppendAllText(file,usage.Replace("\"b\"","\"d\""));
                Check(latest().Effort=="","long answer without matching context");
                Check(Collectors.ScanRoots(root,root,root).Count==0 && Collectors.Quotas().Count==0,"cleared");
                QuotaSamples(root);
                Console.WriteLine("Collector fixtures passed");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
    }
}
