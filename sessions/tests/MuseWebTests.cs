using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UsageSessions
{
    internal static class MuseWebTests
    {
        static int checks;
        static void Check(bool test,string reason){
            if(!test)throw new Exception("Muse web: "+reason);
            checks++;
        }
        static void ProfileLifecycle(){
            string temp=Path.Combine(Path.GetTempPath(),"Sessions-muse-web-"+Guid.NewGuid().ToString("N"));
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
            typeof(Feeds).GetField("Root",flags).SetValue(null,temp);
            if(Feeds.Root!=temp || Directory.Exists(temp))throw new IOException();
            TestInFolder(temp);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void TestInFolder(string temp){
            string root=Path.Combine(temp,"MuseWeb-v1");
            Check((string)typeof(MuseLink).GetField("Root",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null)==root,"isolated");
            string id=MuseLink.Stage();
            string folder=MuseLink.Profile(id);
            Directory.CreateDirectory(folder);
            MuseLink.Commit(id,new Quota{Provider="Muse",Label="週間枠",Remaining=42,Utc=DateTime.UtcNow,ResetUtc=DateTime.UtcNow.AddHours(2),Detail="Muse 公式 Web"});
            Check(MuseLink.Registered,"registered");
            MuseLink.Retire(id);
            Check(File.Exists(Path.Combine(root,"active.bin")) && Directory.Exists(folder),"keep active");
            var abandoned=MuseLink.Stage();
            File.Copy(Path.Combine(root,abandoned,"owner.bin"),Path.Combine(root,abandoned+".retired"));
            MuseLink.ResumeCleanup();
            Check(System.Threading.SpinWait.SpinUntil(()=>!File.Exists(Path.Combine(root,abandoned+".retired")),5000)
                && !Directory.Exists(Path.Combine(root,abandoned)) && Directory.Exists(folder),"restart cleanup");
            MuseLink.Detach();
            Check(!MuseLink.Registered && System.Threading.SpinWait.SpinUntil(()=>Directory.GetFileSystemEntries(root).Length==0,5000),"retired");
            Directory.Delete(root);
            Directory.Delete(temp);
        }
        static void Main(){
            ProfileLifecycle();
            const string home=MuseSite.Home;
            const string mime="text/x-component; charset=UTF-8";
            Check(MuseSite.Trusted(home,false) && MuseSite.HomePage(home+"?lang=ja"),"home");
            Check(MuseSite.Trusted("https://auth.meta.com/",true) && !MuseSite.Trusted("https://auth.meta.com/",false),"interactive only");
            foreach(string url in new[]{null,"file:///local","https://muse.ai.invalid/","https://muse.ai@invalid.local/","http://muse.ai/","https://user@muse.ai/","https://muse.ai:8080/","https://accounts.google.com.invalid/","javascript:void(0)"}){
                Check(!MuseSite.Trusted(url,true),"external");
            }
            Check(MuseSite.MeterResponse(home,home,"POST",200,mime),"expected");
            foreach(string url in new[]{"https://www.muse.ai/",home+"chat/42",home+"account","https://auth.meta.com/",null}){
                Check(!MuseSite.MeterResponse(home,url,"POST",200,mime),"wrong destination");
                Check(!MuseSite.MeterResponse(url,home,"POST",200,mime),"wrong source");
            }
            Check(!MuseSite.MeterResponse(home,home,"GET",200,mime),"method");
            Check(!MuseSite.MeterResponse(home,home,"POST",401,mime),"status");
            Check(!MuseSite.MeterResponse(home,home,"POST",200,"text/x-component-other"),"media type");
            Check(!MuseSite.MeterResponse(home,home,"POST",200,null),"no media type");
            Check(MuseSite.Small(new MemoryStream(new byte[MuseUsage.MaxBytes+1])).Result==null,"oversize");
            Check(MuseSite.Small(new MemoryStream(Encoding.UTF8.GetBytes("残り"))).Result=="残り","utf8");
            bool bad=false;
            try{MuseSite.Small(new MemoryStream(new byte[]{0xff})).GetAwaiter().GetResult();}catch(DecoderFallbackException){bad=true;}
            Check(bad,"malformed UTF8");
            var id=Guid.NewGuid().ToString("N");
            Check(MuseLink.Valid(id) && !MuseLink.Valid("../"+id) && !MuseLink.Valid(id+"\n") && !MuseLink.Valid(null),"profile names");
            var now=DateTime.UtcNow;
            var q=new Quota{Provider="Muse",Label="週間枠",Utc=now,ResetUtc=now.AddMinutes(10),Remaining=76,MuseTokens="2B",Detail="Muse 公式 Web"};
            var values=new List<Quota>{q};
            var last=AutoQuota.Source.MusePrevious(values,Allowance.Unavailable,now.AddMinutes(1));
            Check(last.Count==1 && last[0].Utc==now && last[0].ResetUtc==q.ResetUtc && last[0].Detail=="前回 "+q.Detail,"cached provenance");
            Check(AutoQuota.Source.MusePrevious(last,Allowance.Unavailable,now.AddMinutes(2))[0].Detail==last[0].Detail,"one prefix");
            Check(AutoQuota.Source.MusePrevious(values,Allowance.Login,now).Count==0,"login drops old data");
            Check(AutoQuota.Source.MusePrevious(last,Allowance.Unavailable,q.ResetUtc).Count==0,"rollover");
            q.ResetUtc=now.AddDays(2);
            Check(AutoQuota.Source.MusePrevious(values,Allowance.Unavailable,now.AddMinutes(30)).Count==0,"cache expiry");
            Console.WriteLine("Muse web checks: "+checks);
        }
    }
}
