using System;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    static class DuetCardTests
    {
        static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
        static string Data(params string[] fields){
            return new JavaScriptSerializer().Serialize(new {duet=fields});
        }
        static void Main(){
            var urls=Regex.Matches(DuetCard.Script,@"'https://[^']*\?[^']*'");
            Check(urls.Count==1 && urls[0].Value=="'https://claude.ai/settings/usage?'","only a bare usage query delimiter");
            var now=new DateTime(2026,12,28,12,0,0,DateTimeKind.Local).ToUniversalTime();
            const string week="6:15(木曜日)にリセット",day="13:20（月）にリセット";
            const string amount="$12.25 / $125 USD 使用済み", daily="$0 / $18 USD 使用済み";
            string pair=Data(week,amount,day,daily);
            var d=DuetCard.Parse(pair,now);
            Check(d!=null && d.Seen==now && !d.Previous && !d.Desktop && d.WebProfile && d.Reset=="木曜 6:15" &&
                d.DayReset=="月曜 13:20" && d.Used==12.25m && d.Limit==125 && d.DayUsed==0 && d.DayLimit==18,"JP fields");
            Check(!DuetHistory.Available(d,now.AddMinutes(80)),"daily reset drops the pair");
            const string clockOnly="8:07にリセットされます";
            var afterMidnight=new DateTime(2026,12,29,0,1,0,DateTimeKind.Local).ToUniversalTime();
            var nextMorning=new DateTime(2026,12,29,8,7,0,DateTimeKind.Local).ToUniversalTime();
            foreach(var observed in new[]{now,afterMidnight}){
                var clock=DuetCard.Parse(Data(week,amount,clockOnly,daily),observed);
                Check(clock!=null && clock.DayReset=="火曜 8:07" && clock.Reset=="木曜 6:15" &&
                    DuetHistory.ResetAt(clock.DayReset,observed)==nextMorning &&
                    !DuetHistory.Available(clock,nextMorning),"daily clock resolves consistently across midnight");
            }
            var atReset=DuetCard.Parse(Data(week,amount,"08：07にリセットされます",daily),nextMorning);
            Check(atReset!=null && DuetHistory.ResetAt(atReset.DayReset,nextMorning)==nextMorning.AddHours(24),
                "next occurrence may be exactly 24 hours away");
            Check(DuetCard.Parse(Data(clockOnly,amount,day,daily),now)==null &&
                DuetCard.Parse(Data(clockOnly,amount).Replace("duet","weeklyDuet"),now)==null,
                "never infer the weekly date");
            foreach(string bad in new[]{"8:07","8:07リセットされます","24:00にリセットされます","8:60にリセットされます",
                "8:7にリセットされます","残り8:07にリセットされます","8:07にリセットされますUTC"})
                Check(DuetCard.Parse(Data(week,amount,bad,daily),now)==null,"invalid daily clock or extra text");
            var siblings=Data("ResetsThu6:15am","$12.25 of $125 USD used","ResetsMon1:20pm","$0 / $18 USD used");
            var same=DuetCard.Parse(siblings,now);
            Check(same!=null && same.WebProfile && DuetHistory.Same(d,same),"sibling rows retain the same two balances");
            Check(DuetCard.Parse(Data(week,amount,day,"Extra usage "+daily),now)==null &&
                DuetCard.Parse(Data(week,amount,day,daily,day,daily),now)==null,"unrelated or duplicate daily row");
            string weekly=Data(week,amount).Replace("duet","weeklyDuet");
            d=DuetCard.Parse(weekly,now);
            Check(d!=null && d.WebProfile && d.Reset=="木曜 6:15" && d.Used==12.25m && d.Limit==125 &&
                d.DayLimit==0 && d.DayUsed==0 && d.DayReset=="","weekly-only card has no invented daily credit");
            d.WebProfile=false;
            Check(!DuetHistory.Available(d,now),"missing daily credit only allowed for dedicated profile");
            foreach(string bad in new[]{pair.Replace("duet","weeklyDuet"),weekly.Replace("使用済み","使用済み 24時間の上限"),
                weekly.Replace("$125","$0"),weekly.Replace(week,""),Data(week,amount,day).Replace("duet","weeklyDuet")})
                Check(DuetCard.Parse(bad,now)==null,"weekly-only schema is distinct from an incomplete pair");
            d=DuetCard.Parse(Data("ResetsThu,at12:15pm","$ 12.90 of $ 1,000 USD used","Resetsat12am(Tuesday)","$5/$5 spent"),now);
            Check(d!=null && d.Reset=="木曜 12:15" && d.DayReset=="火曜 0:00" && d.Limit==1000 && d.DayUsed==5,"EN noon/midnight");
            d=DuetCard.Parse(Data("ResetsFriday10am",amount,"Resetsat1:05pmonMon",daily),now);
            Check(d!=null && d.Reset=="金曜 10:00" && d.DayReset=="月曜 13:05","abbreviations, omitted minutes");
            d=DuetCard.Parse(Data("ResetsJanuary1,2027at3:15pm",amount,"12月29日（火）8:15にリセット",daily),now);
            Check(d!=null && d.Reset=="金曜 15:15" && d.DayReset=="火曜 8:15","dated resets across year boundary");
            d=DuetCard.Parse(Data("1月1日3:15にリセット",amount,"ResetsDec29,8:15AM",daily),now);
            Check(d!=null && d.Reset=="金曜 3:15" && d.DayReset=="火曜 8:15","year inferred");
            Check(DuetCard.Parse(pair.Replace("/","\\/").Replace("木",@"\u6728"),now)!=null,"JSON escapes");
            foreach(string bad in new[]{null,"","null","[]","{}",new string('x',1025),Data(week,amount),Data(day,daily,week,amount,"extra"),
                new JavaScriptSerializer().Serialize(pair),pair.Replace("duet","other"),pair.Replace("\"duet\":","\"duet\":[],\"duet\":"),
                pair.Replace("\"","'"),pair.Replace("]","],\"extra\":0"),pair.Replace("]","],"),pair.Replace("0 /","0\n /"),pair+"{}"})
                Check(DuetCard.Parse(bad,now)==null,"invalid envelope");
            foreach(string bad in new[]{null,"","$12 used","$0/$0 used","$14.03/$14 USD used","$1.005/$17 used",
                "$0 / $1,23 used","$1/$2 CAD used","$0/$4 remaining","$12 / $33 USD 残り","$3 / $12 USD used extra",
                "$-1/$2 used","$1/$1,000,000,000 used","$0/$00 USD used","$1 / $2 used $3 / $4 used"})
                Check(DuetCard.Parse(Data(week,bad,day,daily),now)==null && DuetCard.Parse(Data(week,amount,day,bad),now)==null,"unsafe amount");
            foreach(string bad in new[]{null,"","6:15(木曜日)","25:00(木)にリセット","6:60(木)にリセット","Resetsin2hours",
                "ResetsWed13:15pm","Resetsat12:20am(Thu","ResetsTue3","ResetsTue1:60am","ResetsTue0am",
                "2026年12月29日(水)8:15にリセット","ResetsJanuary12,2027at3:15pm","2026年12月28日9:15にリセット",
                "12月32日4:15にリセット","2026年0月0日(木)5:15にリセット","ResetsSunat12pmUTC"})
                Check(DuetCard.Parse(Data(week,amount,bad,daily),now)==null,"invalid or ambiguous reset");
            Console.WriteLine("Duet web card amounts, reset dates and strict JSON passed.");
        }
    }
}
