using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Only the result of the Muse settings action is eligible. Do not infer
    // balances from the rest of the page, billing dates or top-up amounts.
    internal static class MuseUsage
    {
        internal const int MaxBytes=256*1024;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        const string Amount=@"(?<tokens>(?:[1-9][0-9]{0,2}(?:,[0-9]{3}){1,4}|0|[1-9][0-9]{0,11})(?:\.[0-9]{1,3})?(?:万|億|兆|[KMBT])?)";
        static readonly Regex Label=new Regex(@"\A(?<used>100(?:\.0+)?|(?:0|[1-9][0-9]?)(?:\.[0-9]{1,3})?)%(?:使用済み?(?:\(残り"+Amount+@"トークン\))?|used(?:\("+Amount+@"tokens?(?:left|remaining)\))?)\z",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);

        // WebView2 can surface a UTF-8 label in a charset-less component
        // response as Windows-1252. Reverse only lossless conversions, and
        // only for display labels, never for the JSON structure.
        static string LabelText(string value){
            if(String.IsNullOrEmpty(value) || value.Length>200 || Regex.IsMatch(value,@"[\u3040-\u30ff\u4e00-\u9fff]"))return value;
            try{
                var cp=Encoding.GetEncoding(1252,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
                var decoded=Utf8.GetString(cp.GetBytes(value));
                if(Regex.IsMatch(decoded,@"[\u3040-\u30ff\u4e00-\u9fff]") && cp.GetString(Utf8.GetBytes(decoded))==value)return decoded;
            }catch(ArgumentException){}
            return value;
        }

        internal static Quota Parse(string payload,DateTime utc)
        {
            if(String.IsNullOrWhiteSpace(payload) || payload.Length>MaxBytes || utc.Kind!=DateTimeKind.Utc)return null;
            try{
                if(Utf8.GetByteCount(payload)>MaxBytes)return null;
                var root=Response(payload.TrimStart('\uFEFF',' ','\r','\n','\t'));
                if(!Object.Equals(Feeds.Get(root,"success"),true))return null;
                var sub=Feeds.Get(root,"subscription") as Map;
                var usage=Feeds.Get(sub,"usage") as Map;
                if(Feeds.Get(usage,"state") as string!="METERED")return null;
                var pct=Feeds.Get(usage,"percentUsed") as decimal?;
                var reset=Feeds.Get(usage,"resetsAt") as decimal?;
                if(!pct.HasValue || pct<0 || pct>100 || !reset.HasValue || reset<=0 ||
                    reset!=Decimal.Truncate(reset.Value) || reset>253402300799m)return null;
                DateTime end=Epoch.AddSeconds((double)reset.Value);
                // A local week can span a daylight-saving transition.
                if(end<=utc || end-utc>TimeSpan.FromHours(169))return null;
                var subtitle=LabelText(Feeds.Get(sub,"statusSubtitle") as string);
                if(!String.IsNullOrWhiteSpace(subtitle) && (subtitle.Length>200 ||
                   !Regex.IsMatch(subtitle,@"(?:\bweekly\b|週)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)))return null;

                string tokens="";
                var value=LabelText(Feeds.Get(sub,"usageRowValueLabel") as string);
                if(!String.IsNullOrEmpty(value) && value.Length<=160){
                    var m=Label.Match(Regex.Replace(value.Normalize(NormalizationForm.FormKC),@"\s+",""));
                    if(m.Success && Decimal.Parse(m.Groups["used"].Value,Inv)==pct.Value)
                        tokens=m.Groups["tokens"].Value;
                }
                // Associate the name with this reading only. Conflicting labels
                // must not turn a valid balance into an incorrect plan.
                var tier=Feeds.Get(sub,"tier") as Map;
                string plan=Muse.PlanName(LabelText(Feeds.Get(tier,"name") as string));
                string row=Muse.PlanName(LabelText(Feeds.Get(sub,"usageRowLabel") as string));
                if(plan=="")plan=row;
                else if(row!="" && row!=plan)plan="";
                return new Quota{
                    Provider="Muse",Label="週間枠",Remaining=(double)(100m-pct.Value),Utc=utc,ResetUtc=end,
                    LocalPlan=plan,MuseTokens=tokens,Detail="Muse 公式 Web"+(tokens==""?"":" ・ 残り"+tokens+"トークン")
                };
            }catch(FormatException){return null;}
            catch(ArgumentException){return null;}
            catch(InvalidOperationException){return null;}
            catch(OverflowException){return null;}
        }

        static Map Response(string payload)
        {
            if(payload.StartsWith("{",StringComparison.Ordinal))return new Reader(payload).Read();
            // A Flight root can refer to the action's result by hexadecimal id.
            // Only accept one direct subscription result and honor the reference.
            var ids=new HashSet<string>(StringComparer.Ordinal);
            string wanted=null,found=null;
            Map result=null;
            using(var input=new StringReader(payload)){
                string line;
                while((line=input.ReadLine())!=null){
                    if(line.Length==0)continue;
                    int colon=line.IndexOf(':');
                    if(colon<1 || colon>8 || ids.Count>=128)return null;
                    string id=line.Substring(0,colon);
                    if(!Regex.IsMatch(id,@"\A(?:0|[1-9a-f][0-9a-f]*)\z") || !ids.Add(id))return null;
                    var record=new Reader(line.Substring(colon+1)).Read();
                    if(record==null)return null;
                    if(id=="0" && record.ContainsKey("a")){
                        var action=record["a"] as string;
                        if(action==null || !Regex.IsMatch(action,@"\A\$@[1-9a-f][0-9a-f]{0,7}\z"))return null;
                        wanted=action.Substring(2);
                    }
                    if(!record.ContainsKey("subscription"))continue;
                    if(result!=null)return null;
                    result=record;
                    found=id;
                }
            }
            return wanted==null || wanted==found?result:null;
        }

        // JavaScriptSerializer accepts duplicate keys and relaxed object syntax.
        // Enforce strict JSON here, projecting only the eligible object paths.
        sealed class Reader
        {
            static readonly Regex Quoted=new Regex(@"\G""(?>[^""\\\x00-\x1f]+|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4}))*""");
            static readonly Regex Scalar=new Regex(@"\G(?:true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)");
            readonly JavaScriptSerializer codec=new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=4};
            readonly string data;
            int pos,count;
            internal Reader(string s){data=s;}
            void Space(){while(pos<data.Length && " \n\t\r".IndexOf(data[pos])>=0)pos++;}
            bool Take(char c){
                Space();
                if(pos>=data.Length || data[pos]!=c)return false;
                pos++;return true;
            }
            string Text(bool keep){
                var match=Quoted.Match(data,pos);
                if(!match.Success)throw new FormatException();
                pos+=match.Length;
                return keep?codec.Deserialize<string>(match.Value):null;
            }
            object Value(int depth,string path){
                if(depth>20 || ++count>8192)throw new FormatException();
                if(Take('{')){
                    var map=path==null?null:new Map(StringComparer.Ordinal);
                    var keys=new HashSet<string>(StringComparer.Ordinal);
                    if(Take('}'))return map;
                    do{
                        Space();
                        var key=Text(true);
                        if(key.Length>256 || !keys.Add(key) || !Take(':'))throw new FormatException();
                        bool keep=(path=="" && (key=="success" || key=="subscription" || key=="a")) ||
                            (path=="subscription" && (key=="usage" || key=="statusSubtitle" || key=="usageRowValueLabel" ||
                                key=="tier" || key=="usageRowLabel")) ||
                            (path=="tier" && key=="name") ||
                            (path=="usage" && (key=="state" || key=="percentUsed" || key=="resetsAt"));
                        object field=Value(depth+1,keep?key:null);
                        if(keep)map.Add(key,field);
                    }while(Take(','));
                    if(!Take('}'))throw new FormatException();
                    return map;
                }
                if(Take('[')){
                    if(!Take(']')){
                        do{Value(depth+1,null);}while(Take(','));
                        if(!Take(']'))throw new FormatException();
                    }
                    return null;
                }
                if(pos<data.Length && data[pos]=='"')return Text(path!=null);
                var token=Scalar.Match(data,pos);
                if(!token.Success)throw new FormatException();
                pos+=token.Length;
                if(path==null || token.Value=="null")return null;
                if(token.Value=="true" || token.Value=="false")return token.Value=="true";
                decimal number;
                if(token.Length>24 || !Decimal.TryParse(token.Value,NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,Inv,out number))throw new FormatException();
                return number;
            }
            internal Map Read(){
                var root=Value(0,"") as Map;
                Space();
                return pos==data.Length?root:null;
            }
        }
    }
}
