using System;

namespace UsageSessions
{
    internal class MuseTests
    {
        static int checks;
        static readonly DateTime Now=new DateTime(2026,12,31,12,0,0,DateTimeKind.Local).ToUniversalTime();
        static void Check(bool value,string why){
            if(!value)throw new Exception(why);
            checks++;
        }
        static Quota Card(string value,string reset="1週間の上限は1月5日にリセットされます"){
            return Muse.Parse(new[]{"利用状況","マキシマムプラン",reset,value},Now);
        }
        static void Main(){
            Check(Muse.Settings(new[]{"設定","一般"}) && Muse.Settings(new[]{"Settings"}),"heading");
            Check(!Muse.Settings(new[]{"チャット"}) && !Muse.Settings(new[]{"設定を開いてください"}),"ignore conversations");
            var jp=Card("０％使用済み（残り２９億トークン）","1週問の上限は1月5日にリセットされます");
            Check(jp!=null && jp.Provider=="Muse" && jp.Remaining==100 && jp.MuseTokens=="29億","JP tokens");
            Check(jp.Utc==Now && jp.MuseResetDate==new DateTime(2027,1,5) && jp.ResetUtc==DateTime.MinValue,"local day only");
            var ja=Card("2 4 % 使用済み ( 残り 3,200 万 トークン )");
            Check(ja.Remaining==76 && ja.MuseTokens=="3,200万","OCR spacing");
            var en=Muse.Parse(new[]{"Usage","Free plan","Weekly limit resets on Jan 2","72.5% used (3.2M tokens left)"},Now);
            Check(en!=null && en.MuseTokens=="3.2M" && en.Remaining==27.5 && en.MuseResetDate.Day==2,"EN weekly");
            Check(jp.LocalPlan=="Maximum" && en.LocalPlan=="Free","OCR plan names");
            var power=Muse.Parse(new[]{"利用状況","パワー プラン ０％使用済み（残り２９億トークン）","毎週1月5日にリセット"},Now);
            Check(power.LocalPlan=="Power" && !Muse.Agree(jp,power),"inline plan and agreement across reads");
            var ambiguous=Card("無料プラン 10%使用済み");
            Check(ambiguous.Remaining==90 && ambiguous.LocalPlan=="","conflicting OCR labels");
            Check(Card("100%使用済み").Remaining==0,"empty");
            Check(Card("1%使用済み","1週間の上限は12月31日にリセットされます").MuseResetDate.Month==12,"same day");
            Check(Card("10%使用済み","1週間の上限は1月7日にリセットされます")!=null,"seven days");
            Check(Card("10%使用済み","1週間の上限は1月8日にリセットされます")==null,"more than one week");
            foreach(string input in new[]{"-1%使用済み","101%使用済み","100.1%使用済み","1OO%使用済み","残り50%","18%","使用済み(残り29億トークン)","0%使用済み(残り-200トークン)","00%使用済み","残り29億トークン","50%使用済み(残り1,2トークン)","25%使用済み 50%使用済み","25%使用済み(残り1億トークン)foo",null})Check(Card(input)==null,"invalid usage");
            foreach(string input in new[]{"1週間の上限は12月30日にリセットされます","1週間の上限は1月32日にリセットされます","1月5日","今週の予定","1週間の上限は1月5日にリセットされますか",null})Check(Card("55%使用済み",input)==null,"invalid date");
            Check(Muse.Parse(new[]{"利用状況","無料プラン","1週間の上限は1月1日にリセットされます","50%使用済み","33%使用済み"},Now)==null,"ambiguous percent");
            Check(Muse.Parse(new[]{"利用状況","80%使用済み","1週間の上限は1月1日にリセットされます"},Now)==null,"plan missing");
            Check(Muse.Parse(new[]{"無料プラン","80%使用済み","1週間の上限は1月1日にリセットされます"},Now)==null,"heading missing");
            Check(!Muse.Agree(jp,null) && !Muse.Agree(jp,ja) && !Muse.Agree(jp,Card("0%使用済み")),"different reads");
            Check(Muse.Agree(jp,Card("0%使用済み(残り29億トークン)")),"consensus");
            Console.WriteLine("Muse weekly meter: "+checks+" offline checks passed.");
        }
    }
}
