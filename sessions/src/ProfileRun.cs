using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // Each interactive sign-in starts in a new local directory. A failed attempt
    // can neither change a previous connection nor borrow its cached observations.
    internal sealed class ProfileRun
    {
        internal readonly string Home,Work;
        internal readonly bool Login;
        internal readonly Dictionary<string,string> Env;
        internal readonly PersonalEntry Entry;
        internal volatile bool Cancelled;
        internal Action<string,string,string,bool> Notice;
        internal Func<bool> AcceptFolder;
        internal string Identity="";
        internal bool Changed,Connected;
        const string Stamp="owner.bin";
        internal static string Root=Path.Combine(Feeds.Root,"Profiles");
        static readonly string[] Basic={"SystemRoot","windir","SystemDrive","ComSpec","PATH","PATHEXT",
            "ProgramFiles","ProgramFiles(x86)","ProgramW6432","CommonProgramFiles","ProgramData","OS",
            "PROCESSOR_ARCHITECTURE","NUMBER_OF_PROCESSORS","USERNAME","USERDOMAIN","LANG","TERM","COLORTERM"};
        internal static Dictionary<string,string> EnvironmentFor(string dir){
            var env=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string key in Basic){
                string value=Environment.GetEnvironmentVariable(key);
                if(!String.IsNullOrEmpty(value))env[key]=value;
            }
            env["HOME"]=env["USERPROFILE"]=dir;
            env["HOMEDRIVE"]=dir.Substring(0,2);env["HOMEPATH"]=dir.Substring(2);
            env["APPDATA"]=Path.Combine(dir,"AppData","Roaming");
            env["LOCALAPPDATA"]=Path.Combine(dir,"AppData","Local");
            env["TEMP"]=env["TMP"]=Path.Combine(dir,"tmp");
            foreach(string x in new[]{"CONFIG","CACHE","DATA","STATE"})env["XDG_"+x+"_HOME"]=Path.Combine(dir,x.ToLowerInvariant());
            return env;
        }
        internal static bool Valid(PersonalEntry e){
            // Muse slot 01 uses the existing MuseLink. Additional slots are
            // quota-only and must not enable sharing, dispatch or billing.
            return e!=null && e.Slot>=1 && e.Slot<=10 && e.Kind=="login"
                && (e.Provider=="Muse" ? e.Slot>1 && String.IsNullOrEmpty(e.Identity) : Feeds.Sources.Contains(e.Provider))
                && Regex.IsMatch(e.Profile??"",@"\A[a-f0-9]{32}\z") &&
                (String.IsNullOrEmpty(e.Identity) || Regex.IsMatch(e.Identity,@"\A[A-F0-9]{64}\z"));
        }
        internal string MuseFolder {
            get{
                if(Entry.Provider!="Muse" || Home!=Path.Combine(Locate(Entry),"home"))throw new InvalidDataException();
                var path=Path.Combine(Home,"MuseWeb");
                Local(path);
                if(Login){Directory.CreateDirectory(path);Local(path);}
                if(!Directory.Exists(path))throw new DirectoryNotFoundException();
                return path;
            }
        }
        internal static bool MuseReading(Quota q,DateTime now){
            return q!=null && q.LocalMeter && q.ResetUtc.Kind==DateTimeKind.Utc && q.ResetUtc>now &&
                q.MuseResetDate==DateTime.MinValue && q.Utc<=now && q.Utc>now.AddMinutes(-30) &&
                q.Remaining>=0 && q.Remaining<=100 && !String.IsNullOrEmpty(q.Label);
        }
        internal delegate Quota ReadMuse(string folder,out string status);
        static string Tag(PersonalEntry e){return "AIUsageBar.Profile.1\n"+e.Profile+"\n"+e.Provider+"\n"+e.Slot;}
        internal static void Local(string path){
            if(path.Length<4 || path[1]!=':' || new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)throw new IOException();
            for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent){
                if(dir.Exists && (dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            }
        }
        internal static string Locate(PersonalEntry e){
            if(!Valid(e))throw new InvalidDataException();
            string path=Path.Combine(Root,e.Profile);
            Local(path);
            var f=new FileInfo(Path.Combine(path,Stamp));
            if(!f.Exists || f.Length>4096 || (f.Attributes&FileAttributes.ReparsePoint)!=0 ||
                Desk.Unseal(File.ReadAllBytes(f.FullName))!=Tag(e))throw new IOException();
            return path;
        }
        internal ProfileRun(PersonalEntry e,bool login){
            Entry=e;Login=login;
            if(login){
                e.Kind="login";e.Profile=Guid.NewGuid().ToString("N");e.Identity="";
                if(!Valid(e))throw new InvalidOperationException();
                string path=Path.Combine(Root,e.Profile);
                Local(path);
                if(Directory.Exists(path))throw new IOException();
                var acl=new DirectorySecurity();
                acl.SetAccessRuleProtection(true,false);
                foreach(var sid in new[]{WindowsIdentity.GetCurrent().User,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)}){
                    acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,
                        InheritanceFlags.ObjectInherit|InheritanceFlags.ContainerInherit,PropagationFlags.None,AccessControlType.Allow));
                }
                Directory.CreateDirectory(path,acl);
                Local(path);
                Desk.Write(Path.Combine(path,Stamp),Desk.Seal(Tag(e)));
                Mark(e,true);
            }
            string root=Locate(e);
            Home=Path.Combine(root,"home");Work=Path.Combine(root,"work");
            Env=EnvironmentFor(Home);
            foreach(string dir in new[]{Home,Work,Env["APPDATA"],Env["LOCALAPPDATA"],Env["TEMP"]}){
                Local(dir);Directory.CreateDirectory(dir);Local(dir);
            }
            if(Directory.EnumerateFileSystemEntries(Work).Any())throw new IOException();
        }
        // Queue staged and retired connections before a login or an atomic swap.
        // An interrupted cleanup can then be retried, but only for an unlisted id.
        internal static void Mark(PersonalEntry e,bool remove){
            string path=Path.Combine(Locate(e),"pending.bin");
            if(remove)Desk.Write(path,Desk.Seal("Pending\n"+Tag(e)));
            else if(File.Exists(path))File.Delete(path);
        }
        internal static IEnumerable<PersonalEntry> Abandoned(){
            var list=new List<PersonalEntry>();
            try{
                Local(Root);
                if(!Directory.Exists(Root))return list;
                foreach(var dir in Directory.EnumerateDirectories(Root).Take(512)){
                    try{
                        Local(dir);
                        var f=new FileInfo(Path.Combine(dir,"pending.bin"));
                        if(!f.Exists || f.Length>4096 || (f.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                        var tag=Desk.Unseal(File.ReadAllBytes(f.FullName));
                        var a=tag.Split('\n');int slot;
                        if(a.Length!=5 || !Int32.TryParse(a[4],out slot) || a[2]!=Path.GetFileName(dir))continue;
                        var e=new PersonalEntry{Kind="login",Profile=a[2],Provider=a[3],Slot=slot};
                        if(Valid(e) && tag=="Pending\n"+Tag(e) && Locate(e)==dir)list.Add(e);
                    }catch{}
                }
            }catch{}
            return list;
        }
        // Only remove the application's own private tree with a matching protected
        // marker. Never walk a junction or a link, even in a partially removed tree.
        static void Clear(string dir,int depth){
            if(depth>45 || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            foreach(var path in Directory.EnumerateFileSystemEntries(dir)){
                if(depth==0 && (Path.GetFileName(path)==Stamp || Path.GetFileName(path)=="pending.bin"))continue;
                var flags=File.GetAttributes(path);
                if((flags&FileAttributes.ReparsePoint)!=0)throw new IOException();
                if((flags&FileAttributes.Directory)!=0)Clear(path,depth+1);
                else File.Delete(path);
            }
            if(depth==0){File.Delete(Path.Combine(dir,"pending.bin"));File.Delete(Path.Combine(dir,Stamp));}
            Directory.Delete(dir,false);
        }
        internal static bool Remove(PersonalEntry e){
            try{Clear(Locate(e),0);return true;}catch{return false;}
        }
        internal void Identify(string id){
            if(String.IsNullOrWhiteSpace(id) || id.Length>8192)throw new InvalidDataException();
            string hash;
            using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Entry.Provider+"\n"+id))).Replace("-","");
            if((Identity!="" && hash!=Identity) || (!String.IsNullOrEmpty(Entry.Identity) && Entry.Identity!=hash)){
                Changed=true;throw new InvalidDataException();
            }
            Identity=hash;
        }
        internal static bool Allowed(string ai,string address){
            Uri u;
            if(String.IsNullOrEmpty(address) || address.Length>8192 || !address.StartsWith("https://",StringComparison.OrdinalIgnoreCase)
                || address.Any(ch=>ch<=' ' || ch=='\\' || ch=='"') || !Uri.TryCreate(address,UriKind.Absolute,out u) ||
                u.UserInfo!="" || !u.IsDefaultPort || u.Scheme!="https")return false;
            string h=u.IdnHost;
            switch(ai){
                case "Codex":return h=="auth.openai.com" || h=="chatgpt.com";
                case "Kimi":return new[]{"auth.kimi.ai","www.kimi.ai","kimi.ai","auth.kimi.com","www.kimi.com","kimi.com"}.Contains(h);
                case "Sakana":return h=="console.sakana.ai" && u.AbsolutePath=="/cli-auth";
                case "Antigravity":return h=="accounts.google.com" || h=="antigravity.google";
                case "Claude Code":return h=="claude.ai" || h=="platform.claude.com";
                case "Grok":return h=="auth.x.ai" || h=="accounts.x.ai";
                default:return false;
            }
        }
        void Notify(string text,string url,string code,bool open){
            if(!Login || Cancelled || Notice==null)return;
            if(!String.IsNullOrEmpty(url) && !Allowed(Entry.Provider,url))throw new InvalidDataException();
            if(!String.IsNullOrEmpty(code) && !Regex.IsMatch(code,@"\A[A-Za-z0-9 -]{3,32}\z"))throw new InvalidDataException();
            Notice(text,url??"",code??"",open);
        }
        internal void Show(string text,string url,string code){Notify(text,url,code,false);}
        internal void Open(string text,string url){Notify(text,url,"",true);}
        internal delegate List<Quota> ReadLimits(ProfileRun profile,out string status);
        internal PersonalReading Fetch(ReadMuse readMuse=null,ReadLimits readLimits=null){
            var r=new PersonalReading{Provider=Entry.Provider,Name=Entry.Name,Slot=Entry.Slot,Kind="login"};
            try{
                string status;
                List<Quota> q;
                if(readLimits!=null && Entry.Provider!="Muse")q=readLimits(this,out status);
                else switch(Entry.Provider){
                    case "Codex":q=CodexProfile.Run(this,out status);break;
                    case "Claude Code":q=ClaudeProfile.Run(this,out status);break;
                    case "Grok":q=GrokProfile.Run(this,out status);break;
                    case "Kimi":q=KimiProfile.Run(this,out status);break;
                    case "Antigravity":q=AgProfile.Run(this,out status);break;
                    case "Sakana":q=SakanaProfile.Run(this,out status);break;
                    case "Muse":
                        // Sign-in is interactive in MuseLogin; a poll may use
                        // only this registered profile, never the main account.
                        if(Login || Cancelled)throw new InvalidOperationException();
                        if(readMuse==null)readMuse=MuseBackground.Read;
                        var meter=readMuse(MuseFolder,out status);
                        q=new List<Quota>();
                        if(MuseReading(meter,DateTime.UtcNow))q.Add(meter);
                        else if(meter!=null)status=Allowance.Unavailable;
                        break;
                    default:throw new InvalidOperationException();
                }
                if(Changed || (!String.IsNullOrEmpty(Entry.Identity) && Identity!=Entry.Identity && q.Count>0))throw new InvalidDataException();
                if(Cancelled)throw new OperationCanceledException();
                var now=DateTime.UtcNow;
                if(q.Count>32 || q.Any(v=>v==null || v.Provider!=Entry.Provider || !v.Fresh(now) ||
                    !(v.Remaining>=0 && v.Remaining<=100) || String.IsNullOrEmpty(v.Label)))throw new InvalidDataException();
                if(Login)Entry.Identity=Identity;
                r.Status=q.Count>0?"ログイン連携 ・ 自動更新":status;
                r.Quotas=q;
            }catch{Connected=false;r.Status=Entry.Provider=="Muse"?Allowance.Login:Changed?"アカウントが変わりました。再ログインしてください。":"接続を確認できません。もう一度ログインしてください。";}
            return r;
        }
    }
}
