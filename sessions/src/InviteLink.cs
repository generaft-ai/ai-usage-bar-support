using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace UsageSessions
{
    // Protocol activation carries an untrusted invitation to local review only.
    // Nothing here starts a connection, grants access or interprets an arbitrary URL.
    internal static class InviteLink
    {
        internal const string Web="https://generaft-ai.github.io/ai-usage-bar-support/join/#";
        const string Native="aiusagebar://join/";
        const string Protocol="aiusagebar", Entry=@"Software\Classes\aiusagebar";
        const string Name="AI Usage Bar Sessions", ProgramName="AIUsageBarSessions.exe";
        const string Pending="pending-join-v1.bin";
        static readonly byte[] Purpose=Encoding.ASCII.GetBytes("AIUsageBar.Sessions/join/activation/1");
        static readonly Regex Format=new Regex(@"\A[A-Za-z0-9_-]{24,180}\.[a-f0-9]{32}\.[a-f0-9]{64}\.[a-f0-9]{64}\z",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        internal static string Parse(string value)
        {
            if(String.IsNullOrEmpty(value) || value.Length>Web.Length+343)return "";
            int n=value.StartsWith(Web,StringComparison.Ordinal)?Web.Length:
                value.StartsWith(Native,StringComparison.Ordinal)?Native.Length:0;
            if(n==0)return "";
            string part=value.Substring(n);
            return part.Length>=187 && part.Length<=343 && Format.IsMatch(part)?part:"";
        }
        internal static string Argument(string[] args)
        {
            return args!=null && args.Length==1 && Parse(args[0])!=""?args[0]:"";
        }

        // A .reg command is never built from an activation. Windows substitutes
        // the one quoted argument; the caller must reject any extra arguments.
        internal static string Command(string path)
        {
            if(String.IsNullOrEmpty(path) || path.Length>245 ||
                !Regex.IsMatch(path,@"\A[A-Za-z]:\\") || path.IndexOf('%')>=0 ||
                !path.EndsWith("\\"+ProgramName,StringComparison.OrdinalIgnoreCase))return "";
            foreach(string part in path.Substring(3).Split('\\'))
                if(part.Length==0 || part.EndsWith(".",StringComparison.Ordinal) || part.EndsWith(" ",StringComparison.Ordinal) ||
                   part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || part.IndexOf('/')>=0)return "";
            if(!String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase))return "";
            return "\""+path+"\" \"%1\"";
        }
        static bool Existing(RegistryKey scheme,string command)
        {
            if(scheme==null || (string)scheme.GetValue("URL Protocol")!="" ||
                (string)scheme.GetValue("SessionsOwner")!=Name)return false;
            using(var key=scheme.OpenSubKey(@"shell\open\command"))
                return key!=null && key.GetValueKind("")==RegistryValueKind.String &&
                    String.Equals(key.GetValue("") as string,command,StringComparison.OrdinalIgnoreCase) &&
                    key.GetValue("DelegateExecute")==null;
        }
        internal static bool Register()
        {
            try{
                var entry=Assembly.GetEntryAssembly();
                if(entry==null || entry!=typeof(InviteLink).Assembly)return false;
                var title=Attribute.GetCustomAttribute(entry,typeof(AssemblyTitleAttribute)) as AssemblyTitleAttribute;
                if(title==null || title.Title!=Name)return false;
                string path=entry.Location,command=Command(path);
                if(command=="" || !File.Exists(path) || new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed ||
                    path.StartsWith(Path.GetTempPath().TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase) ||
                    (File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return false;
                Sharing.ValidateSource(Path.GetDirectoryName(path));
                using(var choice=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\aiusagebar\UserChoice")){
                    if(choice!=null && !String.Equals(choice.GetValue("ProgId") as string,Protocol,StringComparison.OrdinalIgnoreCase))return false;
                }
                // Respect an existing per-user or machine handler, even in a
                // different install directory. Do not change the default app.
                using(var active=Registry.ClassesRoot.OpenSubKey(Protocol))
                    if(active!=null)return Existing(active,command);
                using(var machine=Registry.LocalMachine.OpenSubKey(Entry))if(machine!=null)return false;
                using(var existing=Registry.CurrentUser.OpenSubKey(Entry))
                    if(existing!=null)return Existing(existing,command);
                using(var scheme=Registry.CurrentUser.CreateSubKey(Entry)){
                    if(scheme==null || scheme.ValueCount!=0 || scheme.SubKeyCount!=0)return false;
                    scheme.SetValue("SessionsOwner",Name,RegistryValueKind.String);
                    scheme.SetValue("","URL:"+Name,RegistryValueKind.String);
                    using(var target=scheme.CreateSubKey(@"shell\open\command")){
                        if(target==null || target.ValueCount!=0 || target.SubKeyCount!=0)return false;
                        target.SetValue("",command,RegistryValueKind.String);
                    }
                    scheme.SetValue("URL Protocol","",RegistryValueKind.String);
                    return Existing(scheme,command);
                }
            }catch{return false;}
        }

        internal static void Queue(string url){QueueAt(Feeds.Root,url,DateTime.UtcNow);}
        // A page can signal the pending activation without reading its contents.
        internal static bool HasPending{get{return File.Exists(Path.Combine(Feeds.Root,Pending));}}
        internal static string Take(){return TakeAt(Feeds.Root,DateTime.UtcNow);}
        static string Location(string root,bool create)
        {
            if(!Directory.Exists(root)){
                if(!create)return "";
                string parent=Path.GetDirectoryName(root);
                while(!String.IsNullOrEmpty(parent) && !Directory.Exists(parent))parent=Path.GetDirectoryName(parent);
                if(String.IsNullOrEmpty(parent))throw new IOException();
                Sharing.ValidateSource(parent);
                Directory.CreateDirectory(root);
            }
            Sharing.ValidateSource(root);
            string path=Path.Combine(root,Pending);
            if(File.Exists(path) && (File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
                throw new IOException();
            return path;
        }
        // One slot per Windows profile. Write a complete, user-bound blob
        // before publishing it. Neither the invitation nor a timestamp appears
        // in plaintext on disk. Repeated activations cannot grow an inbox.
        internal static void QueueAt(string root,string url,DateTime now)
        {
            byte[] plain=null;
            string temp=null;
            try{
                string fragment=Parse(url);
                if(fragment=="" || now.Kind!=DateTimeKind.Utc)return;
                string path=Location(root,true);
                plain=Encoding.ASCII.GetBytes(now.Ticks.ToString(CultureInfo.InvariantCulture)+"\n"+fragment);
                byte[] sealedValue=ProtectedData.Protect(plain,Purpose,DataProtectionScope.CurrentUser);
                string candidate=Path.Combine(root,".join-"+Guid.NewGuid().ToString("N")+".tmp");
                using(var output=new FileStream(candidate,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    temp=candidate;
                    output.Write(sealedValue,0,sealedValue.Length);
                    output.Flush(true);
                }
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
                temp=null;
            }catch{}
            finally{
                if(plain!=null)Array.Clear(plain,0,plain.Length);
                if(temp!=null)try{File.Delete(temp);}catch{}
            }
        }
        internal static string TakeAt(string root,DateTime now)
        {
            byte[] plain=null;
            try{
                if(now.Kind!=DateTimeKind.Utc || !File.Exists(Path.Combine(root,Pending)))return "";
                string path=Location(root,false);
                if(path=="")return "";
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None,4096,FileOptions.DeleteOnClose)){
                    if(input.Length<32 || input.Length>4096)return "";
                    byte[] blob=new byte[(int)input.Length];
                    int n=0;
                    while(n<blob.Length){
                        int read=input.Read(blob,n,blob.Length-n);
                        if(read==0)return "";
                        n+=read;
                    }
                    plain=ProtectedData.Unprotect(blob,Purpose,DataProtectionScope.CurrentUser);
                }
                if(plain.Length>370)return "";
                string text=Encoding.ASCII.GetString(plain);
                int separator=text.IndexOf('\n');long ticks;
                if(separator<1 || !Int64.TryParse(text.Substring(0,separator),NumberStyles.None,CultureInfo.InvariantCulture,out ticks) ||
                   ticks>now.Ticks || now.Ticks-ticks>=TimeSpan.FromMinutes(5).Ticks)return "";
                return Parse(Native+text.Substring(separator+1));
            }catch{return "";}
            finally{if(plain!=null)Array.Clear(plain,0,plain.Length);}
        }
    }
}
