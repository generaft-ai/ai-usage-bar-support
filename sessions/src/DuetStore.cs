using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    // Only this projection reaches the dashboard. No paths, browser IDs or names leave the store.
    internal sealed class DuetCell
    {
        internal int Slot;
        internal DuetCredits Value;
        internal string Status;
        internal bool Linked;
    }
    internal sealed class DuetLink
    {
        internal int Slot;
        internal string Id,Binding,Principal,Cli="";
        internal DuetCredits Last;
        internal bool Previous;
        internal bool Retired;
        internal string State="確認中";
        internal DateTime Due;
    }
    internal sealed class DuetStore
    {
        internal readonly string Root;
        const string Stamp="duet-owner.bin";
        const string Prefix="Sessions.Duet.1\n";
        internal readonly Dictionary<int,DuetLink> Rows=new Dictionary<int,DuetLink>();
        internal bool Failed;
        internal DuetStore(string folder){
            Root=Path.GetFullPath(folder);
            try{
                ProfileRun.Local(Root);
                if(!Directory.Exists(Root))return;
                for(int slot=1;slot<=10;slot++){
                    var file=PathFor(slot);
                    if(!File.Exists(file))continue;
                    string[] p=Read(file).Split('\n');
                    if(p.Length!=6 || p[0]!="Sessions.Duet.1" || p[1]!=slot.ToString() || (p[5]!="" && !Hex(p[5],64)) ||
                        !Hex(p[2],32) || !Hex(p[3],64) || (p[4]!="" && !Hex(p[4],64)))throw new IOException();
                    var link=new DuetLink{Slot=slot,Id=p[2],Binding=p[3],Principal=p[4],Cli=p[5],Previous=true};
                    string dir=Find(link);
                    try{
                        var f=new FileInfo(Path.Combine(dir,"sample.bin"));
                        if(f.Exists && f.Length<8192 && (f.Attributes&FileAttributes.ReparsePoint)==0){
                            string[] data=Read(f.FullName).Split('\n');
                            if(data.Length==2 && data[0]==link.Id)link.Last=DuetHistory.Decode(Convert.FromBase64String(data[1]),DateTime.UtcNow,true);
                            if(link.Last!=null)link.Last.WebProfile=true;
                        }
                    }catch{}
                    Rows.Add(slot,link);
                }
            }catch{Failed=true;Rows.Clear();}
        }
        static string Read(string file){
            var f=new FileInfo(file);
            if(!f.Exists || f.Length>8192 || (f.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            return Desk.Unseal(File.ReadAllBytes(file));
        }
        static bool Hex(string s,int n){return s!=null && s.Length==n && Regex.IsMatch(s,@"\A[a-fA-F0-9]+\z");}
        static void Slot(int n){if(n<1 || n>10)throw new ArgumentOutOfRangeException();}
        string PathFor(int n){Slot(n);return Path.Combine(Root,"slot"+n.ToString("00")+".bin");}
        internal static string Hash(string text){
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("Duet/Web\n"+text))).Replace("-","");
        }
        internal static string Bind(int slot,PersonalEntry e){
            Slot(slot);
            if(e==null)return Hash(slot+"\n"+(slot==1?"primary":"standalone"));
            if(e.Provider!="Claude Code" || e.Slot!=slot)throw new InvalidOperationException();
            return Hash(slot+"\n"+e.Kind+"\n"+e.Profile+"\n"+e.Identity+"\n"+e.Path);
        }
        static string Owner(DuetLink x){return Prefix+x.Slot+"\n"+x.Id;}
        internal string Find(DuetLink x){
            Slot(x.Slot);
            if(!Hex(x.Id,32))throw new IOException();
            string dir=Path.Combine(Root,x.Id);ProfileRun.Local(dir);
            if(Read(Path.Combine(dir,Stamp))!=Owner(x))throw new IOException();
            return dir;
        }
        internal string Browser(DuetLink x){
            if(x.Retired)throw new IOException();
            var folder=Path.Combine(Find(x),"web");ProfileRun.Local(folder);
            return folder;
        }
        internal DuetLink New(int slot,string binding){
            Slot(slot);if(Failed || !Hex(binding,64))throw new IOException();
            ProfileRun.Local(Root);Directory.CreateDirectory(Root);ProfileRun.Local(Root);
            var link=new DuetLink{Slot=slot,Id=Guid.NewGuid().ToString("N"),Binding=binding,Principal=""};
            string dir=Path.Combine(Root,link.Id);
            if(Directory.Exists(dir))throw new IOException();
            var acl=new DirectorySecurity();
            acl.SetAccessRuleProtection(true,false);
            foreach(var sid in new[]{WindowsIdentity.GetCurrent().User,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)})
                acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,InheritanceFlags.ObjectInherit|InheritanceFlags.ContainerInherit,PropagationFlags.None,AccessControlType.Allow));
            Directory.CreateDirectory(dir,acl);ProfileRun.Local(dir);
            Desk.Write(Path.Combine(dir,Stamp),Desk.Seal(Owner(link)));
            return link;
        }
        internal DuetLink Get(int n){DuetLink e;return Rows.TryGetValue(n,out e)?e:null;}
        internal void Save(DuetLink x,DuetCredits pair,string principal){
            if(Failed || x.Retired || !Hex(x.Binding,64) || principal==null || (principal!="" && !Hex(principal,64)))throw new IOException();
            if(principal!="" && Rows.Values.Any(t=>t.Slot!=x.Slot && t.Principal==principal))throw new InvalidOperationException("この Claude アカウントは別の行で連携済みです。");
            Find(x);
            var prior=Get(x.Slot);
            if(prior==x || !DuetHistory.Available(pair,DateTime.UtcNow))throw new IOException();
            Desk.Write(PathFor(x.Slot),Desk.Seal(Owner(x)+"\n"+x.Binding+"\n"+principal+"\n"+x.Cli));
            x.Principal=principal;Rows[x.Slot]=x;
            Observe(x,pair);
            if(prior!=null)Discard(prior);
        }
        internal void Observe(DuetLink x,DuetCredits d){
            if(Failed || Get(x.Slot)!=x || x.Retired || !DuetHistory.Available(d,DateTime.UtcNow))return;
            d.Previous=false;d.WebProfile=true;
            x.Last=d;x.Previous=false;x.State="自動更新";x.Due=DateTime.UtcNow.AddMinutes(5);
            var reset=DuetHistory.ResetAt(d.Reset,d.Seen);
            if(reset<x.Due)x.Due=reset;
            if(d.DayLimit>0){
                var day=DuetHistory.ResetAt(d.DayReset,d.Seen);
                if(day<x.Due)x.Due=day;
            }
            try{Desk.Write(Path.Combine(Find(x),"sample.bin"),Desk.Seal(x.Id+"\n"+Convert.ToBase64String(DuetHistory.Encode(d))));}catch{}
        }
        internal void Remove(DuetLink x){
            if(Failed || Get(x.Slot)!=x)throw new IOException();
            ProfileRun.Local(Root);
            File.Delete(PathFor(x.Slot));Rows.Remove(x.Slot);Discard(x);
        }
        internal List<DuetCell> View(Func<int,string> bind,DateTime now){
            var list=new List<DuetCell>();
            foreach(var x in Rows.Values){
                bool same=x.Binding==bind(x.Slot);
                var d=same && DuetHistory.Available(x.Last,now)?x.Last:null;
                if(d!=null && (x.Previous || !d.Fresh(now)))d=d.LastSeen();
                list.Add(new DuetCell{Slot=x.Slot,Linked=true,Value=d,Status=same?x.State:"再連携"});
            }
            return list;
        }
        // Check the protected owner marker before each deletion. Do not follow directory links.
        static void Clear(string path,int depth){
            if(depth>60 || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            foreach(var name in Directory.EnumerateFileSystemEntries(path)){
                if(depth==0 && Path.GetFileName(name)==Stamp)continue;
                var flags=File.GetAttributes(name);
                if((flags&FileAttributes.ReparsePoint)!=0)throw new IOException();
                if((flags&FileAttributes.Directory)!=0)Clear(name,depth+1);
                else File.Delete(name);
            }
            if(depth==0)File.Delete(Path.Combine(path,Stamp));
            Directory.Delete(path,false);
        }
        internal void Discard(DuetLink x){
            if(x==null || Failed || x.Retired || Rows.Values.Any(v=>v.Id==x.Id))return;
            x.Retired=true;
            ThreadPool.QueueUserWorkItem(delegate{
                for(int i=0;i<16;i++){
                    try{Clear(Find(x),0);return;}catch{Thread.Sleep(750);}
                }
            });
        }
        internal void CleanStaged(){
            if(Failed || !Directory.Exists(Root))return;
            try{
                ProfileRun.Local(Root);
                foreach(string dir in Directory.EnumerateDirectories(Root).Take(120)){
                    string id=Path.GetFileName(dir);
                    if(!Hex(id,32) || Rows.Values.Any(x=>x.Id==id))continue;
                    try{
                        ProfileRun.Local(dir);
                        var p=Read(Path.Combine(dir,Stamp)).Split('\n');
                        int slot;
                        if(p.Length==3 && p[2]==id && int.TryParse(p[1],out slot) && slot>=1 && slot<=10 && p[0]=="Sessions.Duet.1")
                            Discard(new DuetLink{Slot=slot,Id=id});
                    }catch{}
                }
            }catch{}
        }
    }
}
