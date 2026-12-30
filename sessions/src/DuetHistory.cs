using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // One protected, local observation. Time is the last sighting of the display,
    // not a claim about when the account was refreshed on the server.
    internal static class DuetHistory
    {
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static string Location {get{return Path.Combine(Feeds.Root,"duet-last.bin");}}
        internal static DateTime ResetAt(string label,DateTime seen){
            var m=Regex.Match(label??"", @"\A([日月火水木金土])曜 ([01]?\d|2[0-3]):([0-5]\d)\z");
            if(!m.Success)return DateTime.MinValue;
            var t=seen.ToLocalTime();
            int days=("日月火水木金土".IndexOf(m.Groups[1].Value,StringComparison.Ordinal)-(int)t.DayOfWeek+7)%7;
            var next=t.Date.AddDays(days).AddHours(int.Parse(m.Groups[2].Value,Inv)).AddMinutes(int.Parse(m.Groups[3].Value,Inv));
            if(next.AddMinutes(1)<=t)next=next.AddDays(7);
            return next.ToUniversalTime();
        }
        internal static bool Available(DuetCredits d,DateTime now){
            return d!=null && d.Seen<=now && d.Seen>now.AddHours(-12) &&
                d.Limit>0 && d.Limit<=999999999 && d.Used>=0 && d.Used<=d.Limit &&
                ResetAt(d.Reset,d.Seen)>now &&
                ((d.DayLimit>0 && d.DayLimit<=999999999 && d.DayUsed>=0 && d.DayUsed<=d.DayLimit &&
                  ResetAt(d.DayReset,d.Seen)>now) ||
                 (d.WebProfile && !d.Desktop && d.DayLimit==0 && d.DayUsed==0 && String.IsNullOrEmpty(d.DayReset)));
        }
        internal static bool Same(DuetCredits a,DuetCredits b){
            return a!=null && b!=null && a.Desktop==b.Desktop && a.Reset==b.Reset && a.DayReset==b.DayReset &&
                a.Used==b.Used && a.DayUsed==b.DayUsed && a.Limit==b.Limit && a.DayLimit==b.DayLimit;
        }
        internal static byte[] Encode(DuetCredits d){
            if(!Available(d,d.Seen))throw new FormatException();
            return Desk.Seal(String.Format(Inv,"Duet1\n{0}\n{1}\n{2}\n{3}\n{4}\n{5}\n{6}\n{7}",
                d.Seen.Ticks,d.WebProfile?"P":d.Desktop?"D":"W",d.Reset,d.Used,d.Limit,d.DayReset,d.DayUsed,d.DayLimit));
        }
        internal static DuetCredits Decode(byte[] bytes,DateTime now,bool profile=false){
            try{
                if(bytes==null || bytes.Length>4096)return null;
                var p=Desk.Unseal(bytes).Split('\n');
                if(p.Length!=9 || p[0]!="Duet1" || (profile?p[2]!="P":(p[2]!="W" && p[2]!="D")))return null;
                var d=new DuetCredits{Seen=new DateTime(long.Parse(p[1],Inv),DateTimeKind.Utc),
                    Desktop=p[2]=="D",WebProfile=profile,Reset=p[3],Used=decimal.Parse(p[4],Inv),Limit=decimal.Parse(p[5],Inv),
                    DayReset=p[6],DayUsed=decimal.Parse(p[7],Inv),DayLimit=decimal.Parse(p[8],Inv),Previous=true};
                return Available(d,now)?d:null;
            }catch{return null;}
        }
        internal static void Forget(){
            try{
                if(File.Exists(Location) && ((File.GetAttributes(Feeds.Root)|File.GetAttributes(Location))&FileAttributes.ReparsePoint)==0)
                    File.Delete(Location);
            }catch{}
        }
        internal static DuetCredits Load(){
            try{
                var f=new FileInfo(Location);
                if(!f.Exists || f.Length>4096 || ((f.Attributes|File.GetAttributes(Feeds.Root))&FileAttributes.ReparsePoint)!=0)return null;
                var d=Decode(File.ReadAllBytes(f.FullName),DateTime.UtcNow);
                if(d==null)Forget();
                return d;
            }catch{return null;}
        }
        internal static void Save(DuetCredits d){
            try{Desk.Write(Location,Encode(d));}catch{}
        }
    }
}
