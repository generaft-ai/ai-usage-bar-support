using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    // Ephemeral search only. No index, disk cache, network or automatic transfer.
    internal sealed class FindPrompts : ShareForm
    {
        internal sealed class Hit
        {
            internal Row Session;
            internal ArtifactFile File;
            internal string Text;
            internal DateTime Utc;
            internal bool Body,Answer;
            internal bool CanDraft {get{return !Answer && File==null && Session!=null;}}
            internal string AI {get{return File==null?Session.Provider:File.AI;}}
            internal string Source {get{return Answer?"保存回答":File!=null?"成果物候補":!Body?"会話名":IsRun(Session)?"共同依頼":"送信文";}}
        }
        // Independent offsets: an abundance of files must not push older conversations off the page.
        internal sealed class Page
        {
            internal int Titles,Files,Row,Within;
            internal bool AnswersDone;
        }
        internal sealed class Report
        {
            internal List<Hit> Hits=new List<Hit>();
            internal int Scanned,Eligible,Skipped,WithInput;
            internal bool Limited;
            internal Page Next;
        }
        sealed class Limit : Exception {}
        const int MaxRows=160, MaxResults=200;
        const long MaxScan=256L*1024*1024;
        static readonly string[] Monitors={"ClaudeMonitor","GrokMonitor","KimiMonitor","AntigravityMonitor"};
        static bool Includes(string s,string query)
        {
            return (s??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        }
        static bool IsMonitor(string text)
        {
            return Includes(text,"Monitor") && Monitors.Any(name=>Includes(text,name));
        }
        internal static bool Eligible(Row r)
        {
            return r!=null && !String.IsNullOrWhiteSpace(r.Id) && !String.IsNullOrWhiteSpace(r.Provider) &&
                !IsMonitor(r.Title) && !IsMonitor(r.Detail);
        }
        static bool IsRun(Row r){return r.Id.StartsWith("run:",StringComparison.Ordinal);}
        static bool HasReader(Row r)
        {
            if(!Feeds.Sources.Contains(r.Provider) || r.Id.StartsWith("feed:") || r.Id.StartsWith("manual:") ||
                r.Id=="manual")return false;
            if(IsRun(r))return true;
            return r.Provider!="Kimi" || r.Id.StartsWith("cli:",StringComparison.Ordinal);
        }
        internal static IEnumerable<PromptItem> Own(Row row,Action<int> count)
        {
            if(IsRun(row))
            {
                var item=Dispatch.Items().FirstOrDefault(x=>x.Key==row.Key);
                if(item==null || string.IsNullOrEmpty(item.Input))return new PromptItem[0];
                if(count!=null)count(item.Input.Length*2);
                return new[]{new PromptItem{Kind="manual",Provider=item.Provider,Session=row.Id,Text=item.Input,
                    Utc=new DateTime(item.Stamp,DateTimeKind.Utc)}};
            }
            return row.Provider=="Codex" || row.Provider=="Claude Code" || row.Provider=="Grok" ?
                LocalPrompts.Read(row,count):MorePrompts.Read(row,count);
        }
        static bool SafeLabel(string provider,string text)
        {
            return Sharing.CheckBase(new PromptItem{Provider=provider,Text=text,Utc=DateTime.UtcNow})=="";
        }
        static bool SafeAnswer(string text)
        {
            if(string.IsNullOrWhiteSpace(text) || text.Length>24000)return false;
            // Use the same guard as a draft. Overlap slices to cover credentials at the boundary.
            const int overlap=512;
            for(int i=0;i<text.Length;i+=Sharing.MaxText-overlap)
            {
                var part=text.Substring(i,Math.Min(Sharing.MaxText,text.Length-i));
                if(!string.IsNullOrWhiteSpace(part) && Route.Guard(part)!="")return false;
                if(i+part.Length==text.Length)break;
            }
            return true;
        }
        internal static Report Search(IEnumerable<Row> snapshot,string provider,DateTime after,string term,bool body,
            Func<Row,Action<int>,IEnumerable<PromptItem>> reader,CancellationToken cancel,Action<int,int> progress,
            Page page=null,ArtifactScan files=null,IEnumerable<Assignment> answers=null)
        {
            cancel.ThrowIfCancellationRequested();
            var report=new Report();
            string word=(term??"").Trim();
            if(word.Length==0 || word.Length>160)return report;
            if(page==null)page=new Page();
            var next=new Page{Titles=page.Titles,Files=page.Files,Row=page.Row,Within=page.Within,AnswersDone=true};
            bool more=false;
            var rows=snapshot.Where(r=>r!=null && (provider=="" || r.Provider==provider) &&
                (after==DateTime.MinValue || r.Utc==DateTime.MinValue || r.Utc>=after) && Eligible(r))
                .OrderByDescending(r=>r.Utc).ToList();
            foreach(var row in rows.Skip(page.Titles))
            {
                cancel.ThrowIfCancellationRequested();
                if(row.Utc>=after && Includes(row.Title,word) && SafeLabel(row.Provider,row.Title))
                {
                    if(report.Hits.Count>=MaxResults){more=true;break;}
                    report.Hits.Add(new Hit{Session=row,Text=row.Title,Utc=row.Utc});
                }
                next.Titles++;
            }
            // Sessions retains at most 80 local assignments. Only search the stored answer
            // field on explicit opt-in, never trace files, reasoning records or provider histories.
            if(answers!=null && !page.AnswersDone)
            {
                var local=rows.Where(IsRun).ToLookup(r=>r.Key);
                foreach(var item in answers.Take(80))
                {
                    cancel.ThrowIfCancellationRequested();
                    if(item==null || item.Stamp<=0 || item.Stamp>DateTime.MaxValue.Ticks || !Includes(item.Output,word))continue;
                    var row=local[item.Key].FirstOrDefault();
                    var stamp=new DateTime(item.Stamp,DateTimeKind.Utc);
                    if(row==null || stamp<after || stamp>DateTime.UtcNow.AddMinutes(2) || !SafeAnswer(item.Output))continue;
                    report.Hits.Add(new Hit{Session=row,Text=item.Output,Utc=stamp,Answer=true});
                }
            }
            if(files!=null)
            {
                report.Skipped+=files.Skipped;
                report.Limited|=files.Limited;
                int added=0;
                foreach(var file in files.Files.Skip(page.Files))
                {
                    cancel.ThrowIfCancellationRequested();
                    var utc=file.Changed.ToUniversalTime();
                    if((provider=="" || provider==file.AI) && utc>=after && Includes(file.Full,word) &&
                        SafeLabel(file.AI,file.Name))
                    {
                        if(added>=MaxResults){more=true;break;}
                        report.Hits.Add(new Hit{File=file,Text=file.Full,Utc=utc});added++;
                    }
                    next.Files++;
                }
            }
            var due=Stopwatch.StartNew();
            long left=MaxScan;
            Action<int> count=n=>{
                cancel.ThrowIfCancellationRequested();
                if(n<0 || (left-=n)<0 || due.Elapsed.TotalSeconds>60)throw new Limit();
            };
            var available=body?rows.Where(HasReader).ToList():new List<Row>();
            report.Eligible=available.Count;
            int hits=0;
            try
            {
                foreach(var row in available.Skip(page.Row).Take(MaxRows))
                {
                    count(0);
                    if(progress!=null)progress(next.Row,report.Eligible);
                    try
                    {
                        bool readable=false;int matches=0;
                        foreach(var p in reader(row,count))
                        {
                            count(0);
                            if(p==null || p.Kind!=(IsRun(row)?"manual":"prompt") || p.Provider!=row.Provider || p.Session!=row.Id ||
                                p.Utc<after || Sharing.CheckBase(p)!="")continue;
                            if(!readable){report.WithInput++;readable=true;}
                            if(!Includes(p.Text,word))continue;
                            if(++matches<=next.Within)continue;
                            if(hits>=MaxResults)throw new Limit();
                            report.Hits.Add(new Hit{Session=row,Text=p.Text,Utc=p.Utc,Body=true});
                            hits++;next.Within++;
                        }
                        report.Scanned++;
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Limit){throw;}
                    catch(System.IO.IOException){report.Skipped++;}
                    catch(UnauthorizedAccessException){report.Skipped++;}
                    catch(System.Security.SecurityException){report.Skipped++;}
                    catch(ArgumentException){report.Skipped++;}
                    catch(NotSupportedException){report.Skipped++;}
                    next.Row++;next.Within=0;
                }
            }
            catch(Limit)
            {
                report.Limited=true;
                // Retry a partial row with a fresh budget. If a full page cannot make
                // progress, flag the oversized row and continue with the following one.
                if(page.Row==next.Row && page.Within==next.Within)
                {report.Skipped++;next.Row++;next.Within=0;}
            }
            cancel.ThrowIfCancellationRequested();
            if(more || next.Row<available.Count){report.Next=next;report.Limited=true;}
            report.Hits=report.Hits.OrderByDescending(x=>x.Utc).ToList();
            return report;
        }
        static string Snippet(string text,string term)
        {
            int start=Math.Max(0,text.IndexOf(term,StringComparison.OrdinalIgnoreCase)-26);
            if(start>0 && Char.IsLowSurrogate(text[start]))start--;
            return (start==0?"":"…")+Summary(text.Substring(start));
        }

        readonly Row[] rows;
        readonly ComboBox provider,period;
        readonly TextBox query,preview;
        readonly CheckBox full,artifacts,answers;
        readonly DataGridView table;
        readonly Button go,stop,pick,older,newer;
        readonly Label status,caption;
        CancellationTokenSource running;
        readonly List<Hit> shown=new List<Hit>();
        readonly List<Page> pages=new List<Page>();
        ArtifactScan foundFiles;
        Page next;
        bool fileError;
        Hit selected;
        string lastTerm="";
        internal static void Open(IWin32Window owner,Snapshot snap,string term,Action<Row,string> use)
        {
            if(snap==null)return;
            Hit item;
            using(var window=new FindPrompts(snap,term))
            {
                if(Inside.Show(window,owner)!=DialogResult.OK)return;
                item=window.selected;
            }
            if(item!=null && item.CanDraft && use!=null)use(item.Session,item.Text);
        }

        // Do not inspect every title on the UI thread just to populate the filter.
        // A new provider still needs one eligible parent before it can be listed.
        internal static string[] Choices(Snapshot snap,IEnumerable<Row> parents)
        {
            var choices=Feeds.Sources.Concat(snap.Providers).Distinct().ToList();
            var known=new HashSet<string>(choices);
            foreach(var row in parents){
                if(known.Contains(row.Provider) || !Eligible(row))continue;
                known.Add(row.Provider);choices.Add(row.Provider);
            }
            if(!known.Contains("その他"))choices.Add("その他");
            return choices.ToArray();
        }
        internal FindPrompts(Snapshot snap,string term):base("会話・依頼・回答・成果物の横断検索",950,665)
        {
            SuspendLayout();
            // The worker in Search applies Eligible to every parent before any read.
            rows=snap.Rows.Where(x=>x!=null && !snap.Children.Contains(x.Key)).ToArray();
            L("会話・依頼・回答・成果物の横断検索",22,10,444,36,Heading);
            L("この PC 内で検索します。検索語や結果は保存・送信しません。",470,14,458,28);
            L("キーワード",22,55,311,23);L("AI",344,55,163,23);L("期間",520,55,151,23);
            query=Add(new TextBox{MaxLength=160},22,82,310,28,"検索する文字列");
            query.Text=(term??"").Length>160?term.Substring(0,160):term??"";
            provider=Combo("検索対象の AI",344,82,163);
            provider.Items.Add("すべての AI");
            provider.Items.AddRange(Choices(snap,rows));
            provider.SelectedIndex=0;
            period=Combo("送信・更新期間",520,82,151);
            period.Items.AddRange(new[]{"全期間","今日","過去7日","過去30日","過去90日"});
            period.SelectedIndex=0;
            go=B("検索",685,78,118,Start,true);
            stop=B("中止",815,78,113,CancelScan);
            stop.Enabled=false;
            full=Add(new CheckBox{Text="本人の送信文・共同依頼",Font=Strong},22,117,211,28);
            artifacts=Add(new CheckBox{Text="成果物の名前・場所",Font=Strong},242,117,180,28);
            answers=Add(new CheckBox{Text="Sessions の保存回答（閲覧のみ）",Font=Strong},431,117,268,28);
            L("入力は1ページ最大160会話",709,116,216,28);
            L("親会話名は常に検索。機密候補、外部の回答・添付、Kimi Desktop の本文、8,000字超の入力は除外。ファイル本文は読みません。",22,145,904,23);
            table=Table("一致した会話名・送信文・共同依頼・保存回答・成果物候補",22,179,906,222,new[]{"更新・送信日時","AI","種類","一致した箇所"},new[]{163,140,109,0});
            status=L("会話名・共同依頼・成果物は更新日時、送信文は送信日時で検索します。",22,405,906,28);
            caption=L("選択した内容",22,439,904,28,Strong);
            preview=BodyBox("選択した検索結果の全文",22,470,906,114);
            newer=B("前へ",22,604,95,()=>StartPage(pages.Count-2));
            older=B("次へ",126,604,95,()=>StartPage(pages.Count));
            older.Enabled=newer.Enabled=false;
            L("成果物はフォルダーから推定した候補です。",242,602,366,36);
            B("閉じる",620,604,101,Close);
            pick=B("引き継ぎに使う",733,604,195,SelectForUse,true);
            pick.Enabled=false;
            AcceptButton=go;
            query.TextChanged+=delegate{ClearResults();};
            full.CheckedChanged+=delegate{ClearResults();};
            artifacts.CheckedChanged+=delegate{ClearResults();};
            answers.CheckedChanged+=delegate{ClearResults();};
            provider.SelectedIndexChanged+=delegate{ClearResults();};
            period.SelectedIndexChanged+=delegate{ClearResults();};
            table.CurrentCellChanged+=delegate{Preview();};
            table.CellDoubleClick+=(o,e)=>{if(e.RowIndex>=0 && Current!=null && Current.File!=null)SelectForUse();};
            FormClosing+=delegate{CancelScan();};
            KeyPreview=true;
            KeyDown+=delegate(object o,KeyEventArgs e){
                if(e.KeyCode==Keys.Escape){if(running!=null)CancelScan();else Close();e.SuppressKeyPress=true;}
            };
            Shown+=delegate{query.Focus();if(query.Text.Trim()!="")Start();};
            ResumeLayout(true);
        }
        void CancelScan()
        {
            if(running!=null){running.Cancel();stop.Enabled=false;status.Text="検索を中止しています…";}
        }
        void ClearResults()
        {
            pages.Clear();next=null;foundFiles=null;fileError=false;
            older.Enabled=newer.Enabled=false;
            shown.Clear();table.Rows.Clear();Preview();
            status.Text="「検索」で親会話名とチェックした対象を検索します。1ページにつき各200件まで。";
        }
        Hit Current
        {
            get
            {
                int i=table.CurrentCell==null ? -1:table.CurrentCell.RowIndex;
                return i>=0 && i<shown.Count?shown[i]:null;
            }
        }
        void SelectForUse()
        {
            if(running!=null || Current==null)return;
            if(Current.File!=null)
            {
                try{Artifacts.Reveal(Current.File);}
                catch{Warn("ファイルの場所を確認できません。もう一度検索してください。");}
                return;
            }
            if(!Current.CanDraft)return;
            selected=Current;DialogResult=DialogResult.OK;
        }
        void Preview()
        {
            var h=Current;
            caption.Text=h==null?"選択した内容":h.AI+"　・　"+(h.File!=null?h.File.Name+"　・　"+h.File.Size:
                SafeLabel(h.AI,h.Session.Title)?h.Session.Title:"会話名は非表示");
            pick.Text=h!=null && h.Answer?"保存回答は閲覧のみ":h!=null && h.File!=null?"フォルダーで選択":"引き継ぎに使う";
            pick.Enabled=h!=null && (h.CanDraft || h.File!=null) && running==null;
            ShowText(preview,h==null?"":h.Text);
            if(h!=null && lastTerm.Length>0)
            {
                int index=preview.Text.IndexOf(lastTerm,StringComparison.OrdinalIgnoreCase);
                if(index>=0){preview.Select(index,lastTerm.Length);preview.ScrollToCaret();}
            }
        }
        void Start()
        {
            if(running!=null)return;
            ClearResults();StartPage(0);
        }
        async void StartPage(int index)
        {
            if(running!=null || index<0 || index>pages.Count)return;
            Page page=index<pages.Count?pages[index]:index==0?new Page():next;
            if(page==null)return;
            var word=query.Text.Trim();
            if(word==""){status.Text="検索するキーワードを入力してください。";query.Focus();return;}
            var filter=provider.SelectedIndex==0?"":provider.Text;
            int days=new[]{0,1,7,30,90}[period.SelectedIndex];
            var since=days==0?DateTime.MinValue:DateTime.Today.AddDays(1-days).ToUniversalTime();
            bool body=full.Checked,files=artifacts.Checked,includeAnswers=answers.Checked;
            lastTerm=word;
            stop.Enabled=true;
            go.Enabled=full.Enabled=query.Enabled=period.Enabled=provider.Enabled=artifacts.Enabled=answers.Enabled=false;
            older.Enabled=newer.Enabled=pick.Enabled=false;
            status.Text="会話名を検索しています…";
            var cts=running=new CancellationTokenSource();
            try
            {
                IProgress<string> progress=new Progress<string>(message=>{
                    if(!IsDisposed && running==cts && !cts.IsCancellationRequested)status.Text=message;
                });
                var scan=foundFiles;bool failed=fileError;
                var report=await Task.Run(()=>{
                    if(files && scan==null && !failed)
                    {
                        progress.Report("成果物の名前と場所を検索しています…");
                        var custom=new List<ArtifactFolder>();
                        try{custom=Artifacts.Load(Feeds.Root);}catch{failed=true;}
                        try{scan=ArtifactScan.LocalFolders(custom,cts.Token);}catch{failed=true;}
                    }
                    return Search(rows,filter,since,word,body,Own,cts.Token,
                        (i,total)=>progress.Report("送信文・共同依頼を検索中　"+(i+1)+" / "+total+" 会話"),page,scan,
                        includeAnswers && !page.AnswersDone?Dispatch.Items():null);
                });
                if(IsDisposed || Disposing)return;
                cts.Token.ThrowIfCancellationRequested();
                foundFiles=scan;fileError=failed;
                if(index<pages.Count)pages.RemoveRange(index,pages.Count-index);
                pages.Add(page);next=report.Next;
                shown.Clear();table.Rows.Clear();shown.AddRange(report.Hits);
                foreach(var h in shown)
                    table.Rows.Add(h.Utc==DateTime.MinValue?"日時不明":h.Utc.ToLocalTime().ToString("yyyy/MM/dd HH:mm"),
                        h.AI,h.Source,h.File!=null?h.File.Name:Snippet(h.Text,word));
                status.Text=pages.Count+" ページ　・　一致 "+shown.Count+" 件"+
                    (body?"　・　対象 "+report.Eligible+" 会話中、このページで本文を確認 "+report.WithInput+" 件":"")+
                    (report.Skipped>0?"　・　読取不可 "+report.Skipped+" 件":"")+
                    (failed?"　・　成果物の取得に一部失敗":"")+
                    (scan!=null && scan.Limited?"　・　成果物は上限まで":"")+
                    (next!=null?"　・　続きは「次へ」":"");
            }
            catch(OperationCanceledException){if(!IsDisposed)status.Text="検索を中止しました。";}
            catch(Exception){if(!IsDisposed)status.Text="検索に失敗しました。対象の AI や期間を絞ってください。";}
            finally
            {
                running=null;
                cts.Dispose();
                if(!IsDisposed && !Disposing)
                {
                    go.Enabled=full.Enabled=query.Enabled=period.Enabled=provider.Enabled=artifacts.Enabled=answers.Enabled=true;
                    newer.Enabled=pages.Count>1;older.Enabled=next!=null;
                    stop.Enabled=false;Preview();
                }
            }
        }
    }
}
