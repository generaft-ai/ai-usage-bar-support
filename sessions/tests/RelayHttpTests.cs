using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Collections.Generic;

namespace UsageSessions
{
    // No network, Gmail, relay credentials, or live deployment are involved.
    internal static class RelayHttpTests
    {
        static int count;
        const string Id="abc-DEF_1234567890ABCXYZ";
        const string Start="https://script.google.com/macros/s/";
        const string Echo="https://script.googleusercontent.com/macros/echo";
        static void Check(bool value,string name)
        {
            if(!value)throw new Exception("Relay HTTP test failed: "+name);
            count++;
        }
        static string Rejected(Action action,string label)
        {
            try{action();}
            catch(InvalidOperationException e)
            {
                Check(!e.ToString().Contains("test-private") && e.InnerException==null && !e.Message.Contains("https://"),label);
                return e.Message;
            }
            throw new Exception("Expected rejection: "+label);
        }
        static Dictionary<string,object> Decode(string text)
        {
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(text)))return RelayHttp.Decode(stream);
        }
        static void Main()
        {
            Check(Id.Length==24 && RelayHttp.Deployment(Id)==Id,"bare lower bound");
            Check(RelayHttp.Deployment(Start+Id+"/exec")==Id,"canonical URL");
            string longId=new string('Z',180);
            Check(RelayHttp.Deployment(Start+longId+"/exec")==longId,"upper bound");
            foreach(var bad in new[]{null,"",Id.Substring(1),longId+"b"," "+Id,Id+"\r\n",Id+"#",Id+"?key","../"+Id,Id+"\\foo",
                "http://script.google.com/macros/s/"+Id+"/exec","https://script.google.com.evil.example/macros/s/"+Id+"/exec",
                Start+Id+"/exec/",Start+Id+"/dev",Start+Id+"/exec?test-private",Start+"%2F"+Id+"/exec",Start+Id+"/exec#x"})
            {
                try{RelayHttp.Deployment(bad);throw new Exception("bad deployment accepted");}
                catch(FormatException e){Check(!e.Message.Contains(Id)&&!e.Message.Contains("test-private")&&e.InnerException==null,"safe deployment rejection");}
            }
            Check(RelayHttp.ValidRedirect(new Uri(Echo+"?user_content_key=abc-T_2%3D&lib=a_b")),"Google ContentService");
            Check(!RelayHttp.ValidRedirect(null) && !RelayHttp.ValidRedirect(new Uri("/macros/echo",UriKind.Relative)),"null or relative");
            foreach(var url in new[]{Echo+"#fragment",Echo+"/",Echo+"?key=one\\two",Echo+"?a=1\n",Echo+"?q=%",Echo+"?s="+new string('x',4500),
                Echo.Replace("https","http"),Echo.Replace("https://","https://u@"),Echo.Replace(".com/",".com:443/"),Echo.Replace(".com/",".com:8888/"),
                Echo.Replace(".com/",".com.evil.example/"),Echo.Replace("macros/echo","macros/abc/../echo"),Echo.Replace("/echo","/%65cho"),
                Echo.Replace("script.googleusercontent.com","script.google.com"),"https://accounts.google.com/signin?test-private"})
                Check(!RelayHttp.ValidRedirect(new Uri(url)),"noncanonical redirect");
            var result=Decode("{\"ok\":true,\"value\":\"確認\"}");
            Check((string)result["value"]=="確認","valid JSON");
            var messages=new HashSet<string>();
            foreach(var item in new[]{"invalid","expired","quota","busy","mail","full","claimed","unexpected"})
                messages.Add(Rejected(()=>Decode("{\"ok\":false,\"error\":\""+item+"\",\"extra\":\"test-private\"}"),"safe relay errors"));
            Check(messages.Count==8,"distinct reasons");
            foreach(var json in new[]{"","<html>test-private</html>","true","[]","{}","{\"ok\":\"true\"}","{\"ok\":1}","{\"ok\":null}",
                "{\"ok\":false,\"error\":\"test-private\"}","{\"ok\":true,\"foo\":\""+new string('あ',6000)+"\"}"})
                Rejected(()=>Decode(json),"reject unexpected payloads");
            Rejected(()=>RelayHttp.Decode(new MemoryStream(new byte[]{0xff,0x00,0x80})),"bad UTF-8");
            Rejected(()=>RelayHttp.Encode(new {data=new string('あ',6000)}),"request byte limit");
            Rejected(()=>RelayHttp.Encode(null),"null request");
            Rejected(()=>RelayHttp.Post(Id,new {text=new string('A',20000)}),"reject before network");
            byte[] body=RelayHttp.Encode(new {action="invite",name="テスト"});
            Check(Encoding.UTF8.GetString(body).Contains("テスト"),"request encoding");
            var factory=typeof(RelayHttp).GetMethod("Request",BindingFlags.Static|BindingFlags.NonPublic);
            foreach(var payload in new[]{body,null})
            {
                bool post=payload!=null;
                var req=(HttpWebRequest)factory.Invoke(null,new object[]{new Uri(post?Start+Id+"/exec":Echo+"?key=x"),payload});
                Check(!req.AllowAutoRedirect && req.Proxy==null && req.CookieContainer==null && !req.UseDefaultCredentials &&
                    req.Credentials==null && !req.PreAuthenticate && !req.KeepAlive && req.Timeout<=15000 && req.ReadWriteTimeout<=8000,"no ambient credentials or redirects");
                Check(post?req.Method=="POST" && req.ContentLength==body.Length && req.ContentType.StartsWith("application/json"):
                    req.Method=="GET" && req.ContentLength<=0 && req.ContentType==null && req.Referer==null &&
                    req.Headers[HttpRequestHeader.Authorization]==null && req.Headers[HttpRequestHeader.Cookie]==null,"separate methods and body");
                req.Abort();
            }
            Console.WriteLine("Relay HTTPS: "+count+" offline checks passed.");
        }
    }
}
