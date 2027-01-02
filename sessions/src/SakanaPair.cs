using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // A single explicitly opened, short lived loopback pairing. This is not a
    // generic HTTP proxy. Only a reviewed user question can reach Fugu.
    internal sealed class SakanaPair:IDisposable
    {
        readonly TcpListener listener;
        readonly Timer expiration;
        readonly string host;
        readonly object gate=new object();
        readonly SakanaConversation conversation;
        readonly DateTime expires;
        TcpClient active;
        bool stopped,receiving,submitted;
        string prompt;
        internal string Code {get;private set;}
        internal string BaseUrl {get{return "http://"+host+"/v1";}}
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{RecursionLimit=8,MaxJsonLength=16384};}

        internal SakanaPair():this(new SakanaConversation(true)){}
        internal SakanaPair(SakanaConversation chat){
            conversation=chat;
            var bytes=new byte[32];
            using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
            Code="local-"+BitConverter.ToString(bytes).Replace("-","");
            listener=new TcpListener(IPAddress.Loopback,0);
            listener.ExclusiveAddressUse=true;
            listener.Start(4);
            host="127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
            expires=DateTime.UtcNow.AddMinutes(5);
            expiration=new Timer(_=>Dispose(),null,300000,Timeout.Infinite);
        }
        static string Line(NetworkStream input,ref int limit){
            var b=new StringBuilder();
            while(--limit>0){
                int c=input.ReadByte();
                if(c==13 && input.ReadByte()==10)return b.ToString();
                if(c<32 || c>126)break;
                b.Append((char)c);
            }
            throw new InvalidDataException();
        }
        static void Reply(TcpClient client,int status,object value){
            var s=client.GetStream();
            byte[] bytes=Utf8.GetBytes(Json().Serialize(value));
            byte[] header=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+(status==200?" OK":" Error")+
                "\r\nContent-Type: application/json; charset=utf-8\r\nConnection: close\r\nCache-Control: no-store\r\nContent-Length: "+
                bytes.Length+"\r\n\r\n");
            s.Write(header,0,header.Length);s.Write(bytes,0,bytes.Length);
        }
        internal static string Question(string raw){
            var obj=Json().DeserializeObject(raw) as Map;
            if(obj==null || (Feeds.Get(obj,"model") as string)!="fugu" ||
                (obj.ContainsKey("stream") && !Object.Equals(obj["stream"],false)) ||
                obj.Keys.Any(k=>k!="model" && k!="messages" && k!="stream"))return null;
            var a=Feeds.Get(obj,"messages") as object[];
            if(a==null || a.Length!=1)return null;
            var m=a[0] as Map;
            if(m==null || m.Count!=2 || (Feeds.Get(m,"role") as string)!="user")return null;
            var question=Feeds.Get(m,"content") as string;
            if(String.IsNullOrWhiteSpace(question) || question.Length>2000 || question.Any(c=>
                (Char.IsControl(c) && c!='\n' && c!='\r' && c!='\t') ||
                Char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format) ||
                Route.Guard(question)!="")return null;
            return question;
        }
        string Read(TcpClient client){
            client.ReceiveTimeout=4500;client.SendTimeout=4500;
            var input=client.GetStream();
            int limit=12288;
            var request=Line(input,ref limit);
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for(;;){
                var line=Line(input,ref limit);if(line.Length==0)break;
                int at=line.IndexOf(':');
                if(at<=0 || headers.Count>60)throw new InvalidDataException();
                headers.Add(line.Substring(0,at).Trim(),line.Substring(at+1).Trim());
            }
            string address,auth,ct,len;int n;
            if(!headers.TryGetValue("Host",out address) || address!=host ||
               headers.ContainsKey("Origin") || headers.ContainsKey("Transfer-Encoding") ||
               headers.ContainsKey("Content-Encoding") || headers.ContainsKey("Expect") ||
               !headers.TryGetValue("Authorization",out auth) || auth!="Bearer "+Code)throw new InvalidDataException();
            if(request=="GET /v1/models HTTP/1.1"){
                Reply(client,200,new {@object="list",data=new[]{new {id="fugu",@object="model",owned_by="sakana"}}});
                return null;
            }
            if(request!="POST /v1/chat/completions HTTP/1.1" ||
               !headers.TryGetValue("Content-Type",out ct) ||
               !String.Equals(ct.Split(';')[0].Trim(),"application/json",StringComparison.OrdinalIgnoreCase) ||
               !headers.TryGetValue("Content-Length",out len) ||
               !Int32.TryParse(len,System.Globalization.NumberStyles.None,Activity.Iso,out n) || n<2 || n>16384)
                throw new InvalidDataException();
            var b=new byte[n];
            for(int at=0;at<n;){
                int got=input.Read(b,at,n-at);if(got<1)throw new EndOfStreamException();
                at+=got;
            }
            var q=Question(Utf8.GetString(b));
            if(q==null)throw new InvalidDataException();
            return q;
        }
        internal Task<string> Receive(){
            lock(gate){
                if(stopped || receiving)throw new InvalidOperationException();
                receiving=true;
            }
            return Task.Run((Func<string>)WaitForQuestion);
        }
        string WaitForQuestion(){
            for(int i=0;i<20;i++){
                TcpClient client=listener.AcceptTcpClient();
                lock(gate){
                    if(stopped){client.Close();throw new IOException();}
                    active=client;
                }
                string q=null;
                try{q=Read(client);}
                catch(Exception){
                    try{Reply(client,400,new {error=new {message="Unsupported or unauthorized request"}});}catch{}
                }
                if(q==null){client.Close();continue;}
                lock(gate){
                    listener.Stop();
                    if(stopped || !conversation.Ready()){client.Close();throw new IOException();}
                    prompt=q;
                    return prompt;
                }
            }
            Dispose();throw new IOException();
        }
        internal string Send(bool verification){
            string reviewed;TcpClient caller;
            lock(gate){
                if(stopped || submitted || String.IsNullOrEmpty(prompt) || DateTime.UtcNow>=expires)
                    return "接続が終了したため送信しませんでした。";
                caller=active;
                if(caller.Client.Poll(0,SelectMode.SelectRead))throw new IOException();
                submitted=true;
                reviewed=prompt;
            }
            try{
                string answer=conversation.Send(reviewed,verification);
                if(answer==null){
                    try{Reply(caller,502,new {error=new {message="No confirmed reply"}});}catch{}
                    return conversation.Error;
                }
                var value=new {id="chatcmpl-"+Guid.NewGuid().ToString("N"),@object="chat.completion",model="fugu",
                    created=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    choices=new[]{new {index=0,finish_reason="stop",message=new {role="assistant",content=answer}}}};
                try{Reply(caller,200,value);}
                catch{return "回答が届きましたが、外部アプリに返せませんでした。再送する前にご確認ください。";}
                return String.IsNullOrEmpty(conversation.Error)?"外部アプリに回答を返し、会話を 1 件記録しました。":conversation.Error;
            }finally{Dispose();}
        }
        public void Dispose(){
            lock(gate){
                if(stopped)return;
                stopped=true;prompt=null;Code="";
                expiration.Dispose();
                listener.Stop();
                if(active!=null)active.Close();
            }
        }
    }
}
