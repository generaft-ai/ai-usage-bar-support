using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace UsageSessions
{
    // Sakana Code 0.2.1 providers.json and providers.rs::quota_by_sakana_api.
    // The quota read has no request body, model, prompt or configurable origin.
    internal static class SakanaUsage
    {
        internal const string Endpoint="https://api.sakana.ai/v1/usage";
        const int Limit=32768, TimeoutMs=12000;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

        internal static List<Quota> Fetch(string key,out string status)
        {
            bool unused;
            return ReadLimits(key,out status,out unused);
        }

        internal static bool CheckSubscription(string key)
        {
            string status;bool eligible;
            var q=ReadLimits(key,out status,out eligible);
            return eligible && q.Count==2 && q.All(x=>x.Remaining>=5);
        }

        internal static bool Subscription(string json){
            try{
                if(!SingleObject(json) || json.Length>Limit)return false;
                using(var rd=JsonReaderWriterFactory.CreateJsonReader(Utf8.GetBytes(json),new XmlDictionaryReaderQuotas{MaxDepth=12,MaxStringContentLength=Limit})){
                    var root=XElement.Load(rd);
                    return (string)Field(root,"billing_mode","string")=="subscription"
                        && (string)Field(root,"window_seconds","number")=="18000"
                        && root.Element("error")==null;
                }
            }catch{return false;}
        }
        static List<Quota> ReadLimits(string key,out string status,out bool eligible)
        {
            eligible=false;
            var empty=new List<Quota>();
            status="Sakana API キーを確認してください";
            if(key==null || key.Length<12 || key.Length>4096 ||
                !Regex.IsMatch(key,@"\A[A-Za-z0-9._~+/-]+=*\z"))return empty;
            status="Sakana API に接続できません";
            try
            {
                var request=WebRequest.CreateHttp(Endpoint);
                request.Method="GET";
                request.Proxy=null;
                request.AllowAutoRedirect=false;
                request.UseDefaultCredentials=false;
                request.CookieContainer=null;
                request.KeepAlive=false;
                request.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                request.Timeout=TimeoutMs;
                request.ReadWriteTimeout=8000;
                request.MaximumResponseHeadersLength=16;
                request.Accept="application/json";
                request.Headers[HttpRequestHeader.Authorization]="Bearer "+key;
                using(var timer=new Timer(_=>request.Abort(),null,TimeoutMs,Timeout.Infinite))
                using(var response=(HttpWebResponse)request.GetResponse())
                {
                    string type=(response.ContentType??"").Split(';')[0].Trim();
                    if(response.StatusCode!=HttpStatusCode.OK || response.ResponseUri.AbsoluteUri!=Endpoint ||
                        !type.Equals("application/json",StringComparison.OrdinalIgnoreCase) ||
                        !String.IsNullOrEmpty(response.ContentEncoding) || response.ContentLength>Limit)
                        return empty;
                    using(var input=response.GetResponseStream())
                    {
                        string raw=Read(input);
                        var items=Parse(raw,DateTime.UtcNow,out status);
                        eligible=items.Count==2 && Subscription(raw);
                        return items;
                    }
                }
            }
            catch(WebException e)
            {
                using(var response=e.Response as HttpWebResponse)
                {
                    if(response!=null && ((int)response.StatusCode==401 || (int)response.StatusCode==403))
                        status="Sakana API キーと権限を確認してください";
                    if(response!=null && (int)response.StatusCode==429)
                        status="Sakana API の照会上限です。しばらくお待ちください";
                }
            }
            catch(Exception){} // Never surface keys, response bodies, or transport diagnostics.
            return empty;
        }

        static string Read(Stream input)
        {
            byte[] bytes=new byte[Limit+1];
            int length=0;
            while(length<bytes.Length)
            {
                int n=input.Read(bytes,length,bytes.Length-length);
                if(n==0)break;
                length+=n;
            }
            if(length>Limit)throw new FormatException();
            return Utf8.GetString(bytes,0,length);
        }

        // The framework reader accepts concatenated objects and trailing commas.
        // Reject those without matching punctuation inside a JSON string.
        static bool SingleObject(string json)
        {
            int depth=0;
            bool quoted=false;
            char last='\0';
            for(int i=0;i<json.Length;i++)
            {
                char c=json[i];
                if(quoted)
                {
                    if(c=='\\')i++;
                    else if(c=='"')quoted=false;
                    else if(c<' ')return false;
                    continue;
                }
                if(c==' ' || c=='\t' || c=='\r' || c=='\n')continue;
                if(depth==0 && (last!='\0' || c!='{'))return false;
                if(c=='"')quoted=true;
                if(c=='{' || c=='[')depth++;
                if(c=='}' || c==']')
                {
                    if(last==',')return false;
                    depth--;
                }
                last=c;
            }
            return !quoted && depth==0 && last=='}';
        }

        // The framework JSON reader preserves field types and duplicate names.
        // SingleOrDefault rejects ambiguous fields instead of taking the last value.
        static XElement Field(XElement parent,string name,string type)
        {
            var field=parent.Elements(name).SingleOrDefault();
            if(field==null || (string)field.Attribute("type")=="null")return null;
            if((string)field.Attribute("type")!=type)throw new FormatException();
            return field;
        }

        static DateTime Reset(string value)
        {
            if(value==null)return DateTime.MinValue;
            // The API may provide nanoseconds. Truncate only the precision beyond .NET ticks.
            var match=Regex.Match(value,@"\A([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2})(\.[0-9]{1,9})?(Z|[-+][0-9]{2}:[0-9]{2})\z");
            if(!match.Success)throw new FormatException();
            string fraction=match.Groups[2].Value;
            if(fraction.Length>8)fraction=fraction.Substring(0,8);
            return DateTimeOffset.ParseExact(match.Groups[1].Value+fraction+match.Groups[3].Value,
                "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",Inv,DateTimeStyles.None).UtcDateTime;
        }

        static void Add(List<Quota> items,XElement section,string label,DateTime now)
        {
            if(section==null)return;
            string raw=(string)Field(section,"usage_percent","number");
            double used;
            if(raw==null || !Regex.IsMatch(raw,@"\A(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][-+]?[0-9]+)?\z") ||
                !Double.TryParse(raw,NumberStyles.Float,Inv,out used) || used<0 || used>100)
                throw new FormatException();
            string stamp=(string)Field(section,"reset_at","string");
            DateTime reset=Reset(stamp);
            if(stamp!=null && reset<=now)return;
            items.Add(new Quota {Provider="Sakana",Label=label,Remaining=100-used,Utc=now,
                SakanaAwaitingStart=label=="5時間" && used==0 && stamp==null && section.Element("reset_at")!=null,
                ResetUtc=reset,Detail="Sakana API ・ プラン共通の利用枠"});
        }

        // An empty 200 response is not evidence that this key can read usage.
        internal static bool BalanceOnly(string status){
            return status!=null && status.StartsWith("Sakana API ・ プラン枠は未取得 ・ 従量残高 $",StringComparison.Ordinal);
        }

        internal static List<Quota> Parse(string json,DateTime now,out string status)
        {
            status="Sakana API の応答を確認できません";
            try
            {
                if(String.IsNullOrWhiteSpace(json) || json.Length>Limit || Utf8.GetByteCount(json)>Limit || !SingleObject(json))
                    throw new FormatException();
                var limits=new XmlDictionaryReaderQuotas {MaxDepth=12,MaxStringContentLength=Limit};
                XElement root;
                using(var reader=JsonReaderWriterFactory.CreateJsonReader(Utf8.GetBytes(json),limits))
                    root=XElement.Load(reader);
                if((string)root.Attribute("type")!="object" || root.Element("error")!=null)
                    throw new FormatException();
                var items=new List<Quota>();
                // Sakana's current window is five hours. Do not mislabel a different period.
                if(root.Element("window_seconds")==null || (string)Field(root,"window_seconds","number")=="18000")
                    Add(items,Field(root,"window_usage","object"),"5時間",now);
                Add(items,Field(root,"weekly_usage","object"),"週間",now);
                // Also used by isolated secondary logins. Never update the primary
                // account here. Unknown metadata must not invalidate usable limits.
                var plans=root.Elements("plan").Take(2).ToList();
                if(plans.Count==1 && (string)plans[0].Attribute("type")=="string"){
                    string tier=Sakana.ParsePlan(new[]{"Plan",plans[0].Value});
                    foreach(var item in items)item.LocalPlan=tier;
                }
                // Prepaid USD has no percentage denominator. Keep it out of shared meters.
                var payg=Field(root,"pay_as_you_go","object");
                string balance="";
                if(payg!=null)
                {
                    ulong amount;
                    if(!UInt64.TryParse((string)Field(payg,"available_amount_micro_usd","number"),NumberStyles.None,Inv,out amount))
                        throw new FormatException();
                    if(items.Count==0 || amount!=0)
                        balance=" ・ 従量残高 $"+(amount/1000000m).ToString("0.00####",Inv);
                }
                if(items.Count==0 && balance=="")return items;
                status="Sakana API ・ "+(items.Count>0?"自動取得 "+now.ToLocalTime().ToString("HH:mm",Inv)
                    +" ・ "+items.Count+" 枠":"プラン枠は未取得")+balance;
                return items;
            }
            catch(Exception){return new List<Quota>();}
        }
    }
}
