using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UsageSessions
{
    // A child process, never a listening service. The caller supplies only an
    // owner fingerprint, conversation UUID, response time and verification flag.
    // It cannot use this interface to make requests or read the account key.
    internal static class SakanaReceipt
    {
        static readonly Regex Pattern=new Regex(@"\AAUB1 ([A-F0-9]{64}) ([a-f0-9]{32}) ([0-9]{10}) ([01])\n\z");
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        internal static bool Accept(string line,string key,DateTime now)
        {
            if(!SakanaLink.Valid(key) || line==null || line.Length>128)return false;
            var m=Pattern.Match(line);
            if(!m.Success || m.Groups[1].Value!=SakanaApiLog.Identity(key))return false;
            Guid id=Guid.ParseExact(m.Groups[2].Value,"N");
            var time=Epoch.AddSeconds(long.Parse(m.Groups[3].Value,CultureInfo.InvariantCulture));
            if(id==Guid.Empty || time>now.AddMinutes(2) || time<now.AddMinutes(-15))return false;
            SakanaApiLog.Save(m.Groups[1].Value,id,time,m.Groups[4].Value=="1",true);
            return true;
        }
        static string Read(){
            using(var input=Console.OpenStandardInput()){
                var buffer=new byte[129];int pos=0,n;
                while(pos<buffer.Length && (n=input.Read(buffer,pos,buffer.Length-pos))>0)pos+=n;
                return Encoding.ASCII.GetString(buffer,0,pos);
            }
        }
        internal static int Run(){
            try{
                var read=Task.Run((Func<string>)Read);
                if(!read.Wait(4000) || !Pattern.IsMatch(read.Result))return 2;
                return Accept(read.Result,SakanaLink.Active01(),DateTime.UtcNow)?0:3;
            }catch{return 4;}
        }
    }
}
