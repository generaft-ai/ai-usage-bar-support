using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
namespace UsageSessions
{
    internal static class FeedTests
    {
        static void Check(bool value,string what){if(!value)throw new Exception(what);}
        static void Main()
        {
            var now=DateTime.UtcNow;
            var rows=new List<Row>();var quotas=new List<Quota>();
            string sample="{\"provider\":\"Example\",\"sessions\":[{\"id\":\"manual\",\"title\":\"sample\",\"state\":\"作業中\"}],\"quotas\":[{\"label\":\"daily\",\"remaining\":0}]}";
            Feeds.Read(sample,now,rows,quotas,"JSON");
            Check(quotas.Count==1 && quotas[0].Remaining==0 && rows[0].State=="作業中","0 percent is valid");
            Feeds.Read(sample,now.AddHours(-1),rows,quotas,"手動入力");
            Check(quotas.Count==1 && rows[1].State=="不明","expired");
            Check(rows[0].Key!=rows[1].Key,"manual and incoming are distinct");
            var mutable=new Row { Provider="test", Id="a" };
            string original=mutable.Key;
            Check(original=="test\na" && Object.ReferenceEquals(original,mutable.Key),"reuse stable identity");
            mutable.Id="b";
            Check(mutable.Key=="test\nb","new id invalidates identity");
            mutable.Provider="other";
            Check(mutable.Key=="other\nb","new provider invalidates identity");
            foreach(string bad in new[]{"-1","101","null","\"5\""})
            {
                try { Feeds.Read(sample.Replace(":0}",":"+bad+"}"),now,rows,quotas,"JSON");throw new Exception("invalid accepted"); }
                catch (FormatException) {}
            }
            Check(rows.Count==2,"invalid snapshot ignored as a unit");
            Feeds.Read(sample.Replace(":0}",":55.5,\"resetAt\":\"2000-01-01T00:00:00Z\"}"),now,rows,quotas,"JSON");
            Check(quotas.Count==1,"past reset");
            Feeds.Read(sample.Replace(":0}",":55.5,\"resetAt\":\""+now.AddHours(1).ToString("o")+"\"}"),now,rows,quotas,"JSON");
            Check(quotas.Count==2 && quotas.Last().Remaining==55.5,"future reset");
            var snapshot=new Snapshot();
            Check(snapshot.QuotaProviders.SequenceEqual(Feeds.Sources.Concat(new[]{"Muse"})) &&
                !snapshot.Providers.Contains("Muse") && !Feeds.Sources.Contains("Muse"),"Muse is local usage only");
            snapshot.Providers.AddRange(new[]{"Muse","Example"});
            Check(snapshot.QuotaProviders.Count(x=>x=="Muse")==1 && snapshot.QuotaProviders.Last()=="Example","custom feed names");
            var muse=new Quota{Provider="Muse",Label="週間枠",Remaining=65,Utc=now,ResetUtc=now.AddHours(5)};
            Check(muse.LocalMeter && muse.Info.Contains("65%") && muse.Info.Contains(muse.ResetUtc.ToLocalTime().ToString("M/d HH:mm")+" リセット予定"),"Muse usage and local reset");
            Check(!muse.Fresh(muse.ResetUtc) && !(new Quota{Provider="Muse",Detail="JSON"}).LocalMeter,"Muse expiry and independent feeds");
            var localDate=new DateTime(2027,1,7);
            var end=DateTime.SpecifyKind(localDate.AddDays(1),DateTimeKind.Local).ToUniversalTime();
            var dated=new Quota{Provider="Muse",MuseTokens="29億",MuseResetDate=localDate,Utc=end.AddMinutes(-5)};
            Check(dated.ResetUtc==DateTime.MinValue && dated.Fresh(end.AddSeconds(-1)) && !dated.Fresh(end),"date-only Muse reset expires after local day");
            Console.WriteLine("Feed fixtures passed");
        }
    }
}
