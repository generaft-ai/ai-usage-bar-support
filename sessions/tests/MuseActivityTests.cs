using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal static class MuseActivityTests
    {
        static readonly DateTime Now=new DateTime(2027,1,5,10,30,0,DateTimeKind.Utc);
        const string Name="chat-main-transcript.bin";
        const string Source="test-server:wss://fixture.example.invalid/:chat.history:40:messages";
        const string Owner="12345678901";
        static int count;
        static void Check(bool ok,string name){
            if(!ok)throw new Exception("Muse activity: "+name);
            count++;
        }
        static Map Message(string id,string role,int minutes){
            var m=new Map{{"id",id},{"messageId",id},{"role",role},{"content","PRIVATE"},
                {"createdAt",Now.AddMinutes(minutes).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture)}};
            if(role=="user")m["deliveryStatus"]="sent";
            if(role=="assistant"){m["isTextStreaming"]=false;m["rootMessageExecutionId"]="PRIVATE-turn";}
            return m;
        }
        static Map Page(params Map[] items){
            var msgs=new Map();
            var ids=new List<string>();
            foreach(var item in items){
                string id=(string)item["id"];
                ids.Add(id);
                msgs[id]=item;
            }
            return new Map{{"schemaVersion",7},{"cacheKey",Owner+"\0"+Source},{"sourceKey",Source},
                {"cachedAtMs",1799999999000L},{"messageIds",ids},{"messagesById",msgs},{"hasMore",true}};
        }
        static Row Read(string dir,Map doc){
            string page="0123456789abcdef\n"+new JavaScriptSerializer().Serialize(doc);
            File.WriteAllBytes(Path.Combine(dir,Name),ProtectedData.Protect(Encoding.UTF8.GetBytes(page),null,
                DataProtectionScope.CurrentUser));
            return MuseActivity.ScanAt(dir,Now).SingleOrDefault();
        }
        static void Test(string dir){
            var file=Path.Combine(dir,Name);
            Check(!MuseActivity.ScanAt(dir,Now).Any(),"absent");
            Check(!MuseActivity.ScanAt(@"\\invalid\cache",Now).Any(),"reject network");
            File.WriteAllBytes(file,new byte[512]);
            Check(!MuseActivity.ScanAt(dir,Now).Any(),"corrupt");
            using(var f=new FileStream(file,FileMode.Create,FileAccess.Write))f.SetLength(4*1024*1024+1);
            Check(!MuseActivity.ScanAt(dir,Now).Any(),"oversize");
            Check(Read(dir,Page())==null,"empty history");
            var a=Message("PRIVATE-id","user",-30000);
            var b=Message("response","assistant",-75);
            var c=Message("later","user",-20);
            var first=Read(dir,Page(a,b,c,a));
            Check(first!=null && first.Provider=="Muse" && first.Utc==Now.AddMinutes(-20) &&
                first.Utc.Kind==DateTimeKind.Utc,"deduplicate overlapping pages, latest real timestamp");
            string visible=first.Id+first.Detail+first.Title+first.State+first.Model;
            Check(!visible.Contains("PRIVATE") && !visible.Contains(Owner) && !visible.Contains("fixture.") &&
                first.Id!="muse:desktop","opaque graph identity");
            var former=Read(dir,Page(a,b));
            Check(first.Key==former.Key && former.Utc==Now.AddMinutes(-75),"same thread across updates");
            var page=Page(a);
            page["sourceKey"]=Source.Replace("40","60");
            page["cacheKey"]=Owner+"\0"+page["sourceKey"];
            Check(Read(dir,page).Key==first.Key,"same thread across page sizes");
            page["cacheKey"]="543210"+"\0"+page["sourceKey"];
            Check(Read(dir,page).Key!=first.Key,"other account");
            page["cacheKey"]=Owner+"\0"+Source;
            Check(Read(dir,page)==null,"mismatching cache");
            page["sourceKey"]=Source.Replace("chat.history","quota");
            page["cacheKey"]=Owner+"\0"+page["sourceKey"];
            Check(Read(dir,page)==null,"unrelated source");
            page=Page(a);
            page["schemaVersion"]=8;
            Check(Read(dir,page)==null,"unknown schema");
            page=Page(a);
            page["messageIds"]=new[]{"missing"};
            Check(Read(dir,page)==null,"unindexed entry");
            var failed=Message("failed","user",-1);
            failed["deliveryStatus"]="failed";
            var card=Message("card","assistant",-2);
            card["presentationCarrier"]=true;
            var streaming=Message("stream","assistant",-3);
            streaming["isTextStreaming"]=true;
            var bad=Message("bad","user",-4);
            bad["createdAt"]="2027-01-05T10:20:00";
            var mismatch=Message("mismatch","user",-5);
            mismatch["messageId"]="other";
            var noise=new[]{failed,card,streaming,bad,mismatch,Message("future","user",3),Message("status","system",0)};
            Check(Read(dir,Page(noise))==null,"no launch, quota, presentation, invalid or failed message");
            Check(Read(dir,Page(noise.Concat(new[]{a}).ToArray())).Utc==Now.AddMinutes(-30000),"ignore noise and cache timestamps");
            Check(Read(dir,Page(b))==null,"unlinked assistant alone");
            b["replyToMessageId"]="prior-page";
            Check(Read(dir,Page(b)).Utc==former.Utc,"linked reply to earlier page");
        }
        public static int Main(){
            string dir=Path.Combine(Path.GetTempPath(),"usage-muse-graph-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try{
                Test(dir);
                Console.WriteLine("Muse conversation activity: "+count+" offline checks passed.");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{
                File.Delete(Path.Combine(dir,Name));
                Directory.Delete(dir);
            }
        }
    }
}
