using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions
{
    // Test the home-page connection flow with local, synthetic readings only.
    internal static class MuseRegistrationTests
    {
        static int checks;
        static string LiveText(Form page){
            var label=page.Controls.OfType<Panel>().Single().Controls.OfType<Label>().SingleOrDefault();
            return label==null?"":label.Text;
        }
        static void Until(Func<bool> ready,string why){
            var limit=DateTime.UtcNow.AddSeconds(5);
            while(!ready() && DateTime.UtcNow<limit){Application.DoEvents();Thread.Sleep(30);}
            Check(ready(),why);
        }
        // Keep both pages open while new readings arrive. A single shared
        // label or a snapshot rendered only on Shown would fail this test.
        static void Details(PersonalBook book,AutoQuota auto){
            using(var main=new MuseLogin(1,book,auto))
            using(var second=new MuseLogin(2,book,auto)){
                foreach(var form in new[]{main,second}){
                    form.StartPosition=FormStartPosition.Manual;form.Location=new System.Drawing.Point(-25000,-25000);
                    form.Opacity=0;form.ShowInTaskbar=false;form.Show();
                }
                Until(()=>LiveText(main).Contains("1%") && LiveText(second).Contains("2%"),"initial summary");
                var one=Meter(84);
                var two=Meter(67);
                two.Utc=one.Utc.AddMinutes(-1);
                auto.MuseSource.SeedMuse(one);
                using(var another=new MuseRegistration(2,book,auto)){
                    Directory.CreateDirectory(another.Start());another.Commit(two);
                }
                Until(()=>LiveText(main).Contains("84%") && LiveText(second).Contains("67%"),"live detail timers");
                string a=one.ResetUtc.ToLocalTime().ToString("yyyy/M/d HH:mm:ss");
                string b=two.ResetUtc.ToLocalTime().ToString("yyyy/M/d HH:mm:ss");
                Check(LiveText(main).Contains(a) && !LiveText(main).Contains(b) && LiveText(second).Contains(b) &&
                    !LiveText(second).Contains(a) && LiveText(second).Contains(two.Utc.ToLocalTime().ToString("yyyy/M/d HH:mm:ss")),
                    "reset and original observation stay with their own rows");
                auto.MuseSource.Set(false);
                Until(()=>!LiveText(main).Contains("84%") && LiveText(second).Contains("67%"),"no obsolete value on pause");
                auto.MuseSource.Set(true);
                auto.MuseSource.SeedMuse(Meter(1));
                using(var another=new MuseRegistration(2,book,auto)){
                    Directory.CreateDirectory(another.Start());another.Commit(Meter(2));
                }
            }
        }
        static void Check(bool ok,string why){
            if(!ok)throw new Exception("Muse registration: "+why);
            checks++;
        }
        static Quota Meter(int n){
            return new Quota{Provider="Muse",Label="週間枠",Detail="Muse 公式 Web",Remaining=n,
                Utc=DateTime.UtcNow,ResetUtc=DateTime.UtcNow.AddHours(n),MuseTokens=n+"万"};
        }
        [STAThread]static void Main(){
            string root=Path.Combine(Path.GetTempPath(),"Sessions-muse-login-"+Guid.NewGuid().ToString("N"));
            typeof(Feeds).GetField("Root",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,root);
            Check(Feeds.Root==root && !Directory.Exists(root),"temporary root");
            Exercise(root);
            Console.WriteLine("Muse registration: "+checks+" checks passed.");
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Exercise(string root){
            ProfileRun.Root=Path.Combine(root,"Profiles");
            Check((string)typeof(MuseLink).GetField("Root",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null)==Path.Combine(root,"MuseWeb-v1"),"isolated meter");
            Check(AutoQuota.Options.FileName==Path.Combine(root,"connections.json"),"isolated settings");
            var book=new PersonalBook(Path.Combine(root,"accounts.bin"));
            var auto=new AutoQuota();
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=1;i<=10;i++){
                using(var r=new MuseRegistration(i,book,auto)){
                    Check(r.Direct && !r.Linked,"initial state");
                    var path=r.Start();
                    Check(path.StartsWith(root+Path.DirectorySeparatorChar) && paths.Add(path),"unique folder");
                    Directory.CreateDirectory(path);
                    r.Commit(Meter(i));
                    Check(r.Linked && r.Latest().Remaining==i && r.Latest().MuseTokens==i+"万","first live meter "+i);
                }
            }
            Check(book.View(DateTime.UtcNow).Count==9 && auto.MuseSource.Values().Single().Remaining==1 &&
                AutoQuota.Options.Read().Muse,"one main and nine private");
            Details(book,auto);
            using(var page=new ProfilePage(10,"",new List<string>{"Muse"},book)){
                typeof(ProfilePage).GetMethod("StartLogin",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(page,null);
                Check(page.MuseSlot==10 && page.DialogResult==DialogResult.OK && page.Result==null,"global picker");
            }
            for(int i=1;i<=10;i++){
                using(var r=new MuseRegistration(i,book,auto)){
                    var path=r.Start();
                    Directory.CreateDirectory(path);
                    var invalid=Meter(i);invalid.ResetUtc=DateTime.UtcNow.AddMinutes(-1);
                    try{r.Commit(invalid);throw new Exception("accepted stale value");}catch(InvalidDataException){}
                    r.Cancel();
                    Check(r.Linked && r.Latest().Remaining==i,"cancel preserves previous account");
                    Directory.CreateDirectory(r.Start());
                    r.Commit(Meter(i+10));
                    Check(r.Latest().Remaining==i+10,"replace");
                }
            }
            auto.Set(auto.Flags(),null,false);
            using(var main=new MuseRegistration(1,book,auto)){
                Check(main.Paused && main.Linked && main.Latest()==null && book.View(DateTime.UtcNow).All(x=>x.Quotas.Count==1),"pause 01 only");
                main.Resume();
                Check(!main.Paused && AutoQuota.Options.Read().Muse,"resume main");
                main.Disconnect();
                Check(!main.Linked && !AutoQuota.Options.Read().Muse,"remove main");
            }
            for(int i=10;i>1;i--){
                using(var r=new MuseRegistration(i,book,auto)){
                    Check(r.Linked && r.Latest().Remaining==10+i,"other slots unchanged");
                    r.Disconnect();
                    Check(!r.Linked && book.View(DateTime.UtcNow).Count==i-2,"remove only target");
                }
            }
            Check(SpinWait.SpinUntil(()=>Directory.GetFileSystemEntries(ProfileRun.Root).Length==0 &&
                Directory.GetFileSystemEntries(Path.Combine(root,"MuseWeb-v1")).Length==0,15000),"profiles retired");
            foreach(var dir in new[]{"Profiles","MuseWeb-v1"})Directory.Delete(Path.Combine(root,dir));
            foreach(var file in new[]{"accounts.bin","connections.json"})File.Delete(Path.Combine(root,file));
            Directory.Delete(root);
        }
    }
}
