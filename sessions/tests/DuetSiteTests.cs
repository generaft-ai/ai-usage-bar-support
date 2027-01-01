using System;

namespace UsageSessions
{
    internal static class DuetSiteTests
    {
        static int count;
        static void Check(bool ok){
            if(!ok)throw new Exception("Duet browser boundary "+count);
            count++;
        }
        static void Main(){
            Check(DuetSite.Trusted(DuetSite.Usage,false));
            Check(DuetSite.Trusted(DuetSite.Account,true));
            Check(DuetSite.Trusted("https://accounts.google.com/",true));
            Check(!DuetSite.Trusted("https://accounts.google.com/",false));
            foreach(var site in new[]{null,"","not a URL","http://claude.ai/settings/usage","https://claude.ai.invalid/",
                "https://user@claude.ai/","https://claude.ai@invalid.example/","file:///d:/test","https://claude.ai:444/",
                "javascript:void(0)","https://sub.claude.ai/","https://accounts.google.com.invalid/","https://127.0.0.1/"}){
                Check(!DuetSite.Trusted(site,false));Check(!DuetSite.Trusted(site,true));
            }
            Check(DuetSite.NeedsLogin("https://claude.ai/login?returnTo=somewhere"));
            Check(!DuetSite.NeedsLogin(DuetSite.Usage));
            foreach(var page in new[]{DuetSite.Usage, DuetSite.Usage+"/", DuetSite.Usage+"?", "https://claude.ai/new#settings/usage"}){
                Check(DuetSite.UsageAddress(page));
                Check(!DuetSite.WaitingForLogin(true,true,page));
                Check(DuetSite.WaitingForLogin(true,false,page));
            }
            foreach(var other in new[]{"https://claude.ai/settings/usage?next=login","https://claude.ai/new#settings/account",
                "https://claude.ai.invalid/settings/usage","https://claude.ai/settings/usage#anything",null}){
                Check(!DuetSite.UsageAddress(other));
                Check(DuetSite.WaitingForLogin(true,true,other));
            }
            Check(DuetSite.WaitingForLogin(false,true,"https://claude.ai/login"));
            Check(DuetSite.AccountAddress(DuetSite.StartPage));
            Check(DuetSite.AccountAddress(DuetSite.Account));
            Check(DuetSite.AccountAddress(DuetSite.StartPage+"#settings/account"));
            foreach(var other in new[]{null,DuetSite.StartPage+"?redirect=x",DuetSite.Usage,
                "https://claude.ai/chat/test","https://claude.ai/login","https://claude.ai.invalid/new"}){
                Check(!DuetSite.AccountAddress(other));
            }
            const string a="one@example.test", b="two@example.test";
            Check(DuetPage.Matches(a+"\norg",a,a));
            Check(!DuetPage.Matches(a+"\norg",a,b));
            Check(!DuetPage.Matches(a+"\norg",a,""));
            Check(!DuetPage.Matches(a+"\norg","",b));
            Check(!DuetPage.Matches("",b,a));
            Check(DuetPage.Matches("",a,a));
            var link=new DuetLink{Cli=DuetStore.Hash(a+"\norg"),Principal=DuetStore.Hash(a)};
            bool web;
            Check(DuetOwner.MayRead(link,a+"\norg",out web) && web);
            Check(DuetOwner.MayRead(new DuetLink{Cli="",Principal=link.Principal},"",out web) && web);
            Check(!DuetOwner.MayRead(link,b+"\norg",out web) && !web);
            Check(!DuetOwner.MayRead(link,a+"\nchanged",out web) && !web);
            Check(DuetOwner.MayRead(link,"",out web) && web);
            Check(DuetOwner.SameWeb(link.Principal,a));
            Check(!DuetOwner.SameWeb(link.Principal,b));
            Check(!DuetOwner.SameWeb(link.Principal,""));
            Check(!DuetOwner.SameWeb("",a));
            link.Principal="";
            Check(!DuetOwner.MayRead(link,"",out web));
            link.Cli="";
            Check(DuetOwner.MayRead(link,"",out web) && !web);
            string tomorrow="日月火水木金土"[(int)DateTime.Now.AddDays(1).DayOfWeek]+"曜 9:00";
            var now=DateTime.UtcNow;
            var d=new DuetCredits{WebProfile=true,Seen=now.AddMinutes(-6),Used=0,Limit=160,Reset=tomorrow,DayReset=""};
            Check(d.Visible(now));Check(!d.Visible(now.AddMinutes(5)));Check(d.LastSeen().Visible(now.AddMinutes(5)));
            var data=DuetHistory.Encode(d);
            Check(DuetHistory.Decode(data,now)==null);
            var last=DuetHistory.Decode(data,now,true);
            Check(last!=null && last.WebProfile && last.Previous && last.DayLimit==0 && last.Limit==160);
            d.WebProfile=false;Check(!DuetHistory.Available(d,now));
            d.WebProfile=true;d.DayUsed=3;Check(!DuetHistory.Available(d,now));
            Console.WriteLine("Duet website and last observation checks passed: "+count);
        }
    }
}
