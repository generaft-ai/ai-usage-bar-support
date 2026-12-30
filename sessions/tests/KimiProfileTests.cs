using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UsageSessions
{
    // No process, login, network, or access to the user's Kimi data.
    internal static class KimiProfileTests
    {
        static int checks;
        static void Check(bool ok,string name){
            if(!ok)throw new Exception(name);
            checks++;
        }
        public static void Main(){
            const string url="Opening browser for Kimi device login: ";
            const string code="If the browser did not open, paste the URL above and enter code: ";
            const string target="https://auth.kimi.ai/device?user_code=TEST-ONLY";
            Check(KimiProfile.VerificationLink(url+target)==target,"device link");
            Check(KimiProfile.VerificationLink(url+"https://www.kimi.ai/code/authorize?code=TEST")!="","site link");
            foreach(string bad in new[]{"http://kimi.ai/device","https://kimi.ai.invalid/device","https://kimi.ai@invalid.test/",
                "https://auth.kimi.ai:81/device","https://auth.kimi.ai/%0A","file:///bad","https://kimi.ai/a b",
                "https://unrelated.kimi.ai/device","https://kimi.ai/\\invalid","https://kimi.ai/a\n","https://kimi.ai/"+new string('a',2100)})
                Check(KimiProfile.VerificationLink(url+bad)=="","reject non-official or malformed URL");
            Check(KimiProfile.VerificationLink(target)=="" && KimiProfile.VerificationLink("message "+url+target)=="","exact CLI context");
            Check(KimiProfile.VerificationCode(code+"ABCD-0123")=="ABCD-0123","device code");
            foreach(string bad in new[]{"AB","ABC 123","x\nyz0","ABCD@","https://kimi.ai/","",new string('a',64)})
                Check(KimiProfile.VerificationCode(code+bad)=="","reject invalid code");
            var inherited=new Dictionary<string,string>{
                {"KIMI_CODE_HOME","bad"},{"KIMI_CODE_TRUST_WORKSPACE","bad"},{"KIMI_CODE_OAUTH_HOST","bad"},
                {"Kimi_Api_Key","bad"},{"MOONSHOT_API_KEY","bad"},{"NODE_OPTIONS","bad"},{"USERPROFILE","bad"},
                {"OPENAI_API_KEY","bad"},{"SystemRoot","windows"}
            };
            var folder=Path.Combine(Environment.CurrentDirectory,"synthetic-kimi-profile-"+Guid.NewGuid().ToString("N"));
            try{
                var homes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for(int i=2;i<=10;i++){
                    string home=Path.Combine(folder,i.ToString("00"));
                    var login=KimiProfile.EnvironmentFor(inherited,home,false);
                    var usage=KimiProfile.EnvironmentFor(inherited,home,true);
                    Check(login["KIMI_CODE_HOME"]==Path.Combine(home,".kimi-code") &&
                        usage["KIMI_CODE_HOME"]==login["KIMI_CODE_HOME"] && homes.Add(login["KIMI_CODE_HOME"]),"isolated CLI roots");
                    Check(!login.ContainsKey("KIMI_CODE_TRUST_WORKSPACE") && usage["KIMI_CODE_TRUST_WORKSPACE"]=="1","usage-only trust");
                    Check(!login.ContainsValue("bad") && !usage.ContainsValue("bad") && usage["SystemRoot"]=="windows" &&
                        usage["KIMI_DISABLE_TELEMETRY"]=="1" && usage["KIMI_CODE_NO_AUTO_UPDATE"]=="1","do not inherit provider settings");
                    string root=login["KIMI_CODE_HOME"],credentials=Path.Combine(root,"credentials");
                    Check(!KimiProfile.HasProfile(home),"no fallback to another row");
                    Directory.CreateDirectory(credentials);
                    File.WriteAllText(Path.Combine(root,"config.toml"),"telemetry = false");
                    File.WriteAllText(Path.Combine(credentials,"unrelated.json"),"{}");
                    Check(!KimiProfile.HasProfile(home),"unrelated file");
                    File.WriteAllText(Path.Combine(credentials,"kimi-code.json"),"{}");
                    Check(KimiProfile.HasProfile(home),"profile storage metadata");
                }
                Check(inherited["KIMI_CODE_HOME"]=="bad","unmodified parent");
            }finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
            Check(KimiProfile.Blocked("Not logged in")!="" && KimiProfile.Blocked("信任并继续")!="" &&
                KimiProfile.Blocked("No usage data available")!="","closed gates");
            Check(KimiProfile.Blocked("Plan usage")=="" && Kimi.Parse("Plan usage\n5h limit ███ 100% used\nWeekly limit ░░ 0% used")
                .Select(q=>q.Remaining).SequenceEqual(new double[]{0,100}),"zero and full quotas");
            Console.WriteLine("Kimi personal profiles: "+checks+" offline checks passed.");
        }
    }
}
