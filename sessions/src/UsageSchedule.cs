using System;
using System.IO;
using System.Text;

namespace UsageSessions
{
    // One local wall-clock decision for both the main window and the tray.
    // A missed slot is not a request to fetch usage when a laptop wakes up.
    internal sealed class UsageSchedule
    {
        internal const string Setting="usage-schedule.local";
        static readonly Lazy<bool> mode=new Lazy<bool>(()=>ReadContinuous(Feeds.Root));
        internal static bool Continuous {get{return mode.Value;}}
        internal static string Timing(string regular){return Continuous?regular:"9 時と 18 時";}
        DateTime lastSlot;
        bool probePending,sharePending;

        // The reader can already be running when a button or a time slot fires.
        // Preserve a requested probe and publish only a pass that begins after
        // the connected providers have finished. Completion callbacks just read.
        internal sealed class Pass
        {
            internal bool Probe,Share;
        }
        internal void Request(){probePending=sharePending=true;}
        internal Pass BeginRead(bool continuous,bool busy)
        {
            var pass=new Pass{Probe=continuous || probePending,Share=continuous || (sharePending && !busy)};
            probePending=false;
            if(pass.Share)sharePending=false;
            return pass;
        }

        internal static bool ReadContinuous(string folder)
        {
            try{
                if(String.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder) ||
                    folder.Length<3 || folder[1]!=':')return false;
                const FileAttributes unsafePath=FileAttributes.Offline|FileAttributes.ReparsePoint;
                for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)
                    if(!d.Exists || (d.Attributes&unsafePath)!=0)return false;
                var file=new FileInfo(Path.Combine(folder,Setting));
                if(!file.Exists || (file.Attributes&unsafePath)!=0 || file.Length>64)return false;
                using(var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(stream.Length>64)return false;
                    using(var reader=new StreamReader(stream,new UTF8Encoding(false,true),false))
                        return reader.ReadToEnd().TrimStart('\uFEFF').Trim()=="continuous";
                }
            }catch(Exception){return false;}
        }

        internal bool Take(DateTime local)
        {
            if(local.Minute!=0 || (local.Hour!=9 && local.Hour!=18))return false;
            DateTime slot=local.Date.AddHours(local.Hour);
            if(slot<=lastSlot)return false;
            lastSlot=slot;
            return true;
        }
    }
}
