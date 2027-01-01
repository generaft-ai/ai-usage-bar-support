using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace UsageSessions
{
    // Store only a locally protected reference to a WebView2 profile. The
    // client, not this code, retains and refreshes the Muse sign-in session.
    internal static class MuseLink
    {
        static readonly string Root=Path.Combine(Feeds.Root,"MuseWeb-v1");
        static readonly string FileName=Path.Combine(Root,"active.bin");
        const string Tag="AIUsageBarSessions.Muse.1/";
        const string Owner="owner.bin";
        static readonly object Gate=new object();
        static readonly HashSet<string> Reading=new HashSet<string>();
        static int revision;
        internal static int Revision{get{return Volatile.Read(ref revision);}}
        internal static bool Registered{get{lock(Gate)return File.Exists(FileName);}}
        internal static bool Valid(string id){return Regex.IsMatch(id??"",@"\A[0-9a-f]{32}\z");}
        static string Read(string file){
            var f=new FileInfo(file);
            if(!f.Exists || f.Length>4096 || (f.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            return Desk.Unseal(File.ReadAllBytes(file));
        }
        static string Folder(string id){
            if(!Valid(id))throw new IOException();
            var dir=Path.Combine(Root,id);
            ProfileRun.Local(dir);
            return dir;
        }
        internal static string Profile(string id){
            var root=Folder(id);
            if(Read(Path.Combine(root,Owner))!=Tag+id)throw new IOException();
            var dir=Path.Combine(root,"Profile");
            ProfileRun.Local(dir);
            return dir;
        }
        static string Active(){
            ProfileRun.Local(Root);
            if(!File.Exists(FileName))return null;
            var encoded=Read(FileName);
            if(!encoded.StartsWith(Tag,StringComparison.Ordinal))throw new IOException();
            string id=encoded.Substring(Tag.Length);
            if(!Valid(id))throw new IOException();
            return id;
        }
        internal static string Stage(){
            var id=Guid.NewGuid().ToString("N");
            var root=Folder(id);
            if(Directory.Exists(root))throw new IOException();
            Directory.CreateDirectory(root);
            ProfileRun.Local(root);
            Desk.Write(Path.Combine(root,Owner),Desk.Seal(Tag+id));
            return id;
        }
        internal static void Commit(string id,Quota reading){
            lock(Gate){
                if(reading==null || !reading.LocalMeter || reading.ResetUtc<=DateTime.UtcNow ||
                   !reading.Fresh(DateTime.UtcNow) || !Directory.Exists(Profile(id)))throw new IOException();
                var old=Active();
                Desk.Write(FileName,Desk.Seal(Tag+id));
                Interlocked.Increment(ref revision);
                if(old!=null && old!=id)Retire(old);
            }
        }
        internal static void Detach(){
            lock(Gate){
                var id=Active();
                if(id==null)return;
                File.Delete(FileName);
                Interlocked.Increment(ref revision);
                Retire(id);
            }
        }
        // Only delete a randomized, retired directory bearing our per-user
        // ownership marker. No traversal of junctions or browser profiles.
        static void Clear(string dir,int depth){
            if(depth>56 || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            foreach(string path in Directory.EnumerateFileSystemEntries(dir)){
                if(depth==0 && Path.GetFileName(path)==Owner)continue;
                var flags=File.GetAttributes(path);
                if((flags&FileAttributes.ReparsePoint)!=0)throw new IOException();
                if((flags&FileAttributes.Directory)!=0)Clear(path,depth+1);
                else File.Delete(path);
            }
            if(depth==0)File.Delete(Path.Combine(dir,Owner));
            Directory.Delete(dir,false);
        }
        // Remember a pending cleanup if the tray exits before WebView2 has
        // released its files. Only the app can request removal of its own id.
        static string Marker(string id){return Path.Combine(Root,id+".retired");}
        internal static void ResumeCleanup(){
            ThreadPool.QueueUserWorkItem(delegate{
                try{
                    ProfileRun.Local(Root);
                    if(!Directory.Exists(Root))return;
                    foreach(string path in Directory.EnumerateFiles(Root,"*.retired")){
                        string id=Path.GetFileNameWithoutExtension(path);
                        try{if(Valid(id) && Read(path)==Tag+id)Cleanup(id);}catch{}
                    }
                }catch{}
            });
        }
        internal static void Retire(string id){
            if(!Valid(id))return;
            try{
                lock(Gate){
                    if(Active()==id)return;
                    Profile(id);
                    Desk.Write(Marker(id),Desk.Seal(Tag+id));
                }
            }catch{}
            Cleanup(id);
        }
        static void Cleanup(string id){
            ThreadPool.QueueUserWorkItem(delegate{
                for(int i=0;i<90;i++){
                    try{
                        lock(Gate){
                            if(Active()==id)return;
                            if(Reading.Contains(id))throw new IOException();
                        }
                        if(Directory.Exists(Folder(id))){
                            Profile(id);
                            Clear(Folder(id),0);
                        }
                        File.Delete(Marker(id));
                        return;
                    }catch{Thread.Sleep(800);}
                }
            });
        }
        internal static bool Show(Form owner){
            using(var page=new MuseLogin())Inside.Show(page,owner);
            return Registered;
        }
        internal static List<Quota> Probe(out string status){
            string id;
            try{
                lock(Gate){
                    id=Active();
                    if(id!=null && !Reading.Add(id)){status=Allowance.Unavailable;return new List<Quota>();}
                }
                if(id==null)return Muse.Probe(out status);
                try{
                    var path=Profile(id);
                    if(Directory.Exists(path)){
                        var result=MuseBackground.Read(path,out status);
                        lock(Gate){
                            if(Active()==id){
                                if(result==null)return new List<Quota>();
                                return new List<Quota>{result};
                            }
                        }
                    }
                }finally{lock(Gate)Reading.Remove(id);}
            }catch{}
            status=Allowance.Login;
            return new List<Quota>();
        }
    }
}
