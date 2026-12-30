using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal sealed class OrgGrant
    {
        internal string AccessToken,RefreshToken;
    }

    internal sealed class OrgSignInRequiredException:FormatException
    {
        internal OrgSignInRequiredException():base("会社のログインまたは許可の更新が必要です。管理者アカウントで再接続してください。"){}
    }

    // Native application flow. Endpoints are constants, never read from a downloaded JSON file.
    // https://learn.microsoft.com/entra/identity-platform/v2-oauth2-auth-code-flow
    // https://developers.google.com/identity/protocols/oauth2/native-app
    internal static class OrgOAuth
    {
        const string GraphScope="https://graph.microsoft.com/Reports.Read.All";
        const string GoogleScopes="https://www.googleapis.com/auth/admin.reports.audit.readonly https://www.googleapis.com/auth/admin.directory.user.readonly";
        const string Failed="認証サービスと通信できませんでした。ネットワークをご確認のうえ、後でもう一度お試しください。";
        const string Invalid="認証サービスから有効な応答が届きませんでした。管理者にアプリ登録と権限をご確認ください。";
        const int Limit=65536;
        static bool Safe(string value,int max=16384){
            return !String.IsNullOrEmpty(value) && value.Length<=max && value.All(c=>c>=33 && c<=126);
        }
        static bool Id(string s){
            Guid g;
            return s.Length==36 && Guid.TryParseExact(s,"D",out g) && g!=Guid.Empty;
        }
        internal static void Validate(bool ms,string clientId,string clientSecret){
            if(ms){
                var ids=(clientId??"").Split('/');
                if(ids.Length>2 || !ids.All(Id) || !String.IsNullOrEmpty(clientSecret))
                    throw new FormatException("Microsoft のアプリケーション ID を確認してください。単一テナントは「テナント ID/アプリケーション ID」です。シークレットは不要です。");
            }else if(!Safe(clientId,256) || !Regex.IsMatch(clientId,@"\A[0-9A-Za-z_-]+\.apps\.googleusercontent\.com\z") ||
                     (!String.IsNullOrEmpty(clientSecret) && !Safe(clientSecret,512)))
                throw new FormatException("Google のデスクトップ用 OAuth クライアントの設定を確認してください。");
        }
        static string Entra(string id){
            return "https://login.microsoftonline.com/"+(id.Contains("/")?id.Split('/')[0]:"organizations")+"/oauth2/v2.0/";
        }
        static string Escape(string s){return Uri.EscapeDataString(s);}
        static string Base64Url(byte[] value){return Convert.ToBase64String(value).TrimEnd('=').Replace('/','_').Replace('+','-');}
        static string RandomValue(){
            var data=new byte[32];
            using(var rng=RandomNumberGenerator.Create())rng.GetBytes(data);
            return Base64Url(data);
        }
        internal static string Challenge(string verifier){
            using(var h=SHA256.Create())return Base64Url(h.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }
        static string Scopes(bool ms){return ms?GraphScope+" offline_access":GoogleScopes;}

        internal static OrgGrant Login(bool ms,string clientId,string clientSecret,CancellationToken cancel){
            return Authorize(ms,clientId,clientSecret,cancel,
                url=>{using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}},
                Exchange);
        }
        internal static OrgGrant Authorize(bool ms,string id,string secret,CancellationToken cancel,
            Action<string> open,Func<bool,string,string,string,CancellationToken,OrgGrant> exchange)
        {
            cancel.ThrowIfCancellationRequested();
            Validate(ms,id,secret);
            string state=RandomValue(),verifier=RandomValue(),redirect,code;
            var listener=new TcpListener(IPAddress.Loopback,0){ExclusiveAddressUse=true};
            try{
                listener.Start(4);
                string host=(ms?"localhost":"127.0.0.1")+":"+((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
                redirect="http://"+host+"/";
                var url=(ms?Entra(id)+"authorize":"https://accounts.google.com/o/oauth2/v2/auth")+
                    "?response_type=code&client_id="+Escape(id.Split('/').Last())+"&redirect_uri="+Escape(redirect)+
                    "&scope="+Escape(Scopes(ms))+"&state="+state+"&code_challenge_method=S256&code_challenge="+Challenge(verifier)+
                    (ms?"&response_mode=query&prompt=select_account":"&access_type=offline&prompt=consent%20select_account&hd=%2A");
                try{open(url);}catch{throw new FormatException("会社のブラウザーを開けません。既定のブラウザーを確認してください。");}
                code=Wait(listener,host,state,cancel);
            }catch(SocketException){cancel.ThrowIfCancellationRequested();throw new FormatException("この PC でログインの応答を受け取れません。管理者にご確認ください。");}
            finally{listener.Stop();}
            cancel.ThrowIfCancellationRequested();
            string body=Client(ms,id,secret)+"&grant_type=authorization_code&redirect_uri="+Escape(redirect)+
                "&code_verifier="+verifier+"&code="+Escape(code);
            return exchange(ms,id,body,null,cancel);
        }
        static string Client(bool ms,string id,string secret){
            return "client_id="+Escape(id.Split('/').Last())+(ms?"&scope="+Escape(Scopes(true)):
                String.IsNullOrEmpty(secret)?"":"&client_secret="+Escape(secret));
        }
        internal static OrgGrant Refresh(bool ms,string clientId,string clientSecret,string refreshToken,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            Validate(ms,clientId,clientSecret);
            if(!Safe(refreshToken))throw new OrgSignInRequiredException();
            string body=Client(ms,clientId,clientSecret)+"&grant_type=refresh_token&refresh_token="+Escape(refreshToken);
            return Exchange(ms,clientId,body,refreshToken,cancel);
        }

        // Only the callback on our ephemeral port, with the expected Host and one matching state, can finish sign-in.
        internal static string Callback(string request,string host,string state){
            if(String.IsNullOrEmpty(request) || request.Length>32768 || !request.EndsWith("\r\n\r\n",StringComparison.Ordinal))return null;
            string[] lines=request.Split(new[]{"\r\n"},StringSplitOptions.None);
            string[] first=lines[0].Split(' ');
            if(first.Length!=3 || first[0]!="GET" || !first[1].StartsWith("/?",StringComparison.Ordinal) ||
               first[2]!="HTTP/1.1" || first[1].Contains("#"))return null;
            var headers=lines.Where(s=>s.StartsWith("Host:",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(headers.Length!=1 || !String.Equals(headers[0].Substring(5).Trim(),host,StringComparison.OrdinalIgnoreCase))return null;
            var query=HttpUtility.ParseQueryString(first[1].Substring(2));
            if(query.GetValues("state")==null || query.GetValues("state").Length!=1 || query["state"]!=state)return null;
            if(query["error"]!=null)return "";
            string[] codes=query.GetValues("code");
            return codes!=null && codes.Length==1 && Safe(codes[0])?codes[0]:null;
        }

        static string Wait(TcpListener listener,string host,string state,CancellationToken cancel){
            var watch=Stopwatch.StartNew();
            while(watch.Elapsed.TotalMinutes<5){
                cancel.ThrowIfCancellationRequested();
                if(!listener.Pending()){cancel.WaitHandle.WaitOne(75);continue;}
                using(var client=listener.AcceptTcpClient()){
                    client.ReceiveTimeout=client.SendTimeout=1500;
                    using(var stream=client.GetStream())
                    using(cancel.Register(client.Close)){
                        string code=null;
                        try{
                            var data=new byte[32768];
                            int used=0;
                            var started=watch.ElapsedMilliseconds;
                            while(used<data.Length && watch.ElapsedMilliseconds-started<2500){
                                int n=stream.Read(data,used,data.Length-used);
                                if(n==0)break;
                                used+=n;
                                if(used<4 || data[used-4]!=13 || data[used-3]!=10 || data[used-2]!=13 || data[used-1]!=10)continue;
                                code=Callback(Encoding.ASCII.GetString(data,0,used),host,state);
                                break;
                            }
                            // Do not echo request data, load third-party resources or claim success before token exchange.
                            string message=code==null?"この画面は閉じてください。":"AI Usage Bar Sessions に戻って結果をご確認ください。このタブは閉じられます。";
                            var output=Encoding.UTF8.GetBytes("HTTP/1.1 "+(code==null?"400 Bad Request":"200 OK")+"\r\n"+
                                "Content-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; frame-ancestors 'none'\r\n"+
                                "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n"+message);
                            stream.Write(output,0,output.Length);
                        }catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){}catch(HttpException){}
                        cancel.ThrowIfCancellationRequested();
                        if(code=="")throw new FormatException("ログインがキャンセルされたか、許可が得られませんでした。会社の管理者にご確認ください。");
                        if(code!=null)return code;
                    }
                }
            }
            throw new FormatException("5 分以内にログインが完了しませんでした。もう一度お試しください。");
        }

        internal static HttpWebRequest Request(bool ms,string id){
            Validate(ms,id,null);
            int protocols=(int)ServicePointManager.SecurityProtocol;
            if(protocols!=0 && (protocols & ~1023)==0)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var req=(HttpWebRequest)WebRequest.Create(ms?Entra(id)+"token":"https://oauth2.googleapis.com/token");
            req.Method="POST";
            req.Accept="application/json";
            req.ContentType="application/x-www-form-urlencoded";
            req.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            req.UseDefaultCredentials=false;
            req.AllowAutoRedirect=false;
            req.KeepAlive=false;
            req.Timeout=req.ReadWriteTimeout=30000;
            return req;
        }
        static string Read(HttpWebResponse response){
            if(response.ContentLength>Limit)throw new FormatException(Invalid);
            using(var stream=response.GetResponseStream()){
                var bytes=new byte[Limit+1];
                try{
                    int used=0,n;
                    while((n=stream.Read(bytes,used,bytes.Length-used))>0){
                        used+=n;
                        if(used>Limit)throw new FormatException(Invalid);
                    }
                    return new UTF8Encoding(false,true).GetString(bytes,0,used);
                }finally{Array.Clear(bytes,0,bytes.Length);}
            }
        }
        static OrgGrant Exchange(bool ms,string id,string body,string previous,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            var req=Request(ms,id);
            var data=Encoding.ASCII.GetBytes(body);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using(timeout.Token.Register(req.Abort)){
                timeout.CancelAfter(req.Timeout);
                try{
                    req.ContentLength=data.Length;
                    using(var output=req.GetRequestStream())output.Write(data,0,data.Length);
                    HttpWebResponse response;
                    try{response=(HttpWebResponse)req.GetResponse();}
                    catch(WebException error){
                        response=error.Response as HttpWebResponse;
                        if(response==null)throw;
                    }
                    using(response){
                        int status=(int)response.StatusCode;
                        if(status!=200 && status!=400 && status!=401 && status!=403)throw new FormatException(Failed);
                        string json=Read(response);
                        cancel.ThrowIfCancellationRequested();
                        return Parse(ms,status,json,previous);
                    }
                }catch(FormatException){throw;}
                catch{cancel.ThrowIfCancellationRequested();throw new FormatException(Failed);}
                finally{Array.Clear(data,0,data.Length);}
            }
        }
        internal static OrgGrant Parse(bool ms,int status,string json,string previous){
            Dictionary<string,object> result;
            try{result=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=8}.DeserializeObject(json) as Dictionary<string,object>;}
            catch{throw new FormatException(Invalid);}
            if(result==null)throw new FormatException(Invalid);
            Func<string,string> get=key=>result.ContainsKey(key)?result[key] as string:null;
            if(status!=200 || result.ContainsKey("error")){
                switch(get("error")){
                    case "invalid_grant":case "interaction_required":case "login_required":
                    case "consent_required":case "access_denied":
                        throw new OrgSignInRequiredException();
                    case "invalid_request":
                        throw new FormatException("認証リクエストが受理されませんでした。接続設定をアプリの提供者または社内の IT 担当者にご確認ください。");
                    case "invalid_scope":case "invalid_client":case "unauthorized_client":
                        throw new FormatException("認証アプリの登録、権限と管理者の同意をご確認ください。");
                    default:throw new FormatException(Failed);
                }
            }
            // OAuth permits omission of scope if it matches the request. Reject partial consent.
            if(result.ContainsKey("scope")){
                var granted=(get("scope")??"").Split(' ');
                if(ms?!granted.Any(s=>String.Equals(s,GraphScope,StringComparison.OrdinalIgnoreCase) ||
                       String.Equals(s,"Reports.Read.All",StringComparison.OrdinalIgnoreCase)):
                   !GoogleScopes.Split(' ').All(s=>granted.Contains(s)))
                    throw new OrgSignInRequiredException();
            }
            string access=get("access_token"),refresh=result.ContainsKey("refresh_token")?get("refresh_token"):previous;
            if(!String.Equals(get("token_type"),"Bearer",StringComparison.OrdinalIgnoreCase) || !Safe(access))
                throw new FormatException(Invalid);
            if(!Safe(refresh))throw new OrgSignInRequiredException();
            return new OrgGrant{AccessToken=access,RefreshToken=refresh};
        }
    }
}
