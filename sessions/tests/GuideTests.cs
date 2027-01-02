using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions {
 internal static class GuideTests {
    static int count;
    internal static void Check(bool ok,string message){
        if(!ok)throw new InvalidOperationException("Guide: "+message);
        count++;
    }
    [STAThread] static int Main(){
        try{
            // Fresh process and disposable synthetic settings. Never contact a provider.
            string path=Path.Combine(Path.GetTempPath(),"UsageSessions-guide-"+Guid.NewGuid().ToString("N"));
            const BindingFlags flags=BindingFlags.Static | BindingFlags.NonPublic;
            typeof(Feeds).GetField("Root",flags).SetValue(null,path);
            typeof(Feeds).GetField("Folder",flags).SetValue(null,Path.Combine(path,"feeds"));
            ProfileRun.Root=Path.Combine(path,"Profiles");
            Check(Feeds.Root==path && !Directory.Exists(path) && AutoQuota.Options.FileName==Path.Combine(path,"connections.json"),"isolated");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Check(GuideLesson.All.Length==10 && GuideLesson.All.Select(x=>x.Action).Distinct().Count()==10,"course");
            var muse=GuideChange.Create("link-muse",new AutoQuota(),null);
            Check(muse.Title.Contains("01") && muse.Effect.Contains("02〜10") && muse.NextStep.Contains("＋ ログイン"),"Muse single-row setting and multi-account path");
            Check(GuideLesson.All.Single(x=>x.Action=="connect").Check.Contains("10 アカウントまで"),"Muse account limit");
            Check(GuideChange.Create("anything",null,null)==null,"no arbitrary operation");
            Check(GuideChange.Custom("夜9時から朝7時まで静かにして").After=="21 時 〜 7 時","night");
            Check(GuideChange.Custom("22時から8時まで通知を止めて").After=="22 時 〜 8 時","24 hour");
            Check(GuideChange.Custom("残り２０％で教えて").After.Contains("20%"),"full width");
            foreach(var text in new[]{"残り0%で教えて","残り100%で知らせて","24時から6時まで静かにして","9時から9時まで静かにして",
                "残り20％で教えて、作業も消して","何もしないで","夜9時から朝7時まで静かにしないで","朝7時まで静かにして"})
                Check(GuideChange.Custom(text)==null,"invalid inputs");
            var prefs=new AutoQuota();
            prefs.Set(new[]{true,false,false,false,false,true,true});
            var link=GuideChange.Create("link-kimi",prefs,null);
            Check(!prefs.All[2].Enabled && !link.Same,"no write on suggestion");
            link.Commit(false);
            Check(new AutoQuota().Flags().SequenceEqual(new[]{true,false,true,false,false,true,true}),"single flag change");
            link.Commit(true);
            Check(new AutoQuota().Flags().SequenceEqual(new[]{true,false,false,false,false,true,true}),"restore original flags");
            Desk.Change(d=>{d.Quiet=false;d.Alerts=false;d.NotifyLow=false;d.Threshold=11;d.Pin=false;});
            var low=GuideChange.Custom("残り20%で知らせて");
            low.Commit(false);
            Check(Desk.Current.Threshold==20 && Desk.Current.NotifyLow && Desk.Current.Alerts,"enable");
            Desk.Change(d=>d.Pin=true);
            low.Commit(true);
            Check(Desk.Current.Pin && !Desk.Current.NotifyLow && !Desk.Current.Alerts && Desk.Current.Threshold==11,"preserve later unrelated edits");
            var pin=GuideChange.Create("pin",null,null);
            Check(pin.Same,"already set");
            var delayed=GuideChange.Create("finish",null,null);
            Desk.Change(d=>d.NotifyDone=!d.NotifyDone);
            bool refused=false;try{delayed.Commit(false);}catch(InvalidOperationException){refused=true;}
            Check(refused && !Desk.Current.Alerts,"stale write");
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))
            using(var window=new Window(signal,true))
            {
                using(var g=new GettingStarted(window))g.CheckGuide();
                window.CheckNestedPractice();
                window.CheckGuideReport();
            }
            var progress=GuideProgress.Load();
            Check(progress.Step==1 && progress.Done[0] && !progress.Done[1],"resume lesson");
            string saved=Path.Combine(path,"guide-v1.txt");
            Check(File.ReadAllText(saved)=="1|1000000000","progress stores no text");
            File.WriteAllText(saved,"9999|invalid");
            Check(GuideProgress.Load().Step==0,"malformed progress");
            Check(!File.Exists(Path.Combine(path,"assignments-v1.bin")),"no dispatch");
            foreach(var file in Directory.GetFiles(path)){
                if(new[]{"guide-v1.txt","connections.json","workspace-v1.bin"}.Contains(Path.GetFileName(file)))File.Delete(file);
            }
            if(!Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path);
            Console.WriteLine("Guide settings and navigation: "+count+" checks passed, no requests sent.");
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
 }
 internal sealed partial class Window {
    internal void CheckGuideReport(){
        bool opened=false,returned=false;
        using(var guide=new GettingStarted(this)){
            BeginInvoke((Action)delegate{
                try{
                    BeginInvoke((Action)delegate{
                        opened=InPage && pages.Peek().Editor is UsageReportForm && !pages.Peek().Editor.TopLevel;
                        if(InPage && pages.Peek().Editor!=guide)ClosePage();
                    });
                    guide.ClickReport();
                    returned=InPage && pages.Peek().Editor==guide;
                }finally{guide.Close();}
            });
            Inside.Show(guide,this);
        }
        GuideTests.Check(opened && returned && !InPage,"report opens inside guide and returns");
    }
    internal void CheckNestedPractice(){
        var hwnd=Handle;
        bool reached=false,returned=false,prepared=false;
        using(var guide=new GettingStarted(this)){
            BeginInvoke((Action)delegate{
                try{
                    BeginInvoke((Action)delegate{
                        if(!InPage || !(pages.Peek().Editor is Studio)){if(InPage)ClosePage();return;}
                        var lesson=(Studio)pages.Peek().Editor;
                        reached=lesson.Text.Contains("練習") && !lesson.TopLevel;
                        try{
                            BeginInvoke((Action)delegate{
                                prepared=InPage && pages.Peek().Editor is Question &&
                                    pages.Peek().Editor.Text.Contains("送信なし");
                                if(InPage && pages.Peek().Editor!=lesson)ClosePage();
                            });
                            typeof(Studio).GetMethod("Prepare",BindingFlags.NonPublic | BindingFlags.Instance).Invoke(lesson,null);
                        }finally{if(!lesson.IsDisposed)lesson.Close();}
                    });
                    GuideAction("practice");
                    returned=InPage && pages.Peek().Editor==guide;
                }finally{guide.Close();}
            });
            Inside.Show(guide,this);
        }
        GuideTests.Check(reached && prepared && returned && !InPage,"nested practice without sending");
    }
 }
 internal sealed partial class GettingStarted {
    internal void ClickReport(){
        // The shell is deliberately invisible, so PerformClick() would be ignored.
        var button=pages[3].Controls.OfType<Button>().Single(b=>b.Text=="活用レポートを見る");
        typeof(Button).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(button,new object[]{EventArgs.Empty});
    }
    internal void CheckGuide(){
        Action<bool,string> checkTest=GuideTests.Check;
        checkTest(!Visible && !shell.Visible && choices.Count==21,"directory in hidden page");
        foreach(var label in new[]{"見本で練習","AI を選ぶ","Copilot","Gemini","活用レポートを見る"})
            checkTest(pages[3].Controls.OfType<Button>().Count(b=>b.Text==label)==1,"graph route "+label);
        foreach(var label in pages[3].Controls.OfType<Label>().Where(c=>c.Text.Length>5)){
            var size=TextRenderer.MeasureText(label.Text,label.Font,new System.Drawing.Size(label.Width,int.MaxValue),
                TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak);
            checkTest(size.Height<=label.Height,"first graph instructions fit: "+label.Text);
        }
        checkTest(choices.Any(b=>((string[])b.Tag)[0]=="report"),"report discoverable");
        foreach(var item in GuideLesson.All)checkTest(item.Action=="practice" || choices.Any(x=>((string[])x.Tag)[0]==item.Action),"lesson "+item.Action);
        foreach(var item in GuideLesson.All.Take(4)){
            foreach(var pair in new[]{new{label=hint,text=item.Hint},new{label=check,text=item.Check}}){
                var size=TextRenderer.MeasureText(pair.text,pair.label.Font,
                    new System.Drawing.Size(pair.label.Width,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
                checkTest(size.Height<=pair.label.Height,"instructions fit: "+item.Action+" / "+size.Height+" / "+pair.label.Height);
            }
        }
        checkTest(open.Text=="AI を選ぶ" && hint.Text.Contains("保存して再確認"),"first step points to real controls");
        LessonHelp();
        checkTest((string)alternate.Tag=="connect" && alternate.Enabled,"access AI missing from assistant list");
        ShowTab(0);
        Complete();
        checkTest(progress.Step==1 && progress.Done[0],"next");
        ShowTab(1);local.Checked=false;
        request.Text="夜9時から朝7時まで静かにして";Resolve();
        checkTest(apply.Enabled && !Desk.Current.Quiet,"preview only");
        request.Text="わからないよ";Execute();
        checkTest(!apply.Enabled && !Desk.Current.Quiet,"edit invalidates preview");
        request.Text="夜9時から朝7時まで静かにして";Resolve();Execute();
        checkTest(Desk.Current.Quiet && Desk.Current.QuietStart==21 && Desk.Current.QuietEnd==7,"applied");
        checkTest(Desk.Load(Path.Combine(Feeds.Root,"workspace-v1.bin")).QuietStart==21,"persisted");
        Undo();
        checkTest(!Desk.Current.Quiet && !undo.Enabled,"undo");
        request.Text="作業中だけ見せて";Resolve();
        checkTest(action=="active" && Destination=="","no implicit navigation");
        Offer("unsupported",true);checkTest(action=="" && !apply.Enabled,"unknown blocked");
        Offer("invite",true);checkTest(action=="invite" && proposed==null,"invitation preview only");
        ShowTab(2);filter.Text="領収書";
        checkTest(!Visible && !shell.Visible && Destination=="","no automatic window");
    }
 }
}
