using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // Google ContentService returns the result on a one-time URL. Only the
    // fixed deployment endpoint receives the POST. Do not retry on an unknown
    // outcome, forward request headers, or attach raw transport exceptions.
    internal static class RelayHttp
    {
        const int Limit=16*1024, TimeoutMs=15000;
        const string Start="https://script.google.com/macros/s/";
        const string Echo="https://script.googleusercontent.com/macros/echo";
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=12};}

        internal static string Deployment(string value)
        {
            if(value!=null && value.Length<=Start.Length+180+5)
            {
                if(value.StartsWith(Start,StringComparison.Ordinal) && value.EndsWith("/exec",StringComparison.Ordinal) &&
                    value.Length>=Start.Length+24+5)
                    value=value.Substring(Start.Length,value.Length-Start.Length-5);
                if(Regex.IsMatch(value,@"\A[A-Za-z0-9_-]{24,180}\z",RegexOptions.CultureInvariant))return value;
            }
            throw new FormatException("Google Apps Script のデプロイ ID またはウェブアプリの実行 URL を確認してください。");
        }

        internal static bool ValidRedirect(Uri u)
        {
            if(u==null || !u.IsAbsoluteUri || u.OriginalString.Length>4096 ||
                u.Scheme!=Uri.UriSchemeHttps || u.Host!="script.googleusercontent.com" || u.Port!=443 ||
                u.UserInfo!="" || u.Fragment!="" || u.AbsolutePath!="/macros/echo")return false;
            string raw=u.OriginalString;
            return (raw==Echo || raw.StartsWith(Echo+"?",StringComparison.Ordinal)) &&
                !Regex.IsMatch(raw,@"[^\x21-\x7e]|[\\#]|%(?![A-Fa-f0-9]{2})");
        }

        sealed class Failure:InvalidOperationException
        {
            internal Failure(string message):base(message){}
        }
        internal static string SafeMessage(Exception e){
            return e is Failure?e.Message:"連携を確認できません。設定や入力内容、通信状態をご確認ください。再送前に送信履歴を確認してください。";
        }
        internal static bool Expired(Exception e){return e is Failure && e.Message==Error("expired").Message;}
        static Failure Error(string code)
        {
            switch(code)
            {
                case "invalid":return new Failure("招待情報や共有設定が正しくありません。登録内容を確認してください。");
                case "expired":return new Failure("招待または共有の期限が切れました。新しい招待が必要です。");
                case "quota":return new Failure("Google の利用上限に達しました。時間をおいてから確認してください。");
                case "busy":return new Failure("連携先が混み合っています。少し待ってから確認してください。");
                case "mail":return new Failure("招待メールの送信を確認できません。宛先と Google のメール送信権限を確認してください。");
                case "full":return new Failure("連携先の保存上限に達しました。不要な招待や共有を整理してください。");
                case "claimed":return new Failure("この招待は既に使用されています。登録済みの端末を確認してください。");
                default:return new Failure("連携先から正常な応答を確認できません。デプロイ先とアクセス設定を確認してください。");
            }
        }

        internal static byte[] Encode(object payload)
        {
            try
            {
                if(payload==null)throw new FormatException();
                var bytes=Utf8.GetBytes(Json().Serialize(payload));
                if(bytes.Length>Limit)throw new FormatException();
                return bytes;
            }
            catch(Exception){throw new InvalidOperationException("送信する内容が大きすぎるか形式が正しくありません。共有の対象を確認してください。");}
        }

        internal static Dictionary<string,object> Decode(Stream input)
        {
            Dictionary<string,object> result;
            try
            {
                var bytes=new byte[Limit+1];
                int length=0;
                while(length<bytes.Length)
                {
                    int n=input.Read(bytes,length,bytes.Length-length);
                    if(n==0)break;
                    length+=n;
                }
                if(length==0 || length>Limit)throw new FormatException();
                string json=Utf8.GetString(bytes,0,length).TrimStart('\uFEFF').Trim();
                if(!json.StartsWith("{",StringComparison.Ordinal) || !json.EndsWith("}",StringComparison.Ordinal))throw new FormatException();
                result=Json().DeserializeObject(json) as Dictionary<string,object>;
            }
            catch(Exception){throw Error(null);}
            object ok,reason;
            if(result==null || !result.TryGetValue("ok",out ok) || !(ok is bool))throw Error(null);
            if((bool)ok)return result;
            if(!result.TryGetValue("error",out reason))result.TryGetValue("code",out reason);
            throw Error(reason as string);
        }

        static HttpWebRequest Request(Uri uri,byte[] body)
        {
            var r=WebRequest.CreateHttp(uri);
            r.Proxy=null;
            r.CookieContainer=null;
            r.AllowAutoRedirect=false;
            r.PreAuthenticate=false;
            r.UseDefaultCredentials=false;
            r.Credentials=null;
            r.KeepAlive=false;
            r.AllowWriteStreamBuffering=false;
            r.AutomaticDecompression=DecompressionMethods.None;
            r.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            r.MaximumResponseHeadersLength=16;
            r.Timeout=TimeoutMs;
            r.ReadWriteTimeout=8000;
            r.Method=body==null?"GET":"POST";
            if(body!=null)
            {
                r.ContentType="application/json; charset=utf-8";
                r.ContentLength=body.Length;
            }
            return r;
        }

        internal static Dictionary<string,object> Post(string deployment,object payload)
        {
            var uri=new Uri(Start+Deployment(deployment)+"/exec");
            byte[] body=Encode(payload);
            try
            {
                for(int hop=0;hop<2;hop++)
                {
                    var request=Request(uri,hop==0?body:null);
                    // Also bound slow responses which never trigger a per-read timeout.
                    using(var timer=new Timer(_=>request.Abort(),null,TimeoutMs,Timeout.Infinite))
                    {
                        if(hop==0)
                            using(var stream=request.GetRequestStream())stream.Write(body,0,body.Length);
                        using(var response=(HttpWebResponse)request.GetResponse())
                        {
                            int status=(int)response.StatusCode;
                            if(hop==0 && (status==302 || status==303))
                            {
                                Uri redirect;
                                if(!Uri.TryCreate(response.Headers[HttpResponseHeader.Location],UriKind.Absolute,out redirect) ||
                                    !ValidRedirect(redirect))throw new FormatException();
                                uri=redirect;
                                continue;
                            }
                            var type=(response.ContentType??"").Split(';')[0].Trim().ToLowerInvariant();
                            if(status!=200 || (type!="application/json" && type!="text/plain") ||
                                response.ContentLength>Limit || !String.IsNullOrEmpty(response.ContentEncoding))throw new FormatException();
                            using(var stream=response.GetResponseStream())return Decode(stream);
                        }
                    }
                }
            }
            catch(WebException e)
            {
                using(var response=e.Response as HttpWebResponse)
                {
                    if(response!=null && (int)response.StatusCode==429)throw Error("quota");
                    if(response!=null && (int)response.StatusCode==503)throw Error("busy");
                }
                throw new InvalidOperationException("連携先からの応答を確認できません。ネットワークと公開設定を確認し、再送前に送信状況をご確認ください。");
            }
            catch(Failure){throw;}
            catch(Exception){throw Error(null);}
            finally{Array.Clear(body,0,body.Length);}
            throw Error(null);
        }
    }
}
