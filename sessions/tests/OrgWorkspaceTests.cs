using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    internal static class OrgWorkspaceTests
    {
        const string Directory="https://admin.googleapis.com/admin/directory/v1/users";
        const string Audit="https://admin.googleapis.com/admin/reports/v1/activity/users/all/applications/gemini_in_workspace_apps";
        const string First="2026-01-04T09:10:11.123Z";
        const string Last="2026-02-01T09:10:11.123Z";
        const string Page="abc+&fields=*&maxResults=0/=#あ";
        static readonly DateTime Now=new DateTime(2026,2,1,9,10,11,123,DateTimeKind.Utc);
        static int tests;
        static string Json(object o){return new JavaScriptSerializer().Serialize(o);}
        static readonly object A=new{id="101",primaryEmail="private@example.invalid"};
        static readonly object B=new{id="102",primaryEmail="other@test.invalid"};
        static readonly object C=new{id="103",primaryEmail="idle@test.invalid"};
        static readonly string People=Json(new{users=new[]{A,B,C}});
        static readonly object Actor=new{profileId="101"};
        static readonly string Empty=Json(new{kind="reports#activities"});
        static object Record(object actor,string stamp=Last,string qualifier="42",params string[] names){
            return new{id=new{time=stamp,uniqueQualifier=qualifier},actor=actor,
                events=(names.Length>0?names:new[]{"feature_utilization"}).Select(n=>new{name=n}).ToArray()};
        }
        static string Events(params object[] items){return Json(new{items=items});}
        static void Check(bool pass,string what){
            tests++;
            if(!pass)throw new Exception("Workspace: "+what);
        }
        static OrgReport Read(string people,string events){
            return OrgWorkspace.Read(url=>url.StartsWith(Directory,StringComparison.Ordinal)?people:events,Now);
        }
        static void Reject(string people,string events,string why){
            try{Read(people,events);}
            catch(FormatException e){
                Check(e.Message.Length>0 && !e.Message.Contains("private") && !e.Message.Contains("@"),why+" (sanitized)");return;
            }
            throw new Exception("Expected rejection: "+why);
        }
        static bool Quota(string json,string service=Directory){
            using(var data=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))){
                bool retry=OrgBackend.DirectoryQuota(service+"?customer=my_customer",data);
                Check(data.Position<=16385,"size bound on error bodies");
                return retry;
            }
        }
        static void Main(){
            foreach(string reason in new[]{"quotaExceeded","userRateLimitExceeded"}){
                string limited=Json(new{error=new{code=403,errors=new[]{new{reason=reason}}}});
                Check(Quota(limited),"retry directory "+reason);
                Check(!Quota(limited,Audit),"other 403 remains denied");
                Check(!Quota(limited+new string(' ',17000)),"oversize error remains denied");
            }
            Check(!Quota(Json(new{error=new{code=403,message="quotaExceeded",errors=new[]{new{reason="forbidden"}}}})),"ignore error message");
            Check(!Quota(Json(new{error=new{code=403,errors=new[]{new{reason="quotaExceeded"},new{reason="forbidden"}}}})),"mixed errors remain denied");
            Check(!Quota(Json(new{error=new{code=403,errors=new object[0]}})) && !Quota("{") && !Quota("{}"),"missing quota reason remains denied");
            int calls=0;
            var result=OrgWorkspace.Read(url=>{
                var u=new Uri(url);var p=HttpUtility.ParseQueryString(u.Query);
                bool users=calls<2, next=calls%2!=0;
                Check(u.GetLeftPart(UriPartial.Path)==(users?Directory:Audit) && u.Fragment=="","official HTTPS only");
                Check(p["pageToken"]==(next?Page:null),"opaque paging token");
                Check(!url.Contains("@") && !url.Contains("token=") && !url.Contains("private"),"no personal data");
                calls++;
                if(users){
                    Check(p["customer"]=="my_customer" && p["domain"]==null && p["showDeleted"]=="false","all domains, current accounts");
                    Check(p["fields"]=="kind,nextPageToken,users(id,primaryEmail)" && p["maxResults"]=="500","minimal directory fields");
                    if(!next)return Json(new{kind="directory#users",users=new[]{A,B},nextPageToken=Page});
                    return Json(new{kind="directory#users",users=new[]{C}});
                }
                Check(p["eventName"]=="feature_utilization" && p["maxResults"]=="1000","Gemini event filter");
                Check(p["startTime"]==First && p["endTime"]==Last,"28 days across year-month boundary, UTC");
                Check(p["fields"]=="kind,nextPageToken,items(id(time,uniqueQualifier),actor(profileId,email),events(name))","no content or IP fields");
                if(!next)return Json(new{kind="reports#activities",items=new[]{
                    Record(Actor,First,"-123"),
                    Record(new{profileId="101",email="renamed@example.invalid"},Last,"4","feature_utilization","other","feature_utilization"),
                    Record(new{profileId="DELETED",email="other@test.invalid"},Last,"5")},nextPageToken=Page});
                return Json(new{kind="reports#activities",items=new[]{
                    Record(Actor,First,"-123"),
                    Record(new{email="OTHER@test.invalid"},"2026-01-10T02:34:56+09:00","6"),
                    Record(new{profileId="103"},"2026-01-04T09:10:11.122Z","7"),
                    Record(new{profileId="103"},"2026-02-01T09:10:11.124Z","8")}});
            },Now);
            var s=result.Summary;
            Check(calls==4 && s.Rows==3 && result.Members.Count==3,"both endpoints paged");
            Check(s.Active==2 && s.Interactions==4 && s.PeriodDays==28,"distinct activities, count only matching events");
            Check(s.Latest==Now.Date && s.AsOf==Now.Date,"current UTC date");
            var a=result.Members[0];var b=result.Members[1];var c=result.Members[2];
            Check(a.Name=="private@example.invalid" && a.Active==true && a.Count==3 && a.Latest==Now.Date,"rename and duplicate ID");
            Check(b.Name=="other@test.invalid" && b.Count==1 && b.Latest==new DateTime(2026,1,9),"email fallback and UTC offset");
            Check(c.Active==false && c.Latest==null && c.Count==0,"inactive roster retained");
            Check(!Json(s).Contains("private") && !Json(s).Contains("@"),"no member identity in aggregate");
            var empty=Read(People,Empty);
            Check(empty.Summary.Active==0 && empty.Summary.Interactions==0 && empty.Summary.Latest==null,"valid empty report");
            var placeholder=Read(People,Events(Record(new{profileId="105250506097979753968",email="IDLE@test.invalid"},"2026-01-09T10:00:00Z",null)));
            Check(placeholder.Members[2].Active==true && placeholder.Summary.Interactions==1,"Google placeholder actor");
            var seconds=((long)(Now-new DateTime(1970,1,1)).TotalSeconds).ToString();
            Check(Read(People,Events(Record(Actor,seconds))).Summary.Latest==Now.Date,"Unix time");
            var missing=Read(People,Events(Record(Actor),Record(null,First)));
            Check(missing.Summary.Interactions==null && missing.Summary.Active==null,"ambiguous activity withheld");
            Check(missing.Members[0].Active==true && missing.Members[0].Count==null && missing.Members[2].Active==null,"no fake zero when actor missing");
            var newer=Read(People,Events(Record(Actor,First),Record(null,Last)));
            Check(newer.Summary.Latest==null && newer.Members[0].Latest==null && missing.Summary.Latest==Now.Date,"unknown actor cannot imply a definite last day");
            Reject("{}",Empty,"missing directory");
            Reject(People,"{}","missing audit result");
            Reject(People,"{\"error\":{\"message\":\"private\"}}","error payload");
            Reject(Json(new{users=new object[0]}),Empty,"empty directory");
            Reject(Json(new{users=new[]{A,A}}),Empty,"repeated directory user");
            Reject(Json(new{users=new[]{A,new{id="202",primaryEmail="PRIVATE@example.invalid"}}}),Empty,"duplicate current email");
            Reject(Json(new{users=new[]{new{id="123",primaryEmail="private\n@example.invalid"}}}),Empty,"unsafe label");
            Reject(Json(new{users=new[]{new{primaryEmail="private@example.invalid"}}}),Empty,"no ID");
            Reject(People,Json(new{kind="directory#users"}),"wrong resource kind");
            Reject(People,Json(new{items="private"}),"invalid array");
            Reject(People,Events(new{actor=Actor}),"missing event metadata");
            Reject(People,Events(Record(Actor,"private")),"unreadable timestamp");
            Reject(People,Events(Record(Actor,"2026-02-01T09:10:11.123")),"no time zone");
            Reject(People,Events(Record(Actor,Last,"private")),"bad qualifier");
            Reject(People,Events(Record(Actor,Last,"1","unknown")),"wrong event kind");
            Reject(People,Json(new{items=new object[0],nextPageToken="loop"}),"paging loop");
            Reject(People,Json(new{items=new object[0],nextPageToken=new String('x',8193)}),"oversize token");
            Reject(People,"[private","bad JSON");
            var error=new IOException("transport");
            try{OrgWorkspace.Read(url=>{if(url.StartsWith(Audit))throw error;return People;},Now);throw new Exception("swallowed transport error");}
            catch(IOException e){Check(Object.ReferenceEquals(error,e),"propagate transport errors without partial result");}
            Console.WriteLine("Workspace: "+tests+" offline checks passed. No requests sent.");
        }
    }
}
