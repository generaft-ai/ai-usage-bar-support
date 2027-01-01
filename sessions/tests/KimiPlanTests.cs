using System;
using System.Globalization;
using System.Threading;

namespace UsageSessions
{
    internal static class KimiPlanTests
    {
        static int count;
        static void Check(bool pass,string message)
        {
            if (!pass) throw new Exception("Kimi plan: "+message);
            count++;
        }
        public static void Main()
        {
            var current=Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture=new CultureInfo("fr-FR");
                Run();
                Console.WriteLine("Kimi plan: "+count+" checks passed");
            }
            finally { Thread.CurrentThread.CurrentCulture=current; }
        }
        static void Run()
        {
            ProfileChanges();
            ParseScreens();
        }
        static void ProfileChanges()
        {
            string identity="first";
            int reads=0,lookups=0;
            Func<Kimi.Reading> usage=()=>{
                reads++;
                var r=new Kimi.Reading{Status="ok",Dollars=reads};
                r.Items.Add(new Quota{Provider="Kimi",Remaining=reads});
                if(reads==1)identity="refreshed";
                return r;
            };
            var fresh=Kimi.ReadStable(()=>identity,usage,()=>{lookups++;return "Ultra";});
            Check(reads==2 && lookups==1 && fresh.Stamp=="refreshed" && fresh.Items[0].Remaining==2 &&
                fresh.Dollars==2 && fresh.Items[0].LocalPlan=="Ultra","re-read both after rotation during usage");
            var switched=Kimi.ReadStable(()=>identity,usage,()=>{
                if(identity=="refreshed"){identity="second";return "Ultra";}
                return "Plus";
            });
            Check(switched.Stamp=="second" && switched.Plan=="Plus" && switched.Items[0].LocalPlan=="Plus" &&
                switched.Items[0].Remaining==4 && switched.Dollars==4,"never join different logins");
            var moving=Kimi.ReadStable(()=>identity,usage,()=>{identity+="x";return "Ultra";});
            Check(reads==6 && moving.Items.Count==0 && moving.Status==Kimi.ProfileChanged &&
                moving.Plan=="" && !moving.Dollars.HasValue,"bounded retry on repeated changes");
            var ambiguous=Kimi.ReadStable(()=>null,usage,()=>{throw new Exception();});
            Check(ambiguous.Items.Count==1 && ambiguous.Stamp==null && ambiguous.Plan=="" &&
                !ambiguous.Dollars.HasValue,"no profile inference");
            int tries=0;
            var late=Kimi.ReadStable(()=>identity,usage,()=>++tries==1?"":"Ultra");
            Check(tries==2 && late.Plan=="Ultra" && late.Items[0].LocalPlan=="Ultra" &&
                late.Dollars==8 && reads==8,"retry membership before publishing a partial observation");
            tries=0;
            var partial=Kimi.ReadStable(()=>identity,usage,()=>{tries++;return "";});
            Check(tries==2 && partial.Items.Count==1 && partial.Plan=="" && partial.Items[0].LocalPlan=="",
                "preserve verified meters with bounded retries");
            var rebound=Kimi.ReadStable(()=>identity,usage,()=>{
                if(identity=="third")return "Plus";
                identity="third";return "";
            });
            Check(rebound.Plan=="Plus" && rebound.Items[0].Remaining==11 && rebound.Dollars==11,
                "read new usage if login changes during an empty membership response");
            var direct=Kimi.ReadStable(()=>identity,()=>{var r=usage();r.Plan="Max";return r;},()=>{throw new Exception();});
            Check(direct.Items[0].LocalPlan=="Max","status already contains a plan");
        }
        static void ParseScreens()
        {
            const string menu="│ > /status   │\n→ /status   Show current session and runtime status";
            Check(Kimi.StatusMenu(menu),"guarded status command");
            Check(Kimi.StatusMenu(menu.Replace("→ /status","│   → status").Replace("Show current session and runtime status","查看当前会话和运行状态")),"Chinese command");
            foreach (var bad in new[]{menu.Replace("> /status","> /status extra"),menu.Replace("runtime status","runtime"),
                menu.Replace("→ /status","  /status"),menu+"\nNot logged in",menu+"\nTrust and continue",
                menu.Replace("→ /status","→ /account"),menu.Replace("/status","/usage")})
                Check(!Kimi.StatusMenu(bad),"no submission");

            const string status="│ Model        K3.1 Pro │\n│ Workspace    example │\n│ Plan         Kimi pLuS │\n"+
                "│ Permissions  Ask │\n│ Plan mode    off │\n│ Session      sample │";
            Check(KimiPlan.Parse(status)=="Plus","English membership");
            const string profile="{\"code\":0,\"data\":{\"kind\":\"ok\",\"userInfo\":{\"userLevelName\":\"Kimi ULTRA\",\"nickname\":\"Private\"}}}";
            Check(KimiMembership.Parse(profile)=="Ultra","individual Kimi membership");
            foreach(var invalid in new[]{profile.Replace("ULTRA","Unexpected"),profile.Replace("ok","error"),
                profile.Replace(":0",":1"),profile.Replace("userLevelName","nickname"),profile.Replace("Kimi ULTRA","Ultra $19"),
                profile.Replace("Kimi ULTRA","Ultra@example.test"),null,"{}",new string(' ',33000)+profile})
                Check(KimiMembership.Parse(invalid)=="","do not expose profile data");
            Check(KimiMembership.LocalOrigin("http://127.0.0.1:58401"),"local ephemeral port");
            foreach(string host in new[]{"http://localhost:58401","http://127.0.0.1:80","http://127.0.0.1:65536",
                "http://127.0.0.1:58401@other.test","http://127.0.0.1:58401/","http://0.0.0.0:58401",null})
                Check(!KimiMembership.LocalOrigin(host),"only literal loopback origin");
            const string chinese="工作空间      example\n套餐          Andante\n权限          ask\n计划模式      关闭";
            Check(KimiPlan.Parse(chinese)=="Andante","Chinese membership");
            foreach (var label in new[]{"Go","Plus","Pro","Max","Ultra","Allegretto","Allegro","Moderato"})
                Check(KimiPlan.Parse(status.Replace("Kimi pLuS",label))==label,"current and legacy labels");
            foreach (var bad in new[]{null,"",status.Replace("Kimi pLuS","Unknown"),status.Replace("Kimi pLuS","K3.1 Pro"),
                status.Replace("Kimi pLuS","Pro $45"),status.Replace("Kimi pLuS","Pro sample@example.test"),
                status.Replace("Workspace","Team"),status.Replace("Permissions","Other"),status.Replace("Plan mode","Mode"),
                status.Replace("Plan         Kimi pLuS","Plan mode    Pro"),"Model  K3.1 Pro\nPlan mode  on",
                status+"\n"+chinese,"Plan usage\n5h limit  █░░░░  25% used","Plan  Ultra",new string('a',17000)+status})
                Check(KimiPlan.Parse(bad)=="","never infer membership");
            const string usage="Plan usage\n5h limit  █░░░░  25% used\n│ Extra Usage   │\n│   ████░░░░░   │\n"+
                "│   Used this month  $   3.50 │\n│   Monthly limit    $  12.00 │\n│   Balance          $  45.67 │";
            Check(KimiPlan.ExtraUsd(usage)==3.50m,"USD monthly usage alone");
            Check(KimiPlan.ExtraUsd(usage.Replace("3.50","0.00"))==0m,"explicit zero");
            Check(KimiPlan.ExtraUsd("加油包\n本月已用    $1.25\n每月上限    不限\n余额        $7.20")==1.25m,"Chinese unlimited");
            foreach (string bad in new[]{null,"",usage.Replace("Extra Usage","Plan usage"),usage.Replace("$","¥"),
                usage.Replace("$  45.67","¥  45.67"),usage.Replace("$  12.00","£ 12.00"),usage.Replace("3.50","3.5"),
                usage.Replace("3.50","3,50"),usage.Replace("3.50","-3.50"),usage.Replace("3.50","3.50 USD"),
                usage.Replace("3.50","3.50%"),usage.Replace("3.50","10000000000.00"),usage.Replace("3.50","Unknown"),
                usage.Replace("Used this month","Monthly limit"),usage.Replace("Balance","Monthly limit"),
                usage+"\n"+usage,usage+"\nUsed this month  $1.00","Monthly limit   $3.35\nBalance   $3.35"})
                Check(!KimiPlan.ExtraUsd(bad).HasValue,"no estimate from price, balance or limit");
            var screen=new QuotaScreen();
            screen.Feed("\x1b[1m"+status.Replace("\n","\r\n")+"\x1b[0m\r\n"+usage.Replace("\n","\r\n"));
            Check(KimiPlan.Parse(screen.Text)=="Plus" && KimiPlan.ExtraUsd(screen.Text)==3.50m &&
                Kimi.Parse(screen.Text).Count==1,"terminal fixture");
        }
    }
}
