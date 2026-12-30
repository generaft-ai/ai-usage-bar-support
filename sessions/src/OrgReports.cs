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
    // A report exists only in memory. This model is deliberately separate from
    // the personal activity log, sharing/export data and the persisted grant.
    internal sealed class OrgMember
    {
        internal string Name;
        internal bool? Active;
        internal DateTime? Latest;
        internal long? Count;
    }
    internal sealed class OrgReport
    {
        internal WorkUsageSummary Summary;
        internal List<OrgMember> Members;
    }
    internal sealed class OrgRetry : Exception
    {
        internal readonly TimeSpan Delay;
        internal OrgRetry(TimeSpan delay):base("サービスが混み合っています。時間をおいて自動で再試行します。"){Delay=delay;}
    }
    internal sealed class OrgDenied : Exception
    {
        internal OrgDenied(bool ms):base(ms?
            "アクセスできません。Reports.Read.All の管理者同意、レポート閲覧ロールと契約を確認してください。":
            "アクセスできません。Admin SDK API、有効な管理者権限と組織のアプリ制限を確認してください。"){}
    }

    internal class OrgBackend
    {
        internal virtual OrgGrant Authorize(OrgCredential c,CancellationToken token){
            return String.IsNullOrEmpty(c.Refresh)?OrgOAuth.Login(c.Microsoft,c.Client,c.Secret,token):
                OrgOAuth.Refresh(c.Microsoft,c.Client,c.Secret,c.Refresh,token);
        }
        internal virtual OrgReport Download(bool ms,string access,DateTime utc,CancellationToken cancel){
            // Stay below the Reports API limit of 250 filtered calls per minute.
            bool requested=false;
            Func<string,string> read=url=>{
                if(!ms && requested && url.StartsWith(ActivityUrl+"?",StringComparison.Ordinal) &&
                   cancel.WaitHandle.WaitOne(260))cancel.ThrowIfCancellationRequested();
                requested=true;
                return Get(ms,url,access,cancel);
            };
            return ms?OrgCopilot.Read(read,utc):OrgWorkspace.Read(read,utc);
        }
        const int MaxBytes=32*1024*1024;
        const string DirectoryUrl="https://admin.googleapis.com/admin/directory/v1/users";
        const string ActivityUrl="https://admin.googleapis.com/admin/reports/v1/activity/users/all/applications/gemini_in_workspace_apps";
        internal static bool Allowed(bool ms,string url){
            if(String.IsNullOrEmpty(url) || url.Length>32768 || url.IndexOfAny(new[]{'\r','\n','#','\\'})>=0)return false;
            if(ms)return url==OrgCopilot.Endpoint;
            return url.StartsWith(DirectoryUrl+"?",StringComparison.Ordinal) ||
                   url.StartsWith(ActivityUrl+"?",StringComparison.Ordinal);
        }
        static string Get(bool ms,string url,string access,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            if(!Allowed(ms,url))throw new InvalidOperationException();
            var req=(HttpWebRequest)WebRequest.Create(url);
            req.AllowAutoRedirect=false;
            req.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            req.Timeout=req.ReadWriteTimeout=60000;
            req.Method="GET";req.Accept=ms?"*/*":"application/json";
            req.Headers[HttpRequestHeader.Authorization]="Bearer "+access;
            req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
            using(cancel.Register(req.Abort)){
                try{
                    using(var response=(HttpWebResponse)req.GetResponse()){
                        if(response.StatusCode!=HttpStatusCode.OK)throw new InvalidDataException();
                        if(response.ContentLength>MaxBytes)throw TooLarge();
                        using(var input=response.GetResponseStream())return Decode(input,cancel);
                    }
                }catch(WebException ex){
                    cancel.ThrowIfCancellationRequested();
                    using(var res=ex.Response as HttpWebResponse){
                        if(res!=null){
                            int code=(int)res.StatusCode;
                            if(code==401)throw new OrgSignInRequiredException();
                            if(code==403 && (ms || !DirectoryQuota(url,res.GetResponseStream())))throw new OrgDenied(ms);
                            if(code==403 || code==429 || code==503){
                                int seconds;
                                if(!Int32.TryParse(res.Headers["Retry-After"],out seconds))seconds=1800;
                                throw new OrgRetry(TimeSpan.FromSeconds(Math.Max(900,Math.Min(86400,seconds))));
                            }
                        }
                    }
                    throw new IOException();
                }
            }
        }
        // Directory users.list uses HTTP 403 both for denied access and for
        // temporary quotas. Retry only an unambiguous quota response.
        // https://developers.google.com/workspace/admin/directory/v1/limits
        internal static bool DirectoryQuota(string url,Stream input){
            if(input==null || !url.StartsWith(DirectoryUrl+"?",StringComparison.Ordinal))return false;
            const int limit=16384;
            var bytes=new byte[limit+1];
            try{
                int used=0,n;
                while((n=input.Read(bytes,used,bytes.Length-used))>0){
                    used+=n;
                    if(used>limit)return false;
                }
                var codec=new JavaScriptSerializer{MaxJsonLength=limit,RecursionLimit=8};
                var root=codec.Deserialize<QuotaResponse>(new UTF8Encoding(false,true).GetString(bytes,0,used));
                if(root==null || root.error==null || root.error.code!=403 ||
                    root.error.errors==null || root.error.errors.Length==0)return false;
                foreach(var item in root.error.errors)
                    if(item==null || (item.reason!="userRateLimitExceeded" && item.reason!="quotaExceeded"))return false;
                return true;
            }catch(Exception){return false;}
            finally{Array.Clear(bytes,0,bytes.Length);}
        }
        sealed class QuotaResponse { public QuotaError error {get;set;} }
        sealed class QuotaError { public int code {get;set;} public QuotaReason[] errors {get;set;} }
        sealed class QuotaReason { public string reason {get;set;} }
        static FormatException TooLarge(){return new FormatException("データが 1 回の取得上限（32 MiB）を超えました。");}
        internal static string Decode(Stream input,CancellationToken token){
            var block=new byte[32768];
            using(var data=new MemoryStream()){
                int n;
                while((n=input.Read(block,0,block.Length))!=0){
                    token.ThrowIfCancellationRequested();
                    if(data.Length+n>MaxBytes)throw TooLarge();
                    data.Write(block,0,n);
                }
                return new UTF8Encoding(false,true).GetString(data.GetBuffer(),0,(int)data.Length).TrimStart('\uFEFF');
            }
        }
    }
}
