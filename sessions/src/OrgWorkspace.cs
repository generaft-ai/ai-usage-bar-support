using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using JsonMap = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Directory users.list (all domains) supplies the denominator, including
    // accounts with no logged usage. Only Gemini feature events are requested.
    // https://developers.google.com/workspace/admin/directory/reference/rest/v1/users/list
    // https://developers.google.com/workspace/admin/reports/v1/appendix/activity/gemini-in-workspace-apps
    internal static class OrgWorkspace
    {
        const string Users="https://admin.googleapis.com/admin/directory/v1/users";
        const string Audit="https://admin.googleapis.com/admin/reports/v1/activity/users/all/applications/gemini_in_workspace_apps";
        const string Invalid="Google の名簿または Gemini の利用記録の形式を確認できません。前の集計を維持します。";
        const string Limit="Google の名簿または利用記録が取得上限を超えました。途中のデータは集計しません。";
        const int MaxPeople=100000, MaxEvents=1000000, MaxPage=32*1024*1024;

        static string Str(JsonMap o,string name,int limit)
        {
            object value;
            if(o==null || !o.TryGetValue(name,out value) || value==null)return null;
            string s=value as string;
            if(s==null || s.Length>limit || s.Any(Char.IsControl))throw new FormatException(Invalid);
            return String.IsNullOrWhiteSpace(s)?null:s;
        }
        static JsonMap ObjectAt(JsonMap row,string field)
        {
            object o;
            if(!row.TryGetValue(field,out o) || o==null)return null;
            return o as JsonMap ?? Fail();
        }
        static JsonMap Fail(){throw new FormatException(Invalid);}
        static IEnumerable<JsonMap> Children(JsonMap o,string key)
        {
            object a;
            if(!o.TryGetValue(key,out a) || !(a is object[]))throw new FormatException(Invalid);
            foreach(var value in (object[])a)yield return value as JsonMap ?? Fail();
        }
        static JsonMap Parse(string json)
        {
            if(String.IsNullOrEmpty(json) || json.Length>MaxPage)throw new FormatException(Invalid);
            try{
                var codec=new JavaScriptSerializer{MaxJsonLength=MaxPage,RecursionLimit=12};
                var root=codec.DeserializeObject(json) as JsonMap;
                if(root!=null && !root.ContainsKey("error"))return root;
            }catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}catch(OverflowException){}
            throw new FormatException(Invalid);
        }
        static IEnumerable<JsonMap> ReadPages(Func<string,string> get,string url,bool roster)
        {
            string token=null;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            string key=roster?"users":"items";
            do{
                if(seen.Count>=(roster?400:1500))throw new FormatException(Limit);
                // Never follow a URL provided in a response.
                var root=Parse(get(url+(token==null?"":"&pageToken="+Uri.EscapeDataString(token))));
                string kind=Str(root,"kind",64);
                if(kind!=null && (roster?kind!="directory#users":kind!="reports#activities" && kind!="reports#auditActivities"))
                    throw new FormatException(Invalid);
                // Google may omit the repeated field on a successful empty page.
                if(root.ContainsKey(key) || kind==null)
                    foreach(var row in Children(root,key))yield return row;
                token=Str(root,"nextPageToken",8192);
                if(token!=null && !seen.Add(token))throw new FormatException(Invalid);
            }while(token!=null);
        }

        static DateTime Time(string value)
        {
            long seconds;
            if(Int64.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out seconds) && seconds>=0 && seconds<=253402300799L)
                return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(seconds);
            DateTimeOffset dt;
            // Never substitute the workstation's time zone for a missing offset.
            if(value!=null && value.Length>=20 && (value.EndsWith("Z",StringComparison.Ordinal) ||
               value[value.Length-6]=='+' || value[value.Length-6]=='-') &&
               DateTimeOffset.TryParseExact(value,"yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
                CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal,out dt))return dt.UtcDateTime;
            throw new FormatException(Invalid);
        }
        static string Utc(DateTime t){return Uri.EscapeDataString(t.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture));}

        // The activity ID consists of time and uniqueQualifier within a
        // customer/application. Keep just those keys, not the audit responses.
        struct ActivityId:IEquatable<ActivityId>
        {
            internal long Time,Qualifier;
            public bool Equals(ActivityId b){return Time==b.Time && Qualifier==b.Qualifier;}
            public override int GetHashCode(){return unchecked(Time.GetHashCode()*397 ^ Qualifier.GetHashCode());}
        }

        internal static OrgReport Read(Func<string,string> get,DateTime nowUtc)
        {
            var members=new List<OrgMember>();
            var byId=new Dictionary<string,OrgMember>(StringComparer.Ordinal);
            var byEmail=new Dictionary<string,OrgMember>(StringComparer.OrdinalIgnoreCase);
            string users=Users+"?customer=my_customer&showDeleted=false&maxResults=500&fields="+
                Uri.EscapeDataString("kind,nextPageToken,users(id,primaryEmail)");
            foreach(var user in ReadPages(get,users,true)){
                var id=Str(user,"id",128);
                var email=Str(user,"primaryEmail",320);
                if(id==null || email==null || email.IndexOf('@')<1 || email.EndsWith("@") || email.Any(Char.IsWhiteSpace)
                    || byEmail.ContainsKey(email) || byId.ContainsKey(id))throw new FormatException(Invalid);
                if(members.Count>=MaxPeople)throw new FormatException(Limit);
                var person=new OrgMember{Name=email,Active=false,Count=0};
                members.Add(person);byId.Add(id,person);byEmail.Add(email,person);
            }
            if(members.Count==0)throw new FormatException("Google の名簿が空です。管理者の閲覧範囲を確認してください。");

            var end=new DateTime(nowUtc.Ticks-nowUtc.Ticks%TimeSpan.TicksPerMillisecond,DateTimeKind.Utc);
            var start=end.AddDays(-28);
            var summary=new WorkUsageSummary{Rows=members.Count,PeriodDays=28,Active=0,Interactions=0,AsOf=end.Date};
            string audit=Audit+"?eventName=feature_utilization&maxResults=1000&startTime="+Utc(start)+"&endTime="+Utc(end)+
                "&fields="+Uri.EscapeDataString("kind,nextPageToken,items(id(time,uniqueQualifier),actor(profileId,email),events(name))");
            var seen=new HashSet<ActivityId>();
            DateTime? unknownDay=null;
            int total=0;
            foreach(var row in ReadPages(get,audit,false)){
                if(++total>MaxEvents)throw new FormatException(Limit);
                var id=ObjectAt(row,"id");
                var at=Time(Str(id,"time",64));
                if(at<start || at>end)continue;
                // An activity can contain multiple events, including other
                // types even when eventName is specified in activities.list.
                int matches=0;
                foreach(var activity in Children(row,"events")){
                    var name=Str(activity,"name",256);
                    if(name==null)throw new FormatException(Invalid);
                    if(name=="feature_utilization")matches++;
                }
                if(matches==0)throw new FormatException(Invalid);
                var q=Str(id,"uniqueQualifier",32);
                long qualifier;
                if(q!=null){
                    if(!Int64.TryParse(q,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out qualifier))throw new FormatException(Invalid);
                    if(!seen.Add(new ActivityId{Time=at.Ticks,Qualifier=qualifier}))continue;
                }
                var actor=ObjectAt(row,"actor");
                var profile=Str(actor,"profileId",128);
                OrgMember member;
                // Prefer the stable ID. Never reassign a deleted user's events
                // to somebody else who has since inherited their email address.
                if(profile!=null && profile!="105250506097979753968" && profile!="0" && profile!="-1"){
                    if(!byId.TryGetValue(profile,out member))continue;
                }else if(!byEmail.TryGetValue(Str(actor,"email",320)??"",out member)){
                    if(!unknownDay.HasValue || at.Date>unknownDay)unknownDay=at.Date;
                    continue;
                }
                if(member.Active!=true)summary.Active++;
                member.Active=true;member.Count+=matches;summary.Interactions+=matches;
                if(!member.Latest.HasValue || at.Date>member.Latest)member.Latest=at.Date;
                if(!summary.Latest.HasValue || at.Date>summary.Latest)summary.Latest=at.Date;
            }
            if(unknownDay.HasValue){
                // No misleading zeros if Google omitted the actor identifiers.
                summary.Active=null;summary.Interactions=null;
                if(summary.Latest<unknownDay)summary.Latest=null;
                foreach(var member in members){
                    member.Count=null;
                    if(member.Latest<unknownDay)member.Latest=null;
                    if(member.Active!=true)member.Active=null;
                }
            }
            return new OrgReport{Summary=summary,Members=members};
        }
    }
}
