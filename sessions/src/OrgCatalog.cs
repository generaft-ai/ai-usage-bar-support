using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace UsageSessions
{
    // Only public app IDs are configurable here. Sign-in endpoints, redirect
    // URIs, scopes and API destinations are fixed by the installed executable.
    internal static class OrgCatalog
    {
        internal const string Url="https://generaft-ai.github.io/ai-usage-bar-support/sessions/customer/organization/providers-v1.txt";
        const string Modulus="xH8payolvAo6hv7x8/sEpfBFD07IjIM84t87rWuSrd/dO/EctGPWZa0H6oqwjJ4oLcsaQLZYOPcmTnwZ/hvYM7IFNUB/lMRo6/vxKtgkwURitwHfdJ1tCezag+iSC/7FoDAQrvgMDEFnX7y2hs93EbUI39/4nhB5ne+0QIUA63EhAibo4g3nHI22fIdzgM8xpQbY7fj8EAsyymJdfOe4+1vWH4FsR0Tq9B7WqcWgoa1q48R98otp9fISOMpMthN9dvAz5T4mkdJHZeUbj9YlV8Z66eoe6AvUVkA33guG2+P3USG2i3tgOwj3R3lr/f4/Cep434I3N3eFQqyIsWuqbDNHD+33TP76EbaWOInxZgxeD7yjXSNB8RWo8l4u3LmqNzHp0pxKjtwhw/w5O3xaW4LVujguUghIPgV2Of9sQug6TMchWmmoF617QD1Mr8d2V6FLs+dvJMsz7/sck5yybcs6vxbvBqbvAkqploVE/LeGQ+KIaoV/sdEuRZueOktd";
        const string Invalid="接続先の署名または内容を確認できません。公式の最新版をご確認ください。";
        const string Expired="接続情報の有効期間を確認できません。PC の日時と公式の配布状況をご確認ください。";
        const string Offline="接続情報を取得できませんでした。ネットワークを確認して、もう一度お試しください。";
        const int MaxBytes=8192;

        internal static HttpWebRequest Request(){
            // A fresh .NET Framework process can default to SSL3/TLS1.0.
            // Keep modern system defaults, including future TLS versions.
            int protocols=(int)ServicePointManager.SecurityProtocol;
            if(protocols!=0 && (protocols & ~1023)==0)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var request=(HttpWebRequest)WebRequest.Create(Url);
            request.Method="GET";
            request.AllowAutoRedirect=false;
            request.UseDefaultCredentials=false;
            request.Credentials=null;
            request.CookieContainer=null;
            request.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.Headers[HttpRequestHeader.CacheControl]="no-store, no-cache";
            request.Timeout=request.ReadWriteTimeout=10000;
            request.Accept="text/plain";
            return request;
        }
        // Called by the explicit connection action, not the refresh timer.
        internal static OrgCredential Resolve(bool ms,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            byte[] data;
            try{
                var req=Request();
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
                using(timeout.Token.Register(req.Abort)){
                    timeout.CancelAfter(10000);
                    using(var response=(HttpWebResponse)req.GetResponse()){
                        if(response.StatusCode!=HttpStatusCode.OK || response.ResponseUri.AbsoluteUri!=Url ||
                           response.ContentLength>MaxBytes)throw new InvalidDataException();
                        using(var stream=response.GetResponseStream())data=Bytes(stream,timeout.Token);
                    }
                    timeout.Token.ThrowIfCancellationRequested();
                }
            }catch(WebException e){
                if(e.Response!=null)e.Response.Close();
                cancel.ThrowIfCancellationRequested();
                throw new FormatException(Offline);
            }catch{
                cancel.ThrowIfCancellationRequested();
                throw new FormatException(Offline);
            }
            cancel.ThrowIfCancellationRequested();
            return Read(ms,data,DateTime.UtcNow);
        }
        internal static byte[] Bytes(Stream input,CancellationToken cancel){
            var result=new byte[MaxBytes+1];
            int n=0;
            while(n<result.Length){
                cancel.ThrowIfCancellationRequested();
                int size=input.Read(result,n,result.Length-n);
                if(size==0)break;
                n+=size;
            }
            if(n>MaxBytes)throw new InvalidDataException();
            Array.Resize(ref result,n);
            return result;
        }
        internal static OrgCredential Read(bool ms,byte[] data,DateTime utc){
            try{
                using(var rsa=new RSACryptoServiceProvider(new CspParameters(24){
                    Flags=CspProviderFlags.NoPrompt|CspProviderFlags.CreateEphemeralKey})){
                    rsa.PersistKeyInCsp=false;
                    rsa.ImportParameters(new RSAParameters{Modulus=Convert.FromBase64String(Modulus),Exponent=new byte[]{1,0,1}});
                    return Verify(ms,data,utc,rsa);
                }
            }catch(FormatException){throw;}
            catch{throw new FormatException(Invalid);}
        }
        static string Value(string row,string label){
            if(!row.StartsWith(label,StringComparison.Ordinal))throw new FormatException(Invalid);
            return row.Substring(label.Length);
        }
        static DateTime Time(string value){
            DateTime result;
            if(!DateTime.TryParseExact(value,"yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out result))
                throw new FormatException(Invalid);
            return result;
        }
        static OrgCredential Client(bool ms,string id){
            if(id=="pending" || id=="disabled")return null;
            bool pilot=id.StartsWith("pilot:",StringComparison.Ordinal);
            if(pilot)id=id.Substring(6);
            if(id.Length>256 || (ms?id.Length!=36:!Regex.IsMatch(id,@"\A[0-9]+-[0-9A-Za-z_-]+\.apps\.googleusercontent\.com\z")))
                throw new FormatException(Invalid);
            try{OrgOAuth.Validate(ms,id,null);}
            catch(FormatException){throw new FormatException(Invalid);}
            return new OrgCredential{Microsoft=ms,Client=id,Pilot=pilot};
        }
        // Canonical signed content is exactly five printable ASCII lines joined
        // by LF (no final newline). Git may store the descriptor itself as CRLF.
        internal static OrgCredential Verify(bool ms,byte[] data,DateTime utc,RSA rsa){
            if(data==null || data.Length==0 || data.Length>MaxBytes || utc.Kind!=DateTimeKind.Utc)
                throw new FormatException(Invalid);
            foreach(byte b in data)
                if(b!=10 && b!=13 && (b<33 || b>126))throw new FormatException(Invalid);
            string text=Encoding.ASCII.GetString(data).Replace("\r\n","\n");
            if(text.EndsWith("\n",StringComparison.Ordinal))text=text.Substring(0,text.Length-1);
            var rows=text.Split('\n');
            if(rows.Length!=6 || text.Contains("\r") || rows[0]!="AIUsageBar.Sessions.Providers.v1")
                throw new FormatException(Invalid);
            var signature=Value(rows[5],"signature=");
            byte[] bytes;
            try{bytes=Convert.FromBase64String(signature);}
            catch(FormatException){throw new FormatException(Invalid);}
            if(bytes.Length!=rsa.KeySize/8 || Convert.ToBase64String(bytes)!=signature ||
                !rsa.VerifyData(Encoding.ASCII.GetBytes(String.Join("\n",rows,0,5)),bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                throw new FormatException(Invalid);
            var issued=Time(Value(rows[1],"issued="));
            var expires=Time(Value(rows[2],"expires="));
            if(issued-utc>TimeSpan.FromMinutes(5) || utc>=expires || expires<=issued || expires-issued>TimeSpan.FromDays(365))
                throw new FormatException(Expired);
            var microsoft=Client(true,Value(rows[3],"microsoft="));
            var google=Client(false,Value(rows[4],"google="));
            return ms?microsoft:google;
        }
    }
}
