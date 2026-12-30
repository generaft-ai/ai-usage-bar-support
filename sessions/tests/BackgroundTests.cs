using System;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace UsageSessions
{
    internal static class BackgroundTests
    {
        static void Check(bool good,string label){if(!good)throw new Exception(label);}
        static void Main(){
            Check(DuetDesktop.IsUsage("https://claude.ai/epitaxy/local_test#settings/usage"),"desktop case");
            foreach(var bad in new[]{null,"","about:blank","https://claude.ai/epitaxy/local_test",
                "https://other.example/claude.ai/#settings/usage","https://claude.ai.other.example/#settings/usage",
                "https://claude.ai@other.example/#settings/usage","https://claude.ai/?test=1#settings/usage",
                "https://claude.ai/#settings/billing","https://claude.ai/#settings/usage?test"})
                Check(!DuetDesktop.IsUsage(bad),"wrong app section");
            var t=new DateTime(2026,11,16,12,00,00,DateTimeKind.Local).ToUniversalTime();
            var sample=new DuetCredits{Desktop=true,Seen=t,Reset="水曜 6:00",DayReset="月曜 13:00",
                Limit=88m,Used=12.13m,DayLimit=18m,DayUsed=1.04m};
            var bytes=DuetHistory.Encode(sample);
            var restored=DuetHistory.Decode(bytes,t.AddMinutes(5));
            Check(restored!=null && restored.Previous && restored.Source=="前回" && restored.Desktop &&
                restored.Seen==t && DuetHistory.Same(sample,restored) && restored.Visible(t.AddMinutes(55)) &&
                !restored.Fresh(t.AddMinutes(55)) && !sample.Previous,"last seen only");
            Check(!restored.Visible(t.AddHours(1)) && DuetHistory.Decode(bytes,t.AddHours(1))==null &&
                DuetHistory.Decode(bytes,t.AddSeconds(-1))==null,"reset and clock rollback");
            sample.DayReset="火曜 11:00";
            Check(DuetHistory.Available(sample,t.AddHours(11)) && !DuetHistory.Available(sample,t.AddHours(12)),
                "max age");
            sample.Reset="月曜 12:20";
            Check(!DuetHistory.Available(sample,t.AddMinutes(20)),"week ends first");
            bytes[bytes.Length-1]^=1;
            Check(DuetHistory.Decode(bytes,t)==null && DuetHistory.Decode(new byte[4200],t)==null,"invalid history");
            string dummy=Guid.NewGuid().ToString("N");
            var sealedKey=SakanaLink.Protect(dummy);
            Check(!Encoding.UTF8.GetString(sealedKey).Contains(dummy) && SakanaLink.Open(sealedKey)==dummy,"protected key");
            Check(DuetHistory.Decode(sealedKey,t)==null,"wrong storage purpose");
            bool rejected=false;
            try{SakanaLink.Open(Desk.Seal("Sakana.Fugu\n"+dummy));}catch(FormatException){rejected=true;}
            Check(rejected && !SakanaLink.Valid(dummy+"\nHeader") && !SakanaLink.Valid("too short"),"dispatch isolation");
            string status;
            var now=DateTime.UtcNow;
            var q=SakanaUsage.Parse(@"{""weekly_usage"":{""usage_percent"":14},""window_usage"":{""usage_percent"":32}}",now,out status);
            var groups=TeamGrid.GroupMeters("Sakana",q,true);
            Check(groups.Count==1 && groups[0].Name=="プラン枠" && groups[0].Values.Count==2,"group API");
            Check(Continuity.Minimum(new Snapshot{Quotas=q},"Sakana",now)==null,"no dispatch from a different credential");
            Check(SakanaLink.Recent(q,now).Count==0,"no cross-account fallback");
            var screen=Sakana.Parse(new[]{"5時間: 23% 使用中","週間: 27% 使用中"},now);
            var snap=new Snapshot{Quotas=new List<Quota>(),SakanaLast=screen};
            Check(SakanaLink.Recent(snap.SakanaLast,now.AddMinutes(1)).Count==2 && snap.Quotas.Count==0 &&
                SakanaLink.Recent(screen,now.AddMinutes(30)).Count==0 && SakanaLink.Recent(screen,now.AddSeconds(-1)).Count==0,
                "screen last seen only");
            Console.WriteLine("Duet history, resets, desktop routes and independent Sakana keys passed.");
        }
    }
}
