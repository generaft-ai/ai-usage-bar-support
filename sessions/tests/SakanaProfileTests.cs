using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    internal static class SakanaProfileTests
    {
        const string Marker="synthetic-example-only";
        const string State="00000000000000000000000000000000";
        const string Body="{\"state\":\""+State+"\",\"api_key\":\""+Marker+"\",\"grant\":{\"example\":true}}";
        const string Origin="Origin: https://console.sakana.ai\r\n";
        static int count;
        static void Check(bool value){if(!value)throw new Exception("Sakana login test "+(count+1));count++;}
        static string Post(int port,string body){
            return "POST /callback HTTP/1.1\r\nHost: 127.0.0.1:"+port.ToString(CultureInfo.InvariantCulture)+"\r\n"+Origin+
                   "Content-Type: application/json\r\nContent-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\n\r\n"+body;
        }
        static string Options(int port){
            return "OPTIONS /callback HTTP/1.1\r\nHost: 127.0.0.1:"+port.ToString(CultureInfo.InvariantCulture)+"\r\n"+Origin+
                "Access-Control-Request-Method: POST\r\nAccess-Control-Request-Headers: content-type\r\nAccess-Control-Request-Private-Network: true\r\n\r\n";
        }
        static int Read(string req){
            string key;
            int code=SakanaProfile.Parse(new MemoryStream(Encoding.UTF8.GetBytes(req)),9293,State,()=>false,out key);
            if(code==200?key!=Marker:key!=null)throw new Exception("callback data mismatch");
            return code;
        }
        static void Request(int port,string data,string code){
            using(var connection=new TcpClient()){
                connection.Connect(IPAddress.Loopback,port);
                using(var stream=connection.GetStream()){
                    stream.ReadTimeout=3500;stream.WriteTimeout=3500;
                    byte[] bytes=Encoding.UTF8.GetBytes(data);
                    stream.Write(bytes,0,bytes.Length);
                    string reply=new StreamReader(stream).ReadToEnd();
                    Check(reply.StartsWith("HTTP/1.1 "+code+" ") && !reply.Contains(Marker));
                    if(code!="403")Check(reply.Contains("Access-Control-Allow-Origin: https://console.sakana.ai\r\n") &&
                        reply.Contains("Access-Control-Allow-Private-Network: true\r\n"));
                }
            }
        }
        // Real loopback sockets with a synthetic console. No browser, network
        // connection outside this machine, account, login or API request.
        static void TestSocket(){
            Exception failure=null;Thread caller=null;
            string result=SakanaProfile.Authorize(url=>{
                var m=Regex.Match(url,@"\Ahttps://console\.sakana\.ai/cli-auth\?port=([0-9]{1,5})&state=([a-f0-9]{32})&host=AI%20Usage%20Bar%20Sessions\z");
                Check(m.Success && m.Groups[2].Value!=State);
                int port=Int32.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture);
                caller=new Thread(new ThreadStart(delegate{
                    try{
                        Request(port,Options(port),"204");
                        Request(port,Post(port,Body),"403");
                        Request(port,Post(port,Body.Replace(State,m.Groups[2].Value)),"200");
                    }catch(Exception e){failure=e;}
                })){IsBackground=true};
                caller.Start();
            },()=>failure!=null,8000);
            Check(caller.Join(2000) && failure==null && result==Marker);
            bool opened=false;
            Check(SakanaProfile.Authorize(url=>opened=true,()=>true,100)==null && !opened);
            Check(SakanaProfile.Authorize(url=>opened=true,()=>false,60)==null && opened);
        }
        static void TestStore(){
            string file=Path.Combine(Path.GetTempPath(),"own-sakana-"+Guid.NewGuid().ToString("N")+".bin");
            try{
                SakanaProfile.Store(file,Marker);
                Check(SakanaProfile.Restore(file)==Marker && !Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(Marker));
                bool blocked=false;
                try{SakanaProfile.Store(file,Marker);}catch(IOException){blocked=true;}
                Check(blocked);
                File.WriteAllBytes(file,Desk.Seal(Marker));
                blocked=false;
                try{SakanaProfile.Restore(file);}catch(FormatException){blocked=true;}
                Check(blocked);
            }finally{if(File.Exists(file))File.Delete(file);}
        }
        [STAThread]
        static void Main(){
            string req=Post(9293,Body);
            Check(Read(req)==200 && Read(Options(9293))==204);
            Check(Read(Post(9293,Body.Replace("example\":true","example\":\"例\"")))==200);
            Check(Read(req.Replace("application/json","application/json; charset=UTF-8"))==200);
            foreach(string invalid in new[]{req.Replace(Origin,""),req.Replace("origin","xxxxxx").Replace("Origin:","Origin :"),
                req.Replace(Origin,Origin+Origin),req.Replace("https://console.sakana.ai","https://console.sakana.ai.invalid"),
                req.Replace("9293","9294"),req.Replace("127.0.0.1","localhost"),req.Replace("POST","GET"),req.Replace("HTTP/1.1","HTTP/1.0"),
                req.Replace("/callback","/callback?token="),req.Replace("application/json","application/xml"),req.Replace("Content-Type:","Content-Encoding: gzip\r\nContent-Type:"),
                req.Replace(Origin,Origin+"Transfer-Encoding: chunked\r\n"),req.Replace(Origin,Origin+"Content-Length: 0\r\n"),req+"x",
                req.Substring(0,req.Length-1),Post(9293,new string('x',65536)),Options(9293).Replace("Method: POST","Method: PUT"),
                Options(9293).Replace("Headers: content-type","Headers: authorization"),Options(9293).Replace(Origin,"")})
                Check(Read(invalid)>=400);
            foreach(string badBody in new[]{Body.Replace(State,"1"),Body.Replace(Marker,""),Body.Replace(Marker,"bad key"),Body+"{}",
                Body.Replace("state","other"),Body.Replace("api_key","other"),Body.Replace("grant","state"),Body.Replace("grant","api_key"),
                Body.Replace("grant","error"),Body.Substring(0,Body.Length-1)+",}","not-json",Body.Replace("\""+Marker+"\"","1234567890123")})
                Check(Read(Post(9293,badBody))>=400);
            TestStore();TestSocket();
            using(var dialog=new SakanaKeyForm()){
                int buttons=0,masked=0;
                foreach(System.Windows.Forms.Control c in dialog.Controls){
                    if(c.Text=="公式ログインで連携" && c.Enabled)buttons++;
                    var input=c as System.Windows.Forms.TextBox;
                    if(input!=null && input.UseSystemPasswordChar && input.Text=="")masked++;
                }
                Check(buttons==1 && masked==1 && !dialog.Changed);
                dialog.WaitForConsole();
                bool canSave=false,canEnter=false,canIssue=false;
                foreach(System.Windows.Forms.Control c in dialog.Controls){
                    if(c.Text=="保存")canSave=c.Enabled;
                    if(c.Text=="公式ログインで連携")canIssue=c.Enabled;
                    if(c is System.Windows.Forms.TextBox)canEnter=c.Enabled;
                }
                Check(canSave && canEnter && !canIssue && !dialog.Changed);
            }
            Console.WriteLine("Sakana login: "+count+" offline checks passed.");
        }
    }
}
