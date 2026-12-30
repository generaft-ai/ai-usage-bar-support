using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace UsageSessions
{
    // Sakana Code 0.2.1 login.rs, providers.json. Console creates a key only
    // after the person authorizes it. No key in the URL or the reply.
    internal static class SakanaProfile
    {
        internal const string ConsoleOrigin="https://console.sakana.ai";
        const string Purpose="Sessions.Sakana.Personal.1\n";
        const int Limit=65536,HeadLimit=16384;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static string State(){
            var bytes=new byte[16];
            using(var r=RandomNumberGenerator.Create())r.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
        }
        static string KeyBody(byte[] data,int start,int size,string state){
            // The framework JSON reader preserves duplicate names but can read
            // adjacent objects. Reject ambiguous envelopes before parsing.
            string s=Utf8.GetString(data,start,size);
            int depth=0;
            bool quoted=false;
            char last='\0';
            for(int i=0;i<s.Length;i++){
                char c=s[i];
                if(quoted){
                    if(c=='\\')i++;
                    else if(c=='"')quoted=false;
                    else if(c<' ')return null;
                    continue;
                }
                if(c==' ' || c=='\r' || c=='\n' || c=='\t')continue;
                if(depth==0 && (last!='\0' || c!='{'))return null;
                if(c=='"')quoted=true;
                if(c=='{' || c=='[')depth++;
                if(c=='}' || c==']'){
                    if(last==',')return null;
                    depth--;
                }
                last=c;
            }
            if(quoted || depth!=0 || last!='}')return null;
            var limits=new XmlDictionaryReaderQuotas{MaxDepth=12,MaxStringContentLength=8192};
            using(var reader=JsonReaderWriterFactory.CreateJsonReader(data,start,size,Utf8,limits,null)){
                var root=XElement.Load(reader);
                if((string)root.Attribute("type")!="object" || root.Element("error")!=null)return null;
                var id=root.Elements("state").SingleOrDefault();
                var key=root.Elements("api_key").SingleOrDefault();
                if(id==null || key==null || (string)id.Attribute("type")!="string" ||
                   (string)key.Attribute("type")!="string" || id.Value!=state || !SakanaLink.Valid(key.Value))return null;
                return key.Value;
            }
        }
        static bool Header(string header,int port,out bool options,out int size){
            options=false;size=0;
            string[] lines=header.Split(new[]{"\r\n"},StringSplitOptions.None);
            if(lines.Length>100)return false;
            options=lines[0]=="OPTIONS /callback HTTP/1.1";
            if(!options && lines[0]!="POST /callback HTTP/1.1")return false;
            var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for(int i=1;i<lines.Length;i++){
                int colon=lines[i].IndexOf(':');
                if(colon<=0 || lines[i].Any(c=>c<' ' || c>126))return false;
                string name=lines[i].Substring(0,colon);
                if(values.ContainsKey(name) || !Regex.IsMatch(name,@"\A[A-Za-z0-9-]+\z"))return false;
                values.Add(name,lines[i].Substring(colon+1).Trim());
            }
            string host,origin,length,type;
            if(!values.TryGetValue("Host",out host) || host!="127.0.0.1:"+port.ToString(Inv) ||
               !values.TryGetValue("Origin",out origin) || origin!=ConsoleOrigin ||
               values.ContainsKey("Transfer-Encoding") || values.ContainsKey("Content-Encoding") ||
               values.ContainsKey("Expect") || values.ContainsKey("Upgrade"))return false;
            if(values.TryGetValue("Content-Length",out length) &&
               !Int32.TryParse(length,NumberStyles.None,Inv,out size))return false;
            if(options){
                string method,headers;
                return size==0 && values.TryGetValue("Access-Control-Request-Method",out method) && method=="POST" &&
                    (!values.TryGetValue("Access-Control-Request-Headers",out headers) ||
                    String.Equals(headers,"content-type",StringComparison.OrdinalIgnoreCase));
            }
            return size>0 && size<=Limit && values.TryGetValue("Content-Type",out type) &&
                Regex.IsMatch(type,@"\A(?:application/json|text/plain)(?:\s*;\s*charset\s*=\s*utf-8)?\z",RegexOptions.IgnoreCase);
        }
        internal static int Parse(Stream input,int port,string state,Func<bool> stop,out string key){
            key=null;
            var data=new byte[Limit];
            try{
                int count=0,end=-1,total=0;
                while(!stop()){
                    int read=input.Read(data,count,end<0?Math.Min(4096,HeadLimit-count):total-count);
                    if(read==0)return 400;
                    int seek=Math.Max(0,count-3);
                    count+=read;
                    if(end<0){
                        for(int i=seek;i+3<count;i++)if(data[i]==13 && data[i+1]==10 && data[i+2]==13 && data[i+3]==10){end=i;break;}
                        if(end<0){
                            if(count>=HeadLimit)return 400;
                            continue;
                        }
                        bool options;int size;
                        if(!Header(Utf8.GetString(data,0,end),port,out options,out size))return 400;
                        end+=4;
                        total=end+size;
                        if(total>Limit || count>total)return 400;
                        if(options)return 204;
                    }
                    if(count==total && !stop()){
                        key=KeyBody(data,end,count-end,state);
                        return key==null?403:200;
                    }
                }
                return 400;
            }catch(Exception){return 400;}
            finally{Array.Clear(data,0,data.Length);}
        }
        static void Respond(NetworkStream stream,int code){
            string label=code==200?"200 OK":code==204?"204 No Content":code==403?"403 Forbidden":"400 Bad Request";
            string cors=code!=200 && code!=204?"":"Access-Control-Allow-Origin: "+ConsoleOrigin+"\r\n"+
                "Access-Control-Allow-Methods: POST, OPTIONS\r\nAccess-Control-Allow-Headers: content-type\r\n"+
                "Access-Control-Allow-Private-Network: true\r\n";
            string body=code==200?"ok":"";
            string length=code==204?"":"Content-Length: "+body.Length.ToString(Inv)+"\r\n";
            byte[] bytes=Encoding.ASCII.GetBytes("HTTP/1.1 "+label+"\r\n"+cors+"Cache-Control: no-store\r\n"+
                "Content-Type: text/plain\r\n"+length+"Connection: close\r\n\r\n"+body);
            try{stream.WriteTimeout=1200;stream.Write(bytes,0,bytes.Length);}catch(IOException){}
        }
        internal static string Authorize(Action<string> open,Func<bool> cancel,int timeout){
            string state=State();
            var listener=new TcpListener(IPAddress.Loopback,0){ExclusiveAddressUse=true};
            try{
                listener.Start(6);
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                var clock=Stopwatch.StartNew();
                Func<bool> stop=()=>cancel() || clock.ElapsedMilliseconds>=timeout;
                if(stop())return null;
                open(ConsoleOrigin+"/cli-auth?port="+port.ToString(Inv)+"&state="+state+"&host=AI%20Usage%20Bar%20Sessions");
                while(!stop()){
                    if(!listener.Pending()){Thread.Sleep(45);continue;}
                    using(var client=listener.AcceptTcpClient()){
                        if(!IPAddress.Loopback.Equals(((IPEndPoint)client.Client.RemoteEndPoint).Address))continue;
                        try{
                            using(var stream=client.GetStream()){
                                stream.ReadTimeout=1200;
                                var connection=Stopwatch.StartNew();
                                string key;
                                int code=Parse(stream,port,state,()=>stop() || connection.ElapsedMilliseconds>=3500,out key);
                                if(stop())return null;
                                Respond(stream,code);
                                if(code==200)return key;
                            }
                        }catch(IOException){}catch(SocketException){}
                    }
                }
            }finally{listener.Stop();}
            return null;
        }
        internal static string Restore(string file){
            var f=new FileInfo(file);
            if(!f.Exists || f.Length<1 || f.Length>12000 ||
               ((f.Attributes|f.Directory.Attributes)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            string data=Desk.Unseal(File.ReadAllBytes(file));
            if(!data.StartsWith(Purpose,StringComparison.Ordinal))throw new FormatException();
            string key=data.Substring(Purpose.Length);
            if(!SakanaLink.Valid(key))throw new FormatException();
            return key;
        }
        internal static void Store(string file,string key){
            if(!SakanaLink.Valid(key) || File.Exists(file))throw new IOException();
            Desk.Write(file,Desk.Seal(Purpose+key));
        }
        internal static List<Quota> Run(ProfileRun p,out string status){
            var none=new List<Quota>();
            status="Sakana の再ログインが必要です";
            if(p.Cancelled)return none;
            string file=Path.Combine(p.Home,"sakana-profile.bin");
            string key;
            if(p.Login){
                if(File.Exists(file))return none;
                status="Sakana での許可を確認できませんでした";
                key=Authorize(url=>p.Open("Sakana の公式画面でキー発行を許可してください。キーは残量照会だけに使い、この PC に暗号化して保存します。",url),
                    ()=>p.Cancelled,300000);
            }else key=Restore(file);
            if(p.Cancelled || !SakanaLink.Valid(key))return none;
            if(SakanaLink.IsPrimary(key)){status="01 とは別の Sakana キーを使ってください";return none;}
            p.Identify(key);
            var values=SakanaUsage.Fetch(key,out status);
            if(p.Cancelled)return none;
            bool balanceOnly=values.Count==0 && status.StartsWith("Sakana API ・ プラン枠は未取得",StringComparison.Ordinal);
            if(p.Login && (values.Count>0 || balanceOnly))Store(file,key);
            if(balanceOnly)p.Connected=true;
            return values;
        }
    }
}
