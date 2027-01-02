using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // One object per explicit "New conversation". No background generation,
    // automatic retries, tool calls, or reuse of a previous consent.
    internal sealed class SakanaConversation
    {
        readonly Guid id=Guid.NewGuid();
        readonly bool external;
        readonly List<object> messages=new List<object>();
        string owner,readyFor;
        bool test;
        int active;
        internal string Error {get;private set;}
        internal int Turns {get{return messages.Count/2;}}
        readonly Func<string> current;
        readonly Func<string,bool> check;
        readonly Func<string,byte[],string> post;

        internal SakanaConversation():this(false){}
        internal SakanaConversation(bool fromClient):this(SakanaLink.Active01,SakanaUsage.CheckSubscription,Post){external=fromClient;}
        internal SakanaConversation(Func<string> account,Func<string,bool> eligible,Func<string,byte[],string> send){
            current=account;check=eligible;post=send;
        }
        string Fail(string reason){Error=reason;return null;}
        internal bool Ready()
        {
            readyFor=null;Error="";
            try{
                string who=SakanaApiLog.Identity(current());
                if(owner!=null && who!=owner)throw new InvalidDataException();
                readyFor=who;
                return true;
            }catch{
                Error=owner==null?"「AI をつなぐ」で Sakana 01 の接続を確認してください。":
                    "Sakana 01 の接続が変わりました。「新しい会話」で始めてください。";
                return false;
            }
        }
        internal string Send(string prompt,bool verification)
        {
            if(Interlocked.Exchange(ref active,1)!=0)return null;
            bool submitted=false;
            try{
                string approved=Interlocked.Exchange(ref readyFor,null);
                Error="";
                if(approved==null)return Fail("送信先をもう一度確認してください。");
                if(Turns>=8 || (Turns>0 && test!=verification))return Fail("新しい会話で始めてください。");
                if(String.IsNullOrWhiteSpace(prompt) || prompt.Length>2000 || Route.Guard(prompt)!="")
                    return Fail("個人情報や秘密を含まない 2,000 文字以内の質問にしてください。");
                string key=current();
                if(SakanaApiLog.Identity(key)!=approved || (owner!=null && approved!=owner))
                    return Fail("送信先が変わったため送信しませんでした。");
                var input=new {role="user",content=prompt};
                var outgoing=new List<object>(messages){input};
                var json=new JavaScriptSerializer().Serialize(new{model="fugu",messages=outgoing,stream=false,
                    max_completion_tokens=verification?512:2048});
                var body=Encoding.UTF8.GetBytes(json);
                if(body.Length>65536)return Fail("会話が長くなりました。新しい会話で始めてください。");
                SakanaApiLog.CheckStorage();
                if(!check(key))return Fail("契約枠か残量を確認できないか、残りが 5% 未満です。送信していません。");
                if(key!=current())return Fail("送信先が変わったため送信しませんでした。");
                submitted=true;
                string answer=post(key,body);
                if(String.IsNullOrWhiteSpace(answer))return Fail("回答を確認できません。再送していません。利用枠が消費された可能性があります。");
                if(answer.Length>8000)answer=answer.Substring(0,Char.IsHighSurrogate(answer[7980])?7980:7981)+"（以降は省略）";
                owner=approved;test=verification;
                messages.Add(input);messages.Add(new{role="assistant",content=answer});
                try{SakanaApiLog.Save(owner,id,DateTime.UtcNow,test,external);}
                catch{Error="回答は届きましたが、件数を保存できませんでした。再送せず PC の空き容量を確認してください。";}
                return answer;
            }catch{
                return Fail(submitted?"通信結果が不明です。再送はしていません。利用枠が消費された可能性があります。":
                    "送信の準備ができませんでした。接続先と PC の保存先を確認してください。");
            }finally{Interlocked.Exchange(ref active,0);}
        }
        static string Post(string key,byte[] body)
        {
            var req=WebRequest.CreateHttp(SakanaDispatch.Endpoint);
            req.Method="POST";req.Proxy=null;req.AllowAutoRedirect=false;req.UseDefaultCredentials=false;
            req.CookieContainer=null;req.KeepAlive=false;req.AllowWriteStreamBuffering=false;
            req.ContentType="application/json";req.Accept="application/json";req.ContentLength=body.Length;
            req.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            req.Timeout=120000;req.ReadWriteTimeout=120000;
            req.Headers[HttpRequestHeader.Authorization]="Bearer "+key;
            using(var timer=new Timer(_=>req.Abort(),null,120000,Timeout.Infinite)){
                try{
                    using(var output=req.GetRequestStream())output.Write(body,0,body.Length);
                    using(var rsp=(HttpWebResponse)req.GetResponse()){
                        if(rsp.StatusCode!=HttpStatusCode.OK || rsp.ResponseUri.AbsoluteUri!=SakanaDispatch.Endpoint ||
                           !String.Equals((rsp.ContentType??"").Split(';')[0].Trim(),"application/json",StringComparison.OrdinalIgnoreCase) ||
                           rsp.ContentLength>1048576)throw new InvalidDataException();
                        using(var input=rsp.GetResponseStream())
                        using(var buf=new MemoryStream()){
                            int n;byte[] bytes=new byte[8192];
                            while((n=input.Read(bytes,0,bytes.Length))>0){
                                if(buf.Length+n>1048576)throw new InvalidDataException();
                                buf.Write(bytes,0,n);
                            }
                            return SakanaDispatch.Parse(new UTF8Encoding(false,true).GetString(buf.ToArray()));
                        }
                    }
                }catch(WebException ex){if(ex.Response!=null)ex.Response.Dispose();throw;}
            }
        }
    }
}
