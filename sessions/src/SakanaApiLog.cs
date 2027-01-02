using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // Successful replies only. Never persist an API credential, prompt, output,
    // model response identifier or a text-derived identifier in this journal.
    internal static class SakanaApiLog
    {
        internal const string Prefix="api01:",Check="api01:test:",External="api01:external:",ExternalCheck="api01:test:external:";
        const string Type="Sessions.Sakana01.conversations.v1";
        const int Limit=4*1024*1024;
        static readonly object Sync=new object();
        static string FileName {get{return Path.Combine(Feeds.Root,"sakana-conversations-v1.bin");}}
        static string ClientFile {get{return Path.Combine(Feeds.Root,"sakana-api-clients-v1.bin");}}
        internal static string Identity(string key)
        {
            if(!SakanaLink.Valid(key))throw new InvalidDataException();
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("Sakana\n"+key))).Replace("-","");
        }
        internal sealed class Entry
        {
            internal string Owner,Id;
            internal DateTime Utc;
            internal bool Test;
            public override string ToString(){
                return Owner+" "+Id+" "+Utc.Ticks.ToString(Activity.Iso)+" "+(Test?"1":"0");
            }
        }
        static readonly Regex Format=new Regex(@"\A([A-F0-9]{64}) ([a-f0-9]{32}) ([0-9]{17,19}) ([01])\z");
        static List<Entry> Read(bool external=false)
        {
            var result=new List<Entry>();
            ProfileRun.Local(Feeds.Root);
            var f=new FileInfo(external?ClientFile:FileName);
            if(!f.Exists)return result;
            if(f.Length<1 || f.Length>Limit || (f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
                throw new IOException();
            var data=Desk.Unseal(File.ReadAllBytes(f.FullName)).Split('\n');
            if(data[0]!=Type || data.Length>30001)throw new InvalidDataException();
            var seen=new HashSet<string>();
            foreach(string line in data.Skip(1)){
                var m=Format.Match(line);
                if(!m.Success || !seen.Add(m.Groups[1].Value+m.Groups[2].Value))throw new InvalidDataException();
                result.Add(new Entry{Owner=m.Groups[1].Value,Id=m.Groups[2].Value,
                    Utc=new DateTime(long.Parse(m.Groups[3].Value,Activity.Iso),DateTimeKind.Utc),Test=m.Groups[4].Value=="1"});
            }
            return result;
        }
        internal static void CheckStorage(){
            lock(Sync){
                if(Read().Count>=30000)throw new IOException();
            }
        }
        internal static void Save(string owner,Guid id,DateTime utc,bool test,bool external=false)
        {
            if(!external){Write(owner,id,utc,test,false);return;}
            using(var mutex=new System.Threading.Mutex(false,@"Local\AIUsageBar.Sakana.AppReceipt.v1")){
                try{if(!mutex.WaitOne(4000))throw new IOException();}catch(System.Threading.AbandonedMutexException){}
                try{Write(owner,id,utc,test,true);}finally{mutex.ReleaseMutex();}
            }
        }
        static void Write(string owner,Guid id,DateTime utc,bool test,bool external)
        {
            var item=new Entry{Owner=owner,Id=id.ToString("N"),Utc=utc,Test=test};
            if(id==Guid.Empty || utc.Kind!=DateTimeKind.Utc || utc.Year<1970 || utc>DateTime.UtcNow.AddMinutes(2) ||
                !Format.IsMatch(item.ToString()))throw new InvalidDataException();
            lock(Sync){
                var rows=Read(external);
                var old=rows.FirstOrDefault(x=>x.Id==item.Id && x.Owner==owner);
                if(old!=null){
                    if(old.Test!=test)throw new InvalidDataException();
                    if(utc<=old.Utc)return;
                    old.Utc=utc;
                }else rows.Add(item);
                if(rows.Count>30000)throw new IOException();
                var bytes=Desk.Seal(Type+"\n"+String.Join("\n",rows));
                if(bytes.Length>Limit)throw new IOException();
                Desk.Write(external?ClientFile:FileName,bytes);
            }
        }
        internal static List<Row> Scan()
        {
            if(!File.Exists(FileName) && !File.Exists(ClientFile))return new List<Row>();
            var key=SakanaLink.Active01();
            if(key==null)return new List<Row>();
            return ForOwner(Identity(key));
        }
        internal static List<Row> ForOwner(string owner)
        {
            lock(Sync){
                var direct=Read().Where(x=>x.Owner==owner)
                    .Select(x=>new Row{Provider="Sakana",Id=(x.Test?Check:Prefix+"chat:")+x.Id,Utc=x.Utc});
                var clients=Read(true).Where(x=>x.Owner==owner)
                    .Select(x=>new Row{Provider="Sakana",Id=(x.Test?ExternalCheck:External)+x.Id,Utc=x.Utc});
                return direct.Concat(clients).ToList();
            }
        }
    }
}
