using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // Grok Build's CLI history is handled by Collectors. Grok Bot records
    // per-chat PC activity, not turn outcomes. Never use its daemon heartbeat,
    // read a transcript or count this local signal as a conversation.
    internal static class GrokSessions
    {
        const string Prefix="grokbot:";
        const int Limit=256*1024;
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        internal static bool IsLocal(Row r){
            return r!=null && r.Provider=="Grok" && r.Id!=null && r.Id.StartsWith(Prefix,StringComparison.Ordinal);
        }
        internal static List<Row> Scan(){
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return ScanAt(Path.Combine(home,".grokbot"),DateTime.UtcNow,Running);
        }
        static bool Running(){
            var processes=Process.GetProcessesByName("Grok Bot");
            try{
                using(var self=Process.GetCurrentProcess())
                    foreach(var p in processes)
                        try{if(p.SessionId==self.SessionId && !p.HasExited)return true;}catch{}
                return false;
            }finally{foreach(var p in processes)p.Dispose();}
        }
        static bool Plain(FileSystemInfo f){
            return f.Exists && (f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0;
        }
        internal static List<Row> ScanAt(string path,DateTime now,Func<bool> running){
            var none=new List<Row>();
            try{
                if(!Regex.IsMatch(path??"",@"\A[A-Za-z]:[\\/]") || path.IndexOf(':',2)>=0)return none;
                var dir=new DirectoryInfo(path);
                if(new DriveInfo(dir.Root.FullName).DriveType!=DriveType.Fixed)return none;
                var chain=new Stack<DirectoryInfo>();
                for(var d=dir;d!=null;d=d.Parent)chain.Push(d);
                if(!chain.All(Plain))return none;
                var file=new FileInfo(Path.Combine(dir.FullName,"local-cua-chat-times.json"));
                if(!Plain(file) || file.Length>Limit)return none;
                byte[] bytes;
                using(var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    long size=input.Length;
                    if(size<2 || size>Limit)return none;
                    bytes=new byte[(int)size];
                    for(int pos=0;pos<bytes.Length;){
                        int read=input.Read(bytes,pos,bytes.Length-pos);
                        if(read==0)return none;
                        pos+=read;
                    }
                    if(input.Length!=size)return none;
                }
                var raw=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
                var data=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=4}.DeserializeObject(raw) as object[];
                if(data==null)return none;
                var times=new Dictionary<Guid,DateTime>();
                foreach(var item in data){
                    var pair=item as object[];
                    Guid id;
                    if(pair==null || pair.Length!=2 || !(pair[1] is long) ||
                        !Guid.TryParseExact(pair[0] as string,"D",out id) || id==Guid.Empty)continue;
                    long ms=(long)pair[1];
                    if(ms<1000000000000L || ms>(now-Epoch).Ticks/TimeSpan.TicksPerMillisecond)continue;
                    DateTime time=Epoch.AddMilliseconds(ms),last;
                    if(!times.TryGetValue(id,out last) || time>last)times[id]=time;
                }
                var cutoff=now.AddSeconds(-90);
                bool live=times.Values.Any(t=>t>=cutoff) && running();
                var rows=new List<Row>();
                using(var sha=SHA256.Create()){
                    foreach(var pair in times.OrderByDescending(p=>p.Value)){
                        string key=BitConverter.ToString(sha.ComputeHash(pair.Key.ToByteArray()),0,16).Replace("-","");
                        bool recent=live && pair.Value>=cutoff;
                        rows.Add(new Row{Provider="Grok",Id=Prefix+key,Utc=pair.Value,Model="",
                            Title="Grok Bot PC操作 ・ "+key.Substring(0,6),State=recent?"作業中":"不明",
                            Detail=recent?"直近の PC 操作から推定 ・ この PC のみ":"PC 操作の最終記録 ・ 会話の終了は未確認 ・ この PC のみ"});
                    }
                }
                return rows;
            }catch(Exception){return none;}
        }
    }
}
