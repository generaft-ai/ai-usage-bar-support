using System;
using System.Collections.Generic;
using System.Linq;
using Step=UsageSessions.AgProfile.Step;
using Reply=UsageSessions.AgProfile.Reply;

namespace UsageSessions
{
    internal static class AgProfileTests
    {
        const string Email="demo@example.invalid";
        const string Value="{\"status\":\"success\",\"num_turns\":0,\"command\":{\"name\":\"usage\",\"data\":{\"groups\":[{\"name\":\"Gemini models\",\"buckets\":[{\"window\":\"weekly\",\"remaining_fraction\":0.5}]},{\"name\":\"Claude and GPT models\",\"buckets\":[{\"window\":\"5h\",\"remaining_fraction\":0}]}]}}}";
        static int count;
        static void Check(bool ok){if(!ok)throw new Exception("AgProfile check "+(count+1));count++;}
        sealed class Session
        {
            internal bool active,shared,stale,wrong,wrongAfter,badJson,old,denied;
            internal int logins,shown,reads,identifies;
            internal string id,status;
            internal List<Quota> Fetch(bool login){
                var values=AgProfile.Read(login,StepCall,()=>shown++,x=>{id=x;identifies++;},out status);
                Check(status.Length>0 && !status.Contains("@"));
                return values;
            }
            internal Reply StepCall(Step step){
                var offline=new Reply(1,"","Error: not signed in; run 'agy.exe login' to sign in");
                var signed=new Reply(0,"Signed in as "+(wrongAfter && reads>0?"second@example.invalid":Email)+" (Google OAuth).\r\n","");
                switch(step){
                    case Step.HelpLogin:return new Reply(0,"","Usage: agy.EXE login [flags]\n  --status   Check current auth");
                    case Step.HelpUsage:return new Reply(0,"","Usage: agy.exe usage [flags]\n"+(old?"":"  --json    data"));
                    case Step.Empty:return shared || (stale && logins>0)?signed:offline;
                    case Step.Status:return wrong?new Reply(0,"unknown",""):active?signed:offline;
                    case Step.Login:
                        logins++;active=!denied;
                        return new Reply(denied?1:0,"","");
                    case Step.Usage:reads++;return new Reply(0,badJson?Value.Replace("\"num_turns\":0","\"num_turns\":1"):Value,"");
                    default:throw new Exception();
                }
            }
        }
        static void Main(){
            var s=new Session();
            Check(s.Fetch(false).Count==0 && s.reads==0 && s.logins==0 && s.shown==0);
            var first=s.Fetch(true);
            Check(first.Count==2 && first[0].Remaining==50 && first[1].Remaining==0 &&
                  first.All(q=>q.Provider=="Antigravity") && first[1].Label=="Claude/GPT 5時間");
            Check(s.logins==1 && s.shown==1 && s.identifies==1 && !s.id.Contains("@"));
            string id=s.id;
            Check(s.Fetch(false).Count==2 && s.identifies==2 && s.id==id && s.reads==2 && s.logins==1 && s.shown==1);
            foreach(var broken in new[]{
                new Session{shared=true},new Session{old=true},new Session{active=true},new Session{wrong=true}})
                Check(broken.Fetch(true).Count==0 && broken.logins==0 && broken.shown==0 && broken.reads==0);
            foreach(var failed in new[]{new Session{stale=true},new Session{denied=true}})
                Check(failed.Fetch(true).Count==0 && failed.logins==1 && failed.reads==0);
            foreach(var invalid in new[]{new Session{wrongAfter=true,active=true},new Session{badJson=true,active=true}})
                Check(invalid.Fetch(false).Count==0 && invalid.logins==0 && invalid.reads==1);
            const string home=@"C:\synthetic\Antigravity10";
            var source=new Dictionary<string,string>{{"USERPROFILE","old"},{"Home","old"},{"APPDATA","old"},
                {"GEMINI_API_KEY","omitted"},{"AGY_HOME","old"},{"Google_APPLICATION_CREDENTIALS","omitted"},
                {"SSH_CONNECTION","old"},{"SystemRoot",@"C:\Windows"}};
            var env=AgProfile.EnvironmentFor(source,home);
            Check(env["USERPROFILE"]==home && env["HOME"]==home && env["APPDATA"].StartsWith(home+"\\"));
            Check(!env.Values.Contains("old") && !env.Values.Contains("omitted") && env["SystemRoot"]==source["SystemRoot"]);
            Check(source["USERPROFILE"]=="old" && source["Home"]=="old");
            Check(!AgProfile.Dedicated(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            Check(!AgProfile.Dedicated(@"\\example.invalid\unavailable") && !AgProfile.Dedicated(""));
            var other=new Session{active=true};
            string status;
            try{
                AgProfile.Read(false,other.StepCall,()=>{},id2=>{throw new InvalidOperationException();},out status);
                throw new Exception("account rejection ignored");
            }catch(InvalidOperationException){Check(other.reads==0);}
            Console.WriteLine("Antigravity profile: "+count+" offline checks passed.");
        }
    }
}
