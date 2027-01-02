using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace UsageSessions
{
    internal static class DuetOwner
    {
        // Only the CLI's non-secret status output is used. No credential is reused for the web login.
        internal static string Check(int slot,PersonalEntry e,bool linking=true){
            try{
                ProfileRun p=null;
                if(e!=null){
                    if(e.Provider!="Claude Code" || e.Kind!="login" || e.Slot!=slot)return "";
                    p=new ProfileRun(e,false);
                    p.Env["CLAUDE_CONFIG_DIR"]=Path.Combine(p.Home,".claude");
                    p.Env["DISABLE_AUTOUPDATER"]="1";p.Env["DISABLE_TELEMETRY"]="1";
                }else if(slot!=1)return "";
                string owner;
                var exe=Allowance.Executable(true);
                if(exe==null || !ClaudeProfile.Command(p,exe,false,true,out owner))return "";
                // During refresh, return even a changed identity to MayRead.
                // A profile mismatch must not look like an unavailable CLI.
                if(p!=null && linking)p.Identify(owner);
                return owner;
            }catch{return "";}
        }
        internal static string Email(string owner){return (owner??"").Split('\n')[0];}
        // When the desktop application exits, its CLI may also report signed out.
        // A known change of CLI identity must never take this fallback.
        internal static bool MayRead(DuetLink x,string owner,out bool checkWeb){
            checkWeb=false;
            // A matching CLI alone does not prove the WebView still has
            // the same account. Verify its saved principal on every read.
            bool missing=String.IsNullOrEmpty(owner);
            if(x.Cli!="" && !missing && x.Cli!=DuetStore.Hash(owner))return false;
            checkWeb=!String.IsNullOrEmpty(x.Principal);
            return checkWeb || x.Cli=="" || !missing;
        }
        internal static bool SameWeb(string expected,string email){
            return !String.IsNullOrEmpty(expected) && !String.IsNullOrEmpty(email) && expected==DuetStore.Hash(email);
        }
    }
    internal interface IDuetReader : IDisposable {
        Task<DuetCredits> Fetch(string path,string expected);
        string Failure { get; }
        string VerifiedPlan { get; }
    }
    // Run the WebView on the WinForms STA. Load only one web profile at a time
    // and release it after each read, including failed and cancelled refreshes.
    internal sealed class DuetFeed : IDisposable
    {
        internal readonly DuetStore Store;
        internal Action PlanUpdated;
        readonly PersonalBook book;
        readonly Action refresh;
        readonly Func<int,PersonalEntry,string> ownerOf;
        readonly Func<IDuetReader> open;
        IDuetReader active;
        bool busy,closed;
        int editing;
        string planLink="";
        readonly HashSet<string> blocked=new HashSet<string>();
        internal DuetFeed(PersonalBook data,Action changed)
            :this(data,changed,Path.Combine(Feeds.Root,"DuetProfiles-v1"),(n,e)=>DuetOwner.Check(n,e,false),()=>new DuetSite(null)){}
        internal DuetFeed(PersonalBook data,Action changed,string root,Func<int,PersonalEntry,string> owner,Func<IDuetReader> reader){
            book=data;refresh=changed;ownerOf=owner;open=reader;
            Store=new DuetStore(root);
            Store.CleanStaged();
            foreach(var x in Store.Rows.Values)if(x.Cli!="" || x.Principal!="")blocked.Add(x.Id);
            BindPlan();
        }
        // Only an identified, dedicated primary WebView can supply the main
        // subscription. An extra login, even in slot 01, is independent.
        void BindPlan(){
            var x=Store.Get(1);
            bool main=!closed && !Store.Failed && !book.Failed && x!=null && !x.Retired &&
                Claude(1)==null && x.Binding==Binding(1) && x.Cli!="" && x.Principal!="";
            string id=main?x.Id:"";
            if(planLink==id)return;
            planLink=id;
            PlanCache.BindClaude(id,main?x.Cli:"");
            if(main)x.Due=DateTime.MinValue;
        }
        internal PersonalEntry Claude(int slot){return book.Get(slot,"Claude Code");}
        internal string Binding(int slot){return book.Failed?"":DuetStore.Bind(slot,Claude(slot));}
        internal List<DuetCell> View(){
            BindPlan();
            var values=Store.View(Binding,DateTime.UtcNow);
            foreach(var c in values)if(blocked.Contains(Store.Get(c.Slot).Id))c.Value=null;
            return values;
        }
        internal void Editing(int slot){editing=slot;}
        internal void Request(int slot){
            var x=Store.Get(slot);if(x!=null)x.Due=DateTime.MinValue;
            Tick(false);
        }
        internal void Tick(bool force){
            BindPlan();
            if(closed || Store.Failed || book.Failed)return;
            if(force)foreach(var x in Store.Rows.Values)x.Due=DateTime.MinValue;
            if(!busy && Store.Rows.Count>0)Drain();
        }
        async void Drain(){
            busy=true;
            var attempted=UsageSchedule.Continuous?null:new HashSet<string>();
            try{
                while(!closed){
                    DateTime now=DateTime.UtcNow;
                    var x=Store.Rows.Values.Where(v=>v.Slot!=editing && (attempted==null || !attempted.Contains(v.Id)) && v.Binding==Binding(v.Slot) &&
                        (v.Due<=now || v.Due>now.AddMinutes(6))).OrderBy(v=>v.Due).ThenBy(v=>v.Slot).FirstOrDefault();
                    if(x==null)return;
                    if(attempted!=null)attempted.Add(x.Id);
                    x.Due=now.AddMinutes(5);
                    string plan="";
                    try{
                        var entry=Claude(x.Slot);
                        bool checkWeb;
                        string owner=x.Cli==""?"":await Task.Run(()=>ownerOf(x.Slot,entry));
                        if(closed || Store.Get(x.Slot)!=x)continue;
                        if(!DuetOwner.MayRead(x,owner,out checkWeb)){
                            blocked.Add(x.Id);x.Previous=true;
                            x.State=owner==""?"Claude のログインを確認してください":"Claude が変わりました。再連携してください";
                            x.Due=DateTime.UtcNow.AddMinutes(2);continue;
                        }
                        if(!checkWeb)blocked.Remove(x.Id);
                        if(closed || x.Retired || x.Binding!=Binding(x.Slot))continue;
                        using(var site=open()){
                            active=site;
                            var fetch=site.Fetch(Store.Browser(x),checkWeb?x.Principal:"");
                            if(await Task.WhenAny(fetch,Task.Delay(checkWeb?46000:32000))!=fetch){
                                Watch(fetch);throw new TimeoutException();
                            }
                            var pair=await fetch;
                            if(closed || x.Retired || Store.Get(x.Slot)!=x || x.Binding!=Binding(x.Slot))continue;
                            if(x.Id==planLink && checkWeb && !String.IsNullOrEmpty(site.VerifiedPlan) &&
                                DuetOwner.SameWeb(x.Principal,DuetOwner.Email(owner))){
                                string after=await Task.Run(()=>ownerOf(x.Slot,entry));
                                if(closed || x.Retired || Store.Get(x.Slot)!=x || x.Binding!=Binding(x.Slot))continue;
                                if(owner!=after){
                                    blocked.Add(x.Id);x.Previous=true;x.State="Claude のアカウントを再確認してください";
                                    x.Due=DateTime.UtcNow.AddMinutes(2);continue;
                                }
                                plan=site.VerifiedPlan;
                            }
                            if(DuetHistory.Available(pair,DateTime.UtcNow)){
                                blocked.Remove(x.Id);Store.Observe(x,pair);
                            }
                            else{
                                x.Previous=true;
                                x.State=site.Failure;
                                if(checkWeb)blocked.Add(x.Id);
                                if(checkWeb)x.Due=DateTime.UtcNow.AddMinutes(2);
                            }
                        }
                    }catch{if(!String.IsNullOrEmpty(x.Principal))blocked.Add(x.Id);x.State="接続を確認してください";x.Previous=true;}
                    finally{
                        active=null;
                        BindPlan();
                        if(!closed){
                            if(x.Id==planLink){
                                PlanCache.ClaudePage(x.Id,x.Cli,plan,DateTime.UtcNow);
                                if(PlanUpdated!=null)PlanUpdated();
                            }
                            refresh();
                        }
                    }
                    if(!closed)await Task.Delay(800);
                }
            }catch{}finally{busy=false;}
        }
        static async void Watch(Task task){try{await task;}catch{}}
        public void Dispose(){
            closed=true;
            BindPlan();
            if(active!=null)active.Dispose();
        }
    }
}
