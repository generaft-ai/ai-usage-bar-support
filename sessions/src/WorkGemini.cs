using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    internal sealed class WorkGeminiException:Exception
    {
        internal WorkGeminiException(string message):base(message){}
    }

    internal sealed class WorkGeminiAnswer
    {
        internal string Text;
        internal int? Tokens;
        internal bool Truncated;
    }

    // One-shot Developer API requests. No stored keys, shared cookies, chat history or tools.
    // https://aistudio.google.com/api-reference/models/list-models
    // https://aistudio.google.com/api-reference/generate-content/generate-content
    internal static class WorkGemini
    {
        const string Models="https://generativelanguage.googleapis.com/v1beta/models";
        const int MaxBytes=2097152;
        const int MaxPages=8;
        const int OutputTokens=4096;
        const string InvalidResponse="Gemini API の応答を確認できませんでした。結果と利用状況を Google 側で確認してください。";
        static readonly Encoding Utf8=new UTF8Encoding(false,true);

        // Require an explicit text family, not a moving alias, preview, image, TTS or Live ID.
        static bool TextModel(string name)
        {
            return name!=null && name.Length<=80 && Regex.IsMatch(name,
                @"\Agemini-(?:[0-9]{1,2}(?:\.[0-9]{1,2})?-(?:pro|flash(?:-lite)?|carbon|neon)|helium)(?:-[0-9]{3})?\z");
        }
        static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=32};}
        static object Field(Map map,string key)
        {
            object value;
            return map!=null && map.TryGetValue(key,out value)?value:null;
        }
        static Map Parse(string json)
        {
            try{
                var map=Json().DeserializeObject(json) as Map;
                if(map!=null && !map.ContainsKey("error"))return map;
            }catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}
            throw new WorkGeminiException(InvalidResponse);
        }
        internal static string[] ListModels(string key,CancellationToken token)
        {
            return ReadModels(page=>Send(Request(key,null,page),null,token),token);
        }
        internal static string[] ReadModels(Func<string,string> read,CancellationToken token)
        {
            string page=null;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            var ids=new List<string>();
            do{
                token.ThrowIfCancellationRequested();
                var data=Parse(read(page));
                token.ThrowIfCancellationRequested();
                var models=Field(data,"models") as object[];
                if(models!=null)foreach(var entry in models){
                    var row=entry as Map;
                    var resource=Field(row,"name") as string;
                    var methods=Field(row,"supportedGenerationMethods") as object[];
                    if(resource==null || !resource.StartsWith("models/",StringComparison.Ordinal) ||
                        methods==null || !methods.Contains("generateContent"))continue;
                    if(row.ContainsKey("modelStage") && Field(row,"modelStage") as string!="STABLE")continue;
                    var id=resource.Substring(7);
                    if(TextModel(id))ids.Add(id);
                }
                page=Field(data,"nextPageToken") as string;
                if(String.IsNullOrEmpty(page))break;
                if(page.Length>2048 || !seen.Add(page) || seen.Count>=MaxPages)
                    throw new WorkGeminiException(InvalidResponse);
            }while(true);
            if(ids.Count==0)throw new WorkGeminiException("このキーで選べる文章用の Gemini モデルが見つかりません。利用できるモデルを管理者に確認してください。");
            return ids.Distinct(StringComparer.Ordinal).ToArray();
        }
        internal static WorkGeminiAnswer Ask(string key,string model,string prompt,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(!TextModel(model))throw new WorkGeminiException("一覧から Gemini のモデルを選び直してください。");
            var req=Request(key,model,null);
            if(prompt!=null && prompt.Contains(key))
                throw new WorkGeminiException("質問に API キーを含めることはできません。");
            var data=Send(req,Body(prompt),token);
            token.ThrowIfCancellationRequested();
            var answer=Answer(data);
            if(answer.Text.Contains(key))throw new WorkGeminiException(InvalidResponse);
            return answer;
        }
        internal static byte[] Body(string prompt)
        {
            if(String.IsNullOrWhiteSpace(prompt) || prompt.Length>8000)
                throw new WorkGeminiException("質問を 1～8,000 文字で入力してください。");
            try{
                return Utf8.GetBytes(Json().Serialize(new{
                    contents=new[]{new{role="user",parts=new[]{new{text=prompt}}}},
                    generationConfig=new{maxOutputTokens=OutputTokens}
                }));
            }catch(EncoderFallbackException){throw new WorkGeminiException("質問に送信できない文字が含まれています。");}
        }
        internal static WorkGeminiAnswer Answer(string json)
        {
            var root=Parse(json);
            if(Field(Field(root,"promptFeedback") as Map,"blockReason")!=null)
                throw new WorkGeminiException("Gemini がこの質問への回答を見送りました。質問の内容をご確認ください。");
            var candidates=Field(root,"candidates") as object[];
            var first=candidates==null || candidates.Length==0?null:candidates[0] as Map;
            var reason=Field(first,"finishReason") as string;
            if(reason!="STOP" && reason!="MAX_TOKENS")
                throw new WorkGeminiException("Gemini から完了した回答を受け取れませんでした。利用状況をご確認ください。");
            var parts=Field(Field(first,"content") as Map,"parts") as object[];
            var text=new StringBuilder();
            if(parts!=null)foreach(var part in parts.OfType<Map>()){
                if(!part.ContainsKey("thought") || Object.Equals(Field(part,"thought"),false))
                    text.Append(Field(part,"text") as string);
            }
            var answer=text.ToString().Trim();
            if(answer.Length==0 || answer.IndexOf('\0')>=0)
                throw new WorkGeminiException(reason=="MAX_TOKENS"?
                    "回答の上限に達し、文章を受け取れませんでした。質問を短くしてください。":InvalidResponse);
            var count=Field(Field(root,"usageMetadata") as Map,"totalTokenCount");
            return new WorkGeminiAnswer{Text=answer,Tokens=count is int && (int)count>=0?(int?)count:null,Truncated=reason=="MAX_TOKENS"};
        }
        internal static HttpWebRequest Request(string key,string model,string page)
        {
            if(key==null || key.Length<12 || key.Length>512 || key.Any(c=>c<33 || c>126))
                throw new WorkGeminiException("許可された Gemini API キーを、前後に空白を入れずに入力してください。");
            if(model!=null && !TextModel(model))throw new WorkGeminiException("一覧から Gemini のモデルを選び直してください。");
            var url=model==null?Models+"?pageSize=250"+(page==null?"":"&pageToken="+Uri.EscapeDataString(page)):
                Models+"/"+model+":generateContent";
            // Legacy .NET Framework builds default to SSL3 and TLS 1.0.
            // Do not replace OS-managed defaults or policies that already have TLS 1.2+.
            int protocols=(int)ServicePointManager.SecurityProtocol;
            if(protocols!=0 && (protocols & ~1023)==0)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var req=(HttpWebRequest)WebRequest.Create(url);
            req.Method=model==null?"GET":"POST";
            req.AllowAutoRedirect=false;
            req.UseDefaultCredentials=false;
            req.KeepAlive=false;
            req.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            req.Timeout=req.ReadWriteTimeout=model==null?15000:120000;
            req.Accept="application/json";
            req.Headers["x-goog-api-key"]=key;
            return req;
        }
        internal static string ReadBody(Stream stream,CancellationToken token)
        {
            using(var bytes=new MemoryStream()){
                byte[] buffer=new byte[8192];
                int n;
                while((n=stream.Read(buffer,0,buffer.Length))>0){
                    token.ThrowIfCancellationRequested();
                    if(bytes.Length+n>MaxBytes)throw new WorkGeminiException(InvalidResponse);
                    bytes.Write(buffer,0,n);
                }
                return Utf8.GetString(bytes.GetBuffer(),0,(int)bytes.Length);
            }
        }
        static WorkGeminiException Failure(int code)
        {
            if(code==401 || code==403)return new WorkGeminiException("キーと Gemini API の権限を管理者にご確認ください。作成直後のキーは反映に時間がかかることがあります。");
            if(code==400)return new WorkGeminiException("Gemini API が受け付けませんでした。キー、モデル、質問の長さを確認してください。");
            if(code==404)return new WorkGeminiException("このモデルを利用できません。モデル一覧を更新してください。");
            if(code==429)return new WorkGeminiException("Gemini API の利用上限に達しました。管理者に利用枠をご確認ください。");
            if(code>=300 && code<400)return new WorkGeminiException("別のアドレスへの転送を止めました。ネットワーク設定をご確認ください。");
            return new WorkGeminiException("Gemini API に接続できませんでした。ネットワークと Google 側の利用状況をご確認ください。");
        }
        static string Send(HttpWebRequest req,byte[] body,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            using(timeout.Token.Register(req.Abort)){
                timeout.CancelAfter(req.Timeout);
                try{
                    if(body!=null){
                        req.ContentType="application/json; charset=utf-8";
                        req.ContentLength=body.Length;
                        using(var stream=req.GetRequestStream())stream.Write(body,0,body.Length);
                    }
                    using(var response=(HttpWebResponse)req.GetResponse()){
                        if(response.StatusCode!=HttpStatusCode.OK)throw Failure((int)response.StatusCode);
                        if(response.ContentLength>MaxBytes)throw new WorkGeminiException(InvalidResponse);
                        using(var stream=response.GetResponseStream())return ReadBody(stream,timeout.Token);
                    }
                }catch(WorkGeminiException){throw;}
                catch(Exception e){
                    // Never surface response bodies, request headers, URLs or raw exceptions.
                    var error=e as WebException;
                    using(var response=error==null?null:error.Response as HttpWebResponse){
                        token.ThrowIfCancellationRequested();
                        if(timeout.IsCancellationRequested || error!=null && error.Status==WebExceptionStatus.Timeout)
                            throw new WorkGeminiException("応答を待つ時間を過ぎました。再送する前に Google 側の利用状況を確認してください。");
                        throw Failure(response==null?0:(int)response.StatusCode);
                    }
                }
            }
        }
    }
}
