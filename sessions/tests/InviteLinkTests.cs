using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace UsageSessions
{
    internal static class InviteLinkTests
    {
        static int count;
        static void Check(bool good,string why){
            if(!good)throw new Exception("Invite link: "+why);
            count++;
        }
        internal static void Main()
        {
            string baseUrl=InviteLink.Web,app="aiusagebar://join/";
            string id=new string('1',32),token=new string('b',64),pub=new string('c',64);
            string first="abc_D-EF"+new string('A',16);
            string rest="."+id+"."+token+"."+pub;
            string part=first+rest,max=new string('Z',180)+rest;
            foreach(string prefix in new[]{app,baseUrl}){
                Check(InviteLink.Parse(prefix+part)==part,"minimum");
                Check(InviteLink.Parse(prefix+max)==max,"maximum");
                foreach(var bad in new[]{null,"",first.Substring(1)+rest,"X"+max," "+part,part+".",part+" ",part+"\n",part+"?a",
                    part+"/",part+"#x",part+"%00",part+" --tray",part+"\" --tray \"",part.ToUpperInvariant(),
                    part.Replace("abc","ébc"),part.Replace(id,id.ToUpperInvariant().Substring(1)),part.Replace(token,token+"0"),
                    part.Replace(pub,pub.Substring(1)),part.Replace('.','/'),part.Replace(".","%2E"),part.Replace('-','\\'),part.Replace('A','\0')})
                    Check(InviteLink.Parse(prefix+bad)=="","invalid payload");
            }
            foreach(var bad in new[]{null,"",part,"#"+part,app.Replace("join","JOIN")+part,
                 baseUrl.Replace("https:","http:")+part,baseUrl.Replace(".io/",".io.invalid/")+part,
                 baseUrl.Replace(".io/",".io@evil.invalid/")+part,baseUrl.Replace(".io/",".io:443/")+part,
                 baseUrl.Replace("/join/","/./join/")+part,baseUrl.Replace("/#","/?x=#")+part,
                 "aiusagebar://join@evil.invalid/"+part, "aiusagebar://join:123/"+part})
                Check(InviteLink.Parse(bad)=="","untrusted link");
            Check(InviteLink.Argument(new[]{app+part})==app+part,"exact raw activation");
            Check(InviteLink.Argument(null)=="" && InviteLink.Argument(new string[0])=="","no activation");
            Check(InviteLink.Argument(new[]{app+part,"--tray"})=="" && InviteLink.Argument(new[]{"--tray",app+part})=="","extra argument");
            string exe=@"C:\Example Tools\AIUsageBarSessions.exe";
            Check(InviteLink.Command(exe)=="\""+exe+"\" \"%1\"","quote both executable and argument");
            foreach(var bad in new[]{null,"","evil.exe",exe+" --tray",exe+".cmd",exe.Replace("Example Tools","A\\.."),exe.Replace("Example Tools","%1"),exe.Replace("Example Tools","a\"b"),
                exe.Replace("Example Tools","A\tX"),exe.Replace("Example Tools","A "),exe.Replace("C:",@"\\server"),exe.Substring(3),exe.Replace("AIUsageBarSessions","Other")})
                Check(InviteLink.Command(bad)=="","invalid executable");
            // Registration itself is intentionally not invoked by tests.
            string temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
            string dir=Path.GetFullPath(Path.Combine(temp,"join-fixture-"+Guid.NewGuid().ToString("N")));
            if(!String.Equals(Path.GetDirectoryName(dir),temp,StringComparison.OrdinalIgnoreCase) ||
                File.Exists(dir) || Directory.Exists(dir))throw new IOException("Unexpected test directory.");
            Directory.CreateDirectory(dir);
            try{
                var now=DateTime.UtcNow;
                Check(InviteLink.TakeAt(dir,now)=="","empty slot");
                InviteLink.QueueAt(dir,part,now);
                Check(Directory.GetFiles(dir).Length==0,"raw fragment not queued");
                InviteLink.QueueAt(dir,app+part,now);
                var file=Directory.GetFiles(dir).Single();
                Check(!Encoding.ASCII.GetString(File.ReadAllBytes(file)).Contains(token),"no plaintext");
                InviteLink.QueueAt(dir,"file:///invalid",now);
                Check(InviteLink.TakeAt(dir,now.AddSeconds(299))==part,"invalid input preserves slot");
                Check(InviteLink.TakeAt(dir,now)=="" && !File.Exists(file),"one use");
                InviteLink.QueueAt(dir,app+part,now);
                InviteLink.QueueAt(dir,baseUrl+max,now);
                Check(Directory.GetFiles(dir).Length==1 && InviteLink.TakeAt(dir,now)==max,"latest single activation");
                InviteLink.QueueAt(dir,baseUrl+part,now);
                Check(InviteLink.TakeAt(dir,now.AddMinutes(5))=="" && !File.Exists(file),"expired");
                InviteLink.QueueAt(dir,app+part,now.AddSeconds(1));
                Check(InviteLink.TakeAt(dir,now)=="" && !File.Exists(file),"future");
                File.WriteAllBytes(file,new byte[60]);
                Check(InviteLink.TakeAt(dir,now)=="" && !File.Exists(file),"corrupt");
                File.WriteAllBytes(file,new byte[4097]);
                Check(InviteLink.TakeAt(dir,now)=="" && !File.Exists(file),"oversized");
                InviteLink.QueueAt(dir,app+part,now);
                var readers=Enumerable.Range(0,5).Select(i=>Task.Run(()=>InviteLink.TakeAt(dir,now))).ToArray();
                Task.WaitAll(readers);
                Check(readers.Count(r=>r.Result==part)==1 && Directory.GetFiles(dir).Length==0,"exclusive take");
            }finally{
                foreach(string file in Directory.GetFiles(dir))
                    if(Path.GetFileName(file)=="pending-join-v1.bin" || Path.GetFileName(file).StartsWith(".join-",StringComparison.Ordinal))
                        File.Delete(file);
                Directory.Delete(dir,false);
            }
            Console.WriteLine("Invite link: "+count+" checks passed. No registration or connection attempted.");
        }
    }
}
