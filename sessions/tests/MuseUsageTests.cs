using System;
using System.Globalization;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal static class MuseUsageTests
    {
        static int checks;
        static readonly DateTime Reset=new DateTime(2027,1,7,5,34,19,DateTimeKind.Utc);
        static readonly DateTime Now=Reset.AddDays(-5);
        static readonly long Unix=(long)(Reset-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
        const string Metadata="0:{\"a\":\"$@1\",\"f\":\"\",\"q\":\"\",\"i\":false}\r\n";
        const string Used="\"percentUsed\":3";
        static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        static void Check(bool ok,string why){
            if(!ok)throw new Exception("Muse usage: "+why);
            checks++;
        }
        static string Body(int percent=3,string label="3% used (2.8B tokens left)",string status="Weekly limit resets on Jan 7",
            string tierName="Maximum",string row="Maximum plan"){
            return Json.Serialize(new{
                success=true,
                subscription=new{
                    tier=new{name=tierName},
                    usage=new{state="METERED",percentUsed=percent,resetsAt=Unix,quotaStatus="SUFFICIENT"},
                    statusSubtitle=status,usageRowLabel=row,usageRowValueLabel=label,
                    topupRowValueLabel="8.1B tokens left",billingSubtitle="Not the reset time",
                    agreement=new{id="private-id",currentPeriodEndTime=Unix+600},
                    managementActions=new[]{new {name="private label"}}
                }
            });
        }
        static Quota Parse(string payload){return MuseUsage.Parse(payload,Now);}
        static void Reject(string payload,string why){Check(Parse(payload)==null,why);}
        static void Main(){
            CultureInfo.CurrentCulture=new CultureInfo("de-DE");
            var json=Body();
            var q=Parse(Metadata+"1:"+json+"\n");
            Check(q!=null && q.Provider=="Muse" && q.Label=="週間枠" && q.Remaining==97,"Flight result");
            Check(q.MuseTokens=="2.8B" && q.ResetUtc==Reset && q.ResetUtc.Kind==DateTimeKind.Utc,"token and UTC reset");
            Check(q.Utc==Now && q.MuseResetDate==DateTime.MinValue && q.LocalMeter,"observation and provenance");
            Check(q.Detail=="Muse 公式 Web ・ 残り2.8Bトークン" && !q.Info.Contains("private"),"redaction");
            Check(q.Fresh(Reset.AddSeconds(-1))==false && !q.Fresh(Reset),"old readings expire");
            Check(MuseUsage.Parse(json,Reset.AddMinutes(-1)).Fresh(Reset.AddSeconds(-1)),"fresh before actual reset");
            Check(!MuseUsage.Parse(json,Reset.AddMinutes(-1)).Fresh(Reset),"expires exactly at reset");
            Check(Parse("\ufeff\n "+json.Replace("{","\n{")).Remaining==97,"BOM and indented JSON");
            Check(Parse("3:"+json).ResetUtc==Reset,"direct flight record");
            Check(Parse("0:{\"a\":\"$@a\"}\na:"+json).Remaining==97,"hex id");
            Check(Parse(Body(0,"０％使用済み（残り２９億トークン）","1週間の上限は1月7日にリセットされます")).MuseTokens=="29億","Japanese");
            var western=System.Text.Encoding.GetEncoding(1252);
            Func<string,string> garbled=s=>western.GetString(System.Text.Encoding.UTF8.GetBytes(s));
            Check(q.LocalPlan=="Maximum","current subscription");
            Check(Parse(Body(tierName:"maximum",row:"マキシマム プラン")).LocalPlan=="Maximum","localized plan");
            Check(Parse(Body(tierName:null,row:garbled("パワープラン"))).LocalPlan=="Power","row label fallback");
            Check(Parse(Body(tierName:"ＳＴＡＮＤＡＲＤ",row:null)).LocalPlan=="Standard","tier only");
            var other=Parse(Body(tierName:"Free",row:"無料プラン"));
            var missing=Parse(Body(tierName:null,row:null).Replace("private label","Pro").Replace("private-id","Maximum"));
            Check(q.LocalPlan=="Maximum" && other.LocalPlan=="Free" && missing.LocalPlan=="","no plan reuse or agreement/action names");
            Check(Parse(Body(tierName:"private label",row:"Upgrade to Pro plan")).LocalPlan=="","ignore free text and offers");
            var conflicting=Parse(Body(tierName:"Pro",row:"Free plan"));
            Check(conflicting.LocalPlan=="" && conflicting.Remaining==97 && conflicting.ResetUtc==Reset,"conflict retains meter only");
            Check(Parse(json.Replace("\"tier\"","\"other\"").Replace("\"usageRowLabel\"","\"otherLabel\"")).LocalPlan=="","only subscription fields");
            Check(Parse(Body(22,garbled("22%使用済み（残り３億トークン）"),garbled("週間枠"))).MuseTokens=="3億","WebView2 charset");
            Check(Parse(Body(64,"64% 使用済み (残り 4,200 万トークン)")).MuseTokens=="4,200万","Japanese spacing");
            Check(Parse(Body(100,"100% used (0 tokens remaining)")).Remaining==0,"exhausted");
            Check(Parse(Body(0,"0% used")).Remaining==100,"full");
            Check(Parse(Body(28,"28% used")).MuseTokens=="","free plan without token balance");
            Check(Parse(Body(38,null)).MuseTokens=="","no label");
            Check(Parse(Body(3,"5% used (1B tokens left)")).MuseTokens=="","inconsistent label ignored");
            Check(Parse(Body(3,"3% used (private tokens left)")).MuseTokens=="","free text ignored");
            Check(Parse(Body(3,"3% used (2.3M tokens left) extra")).MuseTokens=="","trailing text ignored");
            Check(Parse(json.Replace(Used,"\"percentUsed\":3.25")).Remaining==96.75,"fractional percent");
            Check(MuseUsage.Parse(json,Reset.AddHours(-169))!=null,"DST week");
            Check(MuseUsage.Parse(json,Reset.AddHours(-170))==null,"far future");
            Check(MuseUsage.Parse(json,Reset)==null && MuseUsage.Parse(json,Reset.AddDays(1))==null,"expired");
            Check(MuseUsage.Parse(json,Now.ToLocalTime())==null,"UTC only");
            Reject(null,"null");
            Reject("","empty");
            Reject(new string(' ',MuseUsage.MaxBytes)+json,"size");
            Reject(json.Replace("private-id",new string('あ',90000)),"byte size");
            Reject(json.Replace("private-id","\uD800"),"invalid UTF-8");
            Reject(Body(3,null,"Monthly limit resets on Jan 7"),"not weekly");
            Reject("{\"data\":"+json+"}","nested result");
            Reject("["+json+"]","unexpected array");
            Reject(json.Replace("true","\"true\""),"truthy string");
            Reject(json.Replace("true","false"),"unsuccessful action");
            Reject(json.Replace("METERED","UNMETERED"),"not metered");
            Reject(json.Replace("\"usage\":","\"topupUsage\":"),"wrong counter");
            Reject(json.Replace("\"resetsAt\"","\"renewalAt\""),"no reset");
            Reject(json.Replace("\"percentUsed\"","\"percentRemaining\""),"wrong percentage");
            foreach(string v in new[]{"null","true","\"3\"","-0.01","101","100.1","NaN","Infinity","03","+5","{}.0","[]","{}"})
                Reject(json.Replace(Used,"\"percentUsed\":"+v),"invalid percentage");
            foreach(string v in new[]{"null","\"1790634838\"","-1","0","1.5",Unix+"000",Unix+".1","253402300800"})
                Reject(json.Replace(Unix.ToString(CultureInfo.InvariantCulture),v),"invalid reset");
            Reject(json.Replace(Used,Used+","+Used),"duplicate property");
            Reject(json.Replace(Used,"\"percent\\u0055sed\":0,"+Used),"duplicate escaped property");
            Reject(json.Replace("\"success\"","success"),"unquoted key");
            Reject(json.Replace("private-id","bad\\x61"),"non-JSON escapes");
            Reject(json.Replace("private-id","bad\n"),"literal control character");
            Reject(json.Substring(0,json.Length-1),"truncated record");
            Reject(json+"{}","trailing JSON");
            Reject(Metadata+"1:"+json+"\n2:"+json,"multiple subscriptions");
            Reject(Metadata+"1:{}\n1:"+json,"repeated id");
            Reject(Metadata+"2:"+json,"different action id");
            Reject(Metadata+"1:"+json+"\n1:bad","extra malformed record");
            Reject("chat: "+json,"untrusted frame");
            Reject("0:{\"a\":\"$@2\"}\n1:"+json+"\n2:{\"success\":false}","unrelated frame");
            Reject("{\"ignore\":"+new string('[',50)+new string(']',50)+","+json.Substring(1),"depth cap");
            Console.WriteLine("Muse web subscription: "+checks+" offline checks passed.");
        }
    }
}
