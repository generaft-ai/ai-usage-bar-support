using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace UsageSessions
{
    internal static class FindPromptsTests
    {
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
        static Row R(string p,string id,string title)
        {
            return new Row{Provider=p,Id=id,Title=title,Utc=DateTime.UtcNow.AddMinutes(-5)};
        }
        static PromptItem Input(Row r,string text)
        {
            return new PromptItem{Provider=r.Provider,Session=r.Id,Text=text,Utc=DateTime.UtcNow.AddMinutes(-10)};
        }
        public static void Main()
        {
            var rows=new[]{R("Claude Code","a","Report title"),R("Codex","b","Another title"),
                R("Claude Code","c","ClaudeMonitor Report"),R("Kimi","desktop:key","Report Kimi"),R("Grok","feed:key","Feed")};
            var custom=R("Custom","c","Report");
            var privateRow=R("Hidden","x","Report");privateRow.Detail="folder / kIMimONitor";
            var choices=FindPrompts.Choices(new Snapshot(),rows.Concat(new[]{custom,privateRow,custom}));
            Check(choices.SequenceEqual(Feeds.Sources.Concat(new[]{"Custom","その他"})),"provider order, no monitor-only labels");
            Check(!FindPrompts.Eligible(privateRow) && FindPrompts.Eligible(R("Codex","a","Monitor description")),"monitor exclusions");
            int read=0;
            Func<Row,Action<int>,IEnumerable<PromptItem>> reader=(r,check)=>{
                check(20);read++;
                var stale=Input(r,"old report");stale.Utc=DateTime.UtcNow.AddDays(-2);
                var other=Input(r,"other report");other.Session="mismatch";
                var reply=Input(r,"reply report");reply.Kind="task";
                return new[]{Input(r,"report text"),Input(r,"report "+new string('x',8100)),Input(r,"report test@example.org"),stale,other,reply};
            };
            DateTime period=DateTime.UtcNow.AddDays(-1);
            var title=FindPrompts.Search(rows,"",period,"REPORT",false,reader,CancellationToken.None,null);
            Check(title.Hits.Count==2 && read==0 && title.Hits.All(h=>!h.Body),"title-only must not touch transcripts");
            var hit=FindPrompts.Search(rows,"",period,"report",true,reader,CancellationToken.None,null);
            Check(read==2 && hit.Hits.Count==4 && hit.WithInput==2 && hit.Hits.Count(h=>h.Body)==2,"title and verified sends");
            var filtered=FindPrompts.Search(rows,"Codex",period,"Report",true,reader,CancellationToken.None,null);
            Check(filtered.Hits.Count==1 && filtered.Hits.Single().Text=="report text","provider and time");
            var max=FindPrompts.Search(rows,"Codex",period,"report",true,(r,c)=>{c(257*1024*1024);return reader(r,c);},CancellationToken.None,null);
            Check(max.Limited && max.Hits.Count==0,"bounded I/O");
            var many=Enumerable.Range(0,400).Select(i=>R("Codex","x"+i,"Report")).ToArray();
            var cap=FindPrompts.Search(many,"",period,"Report",true,reader,CancellationToken.None,null);
            Check(cap.Limited && cap.Hits.Count==360 && cap.Scanned==160,"conversation and result caps");
            var second=FindPrompts.Search(many,"",period,"Report",true,reader,CancellationToken.None,null,cap.Next);
            var third=FindPrompts.Search(many,"",period,"Report",true,reader,CancellationToken.None,null,second.Next);
            Check(second.Hits.Count==360 && third.Hits.Count==80 && third.Next==null,"independent title and body offsets");
            var combined=cap.Hits.Concat(second.Hits).Concat(third.Hits).ToList();
            Check(combined.Count==800 && combined.GroupBy(h=>h.Session.Id).Count(g=>g.Count(h=>h.Body)==1 && g.Count()==2)==400,"no records skipped or duplicated");
            var onlyTitles=FindPrompts.Search(many,"",period,"Report",false,null,CancellationToken.None,null);
            Check(onlyTitles.Next!=null && onlyTitles.Hits.Count==200 && onlyTitles.Scanned==0,"title-only pagination");
            var dense=Enumerable.Range(0,401).Select(i=>Input(rows[1],"Report "+i)).ToArray();
            Func<Row,Action<int>,IEnumerable<PromptItem>> busy=(r,c)=>dense;
            var firstDense=FindPrompts.Search(rows,"Codex",period,"Report",true,busy,CancellationToken.None,null);
            var secondDense=FindPrompts.Search(rows,"Codex",period,"Report",true,busy,CancellationToken.None,null,firstDense.Next);
            var endDense=FindPrompts.Search(rows,"Codex",period,"Report",true,busy,CancellationToken.None,null,secondDense.Next);
            Check(firstDense.Hits.Count==200 && secondDense.Hits.Count==200 && endDense.Hits.Single().Text=="Report 400" &&
                endDense.Next==null && firstDense.Hits.Concat(secondDense.Hits).Select(h=>h.Text).Distinct().Count()==400,"intra-conversation paging");
            var oversized=FindPrompts.Search(rows,"",period,"Report",true,(r,c)=>{c(257*1024*1024);return reader(r,c);},CancellationToken.None,null);
            Check(oversized.Skipped==1 && oversized.Next!=null && oversized.Next.Row==1,"oversized row cannot trap the cursor");
            var saved=R("Kimi","run:key","Report test@example.org");
            var manual=Input(saved,"Report draft");manual.Kind="manual";
            var local=FindPrompts.Search(new[]{saved},"",period,"Report",true,(r,c)=>new[]{manual,Input(r,"Report not a manual draft")},CancellationToken.None,null);
            Check(local.Hits.Count==1 && local.Hits[0].Text==manual.Text && local.Hits[0].Source=="共同依頼","masked title, saved request not mislabelled as sent");
            var mixed=FindPrompts.Search(rows,"Codex",period,"Report",true,(r,c)=>{var imp=Input(r,"report");imp.Kind="manual";return new[]{imp};},CancellationToken.None,null);
            Check(mixed.Hits.Count==0,"do not mix manual and external inputs");
            var jobs=Feeds.Sources.Select(p=>new Assignment{Provider=p,Id=Guid.NewGuid().ToString("N"),Input="Question",Output="Answer "+p,
                Stamp=DateTime.UtcNow.AddMinutes(-1).Ticks}).ToList();
            var jobRows=jobs.Select(j=>j.AsRow()).ToArray();
            var noAnswers=FindPrompts.Search(jobRows,"",period,"answer",false,null,CancellationToken.None,null);
            Check(noAnswers.Hits.Count==0,"answers are opt-in");
            var allAnswers=FindPrompts.Search(jobRows,"",period,"answer",false,null,CancellationToken.None,null,answers:jobs);
            Check(allAnswers.Hits.Count==Feeds.Sources.Length && allAnswers.Hits.All(h=>h.Answer && !h.Body && !h.CanDraft &&
                h.Source=="保存回答" && h.Text=="Answer "+h.AI),"all linked local results, no handoff or external reads");
            var oneAnswer=FindPrompts.Search(jobRows,"Kimi",period,"answer",false,null,CancellationToken.None,null,answers:jobs);
            Check(oneAnswer.Hits.Single().AI=="Kimi","filter stored answers");
            var withNext=FindPrompts.Search(jobRows.Concat(many),"",period,"r",false,null,CancellationToken.None,null,answers:jobs);
            var nextPage=FindPrompts.Search(jobRows.Concat(many),"",period,"r",false,null,CancellationToken.None,null,withNext.Next,answers:jobs);
            Check(withNext.Next!=null && withNext.Hits.Any(h=>h.Answer) && !nextPage.Hits.Any(h=>h.Answer),"no repeated answers after paging");
            jobs[0].Output="Answer test@example.org";
            jobs[1].Output="Answer "+new string('w',7985)+" password=abc123";
            jobs[2].Output="Answer "+new string('w',23994);
            jobs[3].Output="Answer 顧客名：テスト";
            jobs[4].Stamp=DateTime.UtcNow.AddDays(-2).Ticks;
            jobs[5].Output=new string('x',23994)+"Answer";
            jobs.Add(new Assignment{Id="missing",Provider="Codex",Output="Answer",Stamp=DateTime.UtcNow.Ticks});
            var protectedAnswers=FindPrompts.Search(jobRows,"",period,"answer",false,null,CancellationToken.None,null,answers:jobs);
            Check(protectedAnswers.Hits.Single().Text.Length==24000 && !protectedAnswers.Hits[0].CanDraft,
                "exclude secrets across slices, oversized, stale and unlinked answers");
            using(var token=new CancellationTokenSource())
            {
                bool cancelled=false;
                try {FindPrompts.Search(rows,"",period,"report",true,(r,c)=>{token.Cancel();return reader(r,c);},token.Token,null);}
                catch(OperationCanceledException){cancelled=true;}
                Check(cancelled,"interrupt inside reader");
            }
            Console.WriteLine("Cross-provider local title and prompt search fixtures passed");
        }
    }
}
