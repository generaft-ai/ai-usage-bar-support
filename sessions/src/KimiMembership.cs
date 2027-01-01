using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Kimi Code 2.12 omits the personal plan in /status. Use the official
    // CLI's private, short-lived web --json instance in the same profile.
    // No persistent server token, credential-file access, browser or prompts.
    internal static class KimiMembership
    {
        internal static string Parse(string json)
        {
            if(String.IsNullOrEmpty(json) || json.Length>32768)return "";
            try{
                var root=Feeds.Parse(json);
                var data=Feeds.Get(root,"data") as Map;
                if(!Object.Equals(Feeds.Get(root,"code"),0) || (string)Feeds.Get(data,"kind")!="ok")return "";
                var info=Feeds.Get(data,"userInfo") as Map;
                return KimiPlan.Tier(Feeds.Get(info,"userLevelName") as string);
            }catch{return "";}
        }
        internal static bool LocalOrigin(string origin)
        {
            var m=Regex.Match(origin??"",@"\Ahttp://127\.0\.0\.1:([1-9][0-9]{3,4})\z");
            int port;
            return m.Success && Int32.TryParse(m.Groups[1].Value,out port) && port>=1024 && port<=65535;
        }
        static string Fetch(string origin,string token)
        {
            if(!LocalOrigin(origin) || !Regex.IsMatch(token??"",@"\A[A-Za-z0-9_-]{43}\z"))return "";
            var req=(HttpWebRequest)WebRequest.Create(origin+"/api/v1/oauth/userinfo");
            req.Proxy=null;req.AllowAutoRedirect=false;req.KeepAlive=false;
            req.Timeout=req.ReadWriteTimeout=5500;
            req.Headers[HttpRequestHeader.Authorization]="Bearer "+token;
            using(var res=(HttpWebResponse)req.GetResponse()){
                if(res.StatusCode!=HttpStatusCode.OK || res.ContentLength>32768)return "";
                using(var input=res.GetResponseStream()){
                    var bytes=new byte[32769];
                    int count=0,n;
                    while(count<bytes.Length && (n=input.Read(bytes,count,bytes.Length-count))>0)count+=n;
                    return count>=bytes.Length?"":Parse(new UTF8Encoding(false,true).GetString(bytes,0,count));
                }
            }
        }
        internal static string Read(string exe,string dir,IDictionary<string,string> env)
        {
            try{
                if(!KimiProfile.SafeFolder(dir) || Directory.EnumerateFileSystemEntries(dir).Any())return "";
                var clock=Stopwatch.StartNew();
                using(var term=new QuotaTerminal(exe,"web --json --no-open --host 127.0.0.1 --port 0",dir,env)){
                    var screen=new QuotaScreen();
                    while(term.Running && clock.ElapsedMilliseconds<6500){
                        Thread.Sleep(100);
                        screen.Feed(term.Read());
                        string json=screen.Text.Replace("\r","").Replace("\n","").Trim();
                        if(!json.StartsWith("{") || !json.EndsWith("}"))continue;
                        if(json.Length>1024 || !term.Running)return "";
                        var boot=Feeds.Parse(json);
                        return Fetch(Feeds.Get(boot,"origin") as string,Feeds.Get(boot,"token") as string);
                    }
                }
            }catch(WebException e){if(e.Response!=null)e.Response.Dispose();}
            catch(Exception){}
            return "";
        }
    }
}
