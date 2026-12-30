using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    // Test-only home tree, synthetic IDs and observations. No Poll, Fetch,
    // subprocess, browser, external service or existing sign-in is used.
    internal static class ProfileRunTests
    {
        static int checks;
        static void Check(bool ok,string label){
            if(!ok)throw new Exception("Login profile: "+label);
            checks++;
        }
        static void Reject(Action action,string label){
            try{action();}
            catch(InvalidDataException){checks++;return;}
            catch(IOException){checks++;return;}
            catch(InvalidOperationException){checks++;return;}
            throw new Exception("Unexpected acceptance: "+label);
        }
        static void Addresses(){
            string[] providers={"Codex","Claude Code","Grok","Kimi","Antigravity","Sakana"};
            string[] hosts={"auth.openai.com","claude.ai","accounts.x.ai","auth.kimi.com","accounts.google.com","console.sakana.ai"};
            for(int i=0;i<providers.Length;i++){
                string ai=providers[i],target=hosts[i],tail=i==5?"/cli-auth?port=1":"/login";
                Check(ProfileRun.Allowed(ai,"https://"+target+tail),"official link");
                foreach(string invalid in new[]{"http://"+target+tail,"https://"+target+".invalid"+tail,
                    "https://"+target+"@example.invalid"+tail,"https://name@"+target+tail,"https://"+target+":8080"+tail,
                    "https://"+target+"\\"+tail,"https://"+target+tail+"\n","https://"+hosts[(i+1)%hosts.Length]+tail})
                    Check(!ProfileRun.Allowed(ai,invalid),"invalid address");
            }
            Check(!ProfileRun.Allowed("Sakana","https://console.sakana.ai/api-keys"),"Sakana callback route only");
            Check(!ProfileRun.Allowed("Other","https://claude.ai/"),"unknown AI");
        }
        static void EnvironmentChecks(ProfileRun profile,HashSet<string> folders){
            string home=profile.Home;
            Check(profile.Login && folders.Add(home) && folders.Add(profile.Work) &&
                  Directory.Exists(home) && Directory.Exists(profile.Work) &&
                  !Directory.EnumerateFileSystemEntries(profile.Work).Any(),"isolated work and home");
            var root=ProfileRun.Locate(profile.Entry);
            Check(Path.GetDirectoryName(root)==ProfileRun.Root && Path.GetDirectoryName(home)==root &&
                  Path.GetDirectoryName(profile.Work)==root && Directory.GetAccessControl(root).AreAccessRulesProtected,
                  "owner marker and dedicated permissions");
            var env=profile.Env;
            Check(env["HOME"]==home && env["USERPROFILE"]==home && env["HOMEDRIVE"]+env["HOMEPATH"]==home,
                "private Windows and POSIX homes");
            Check(new[]{"APPDATA","LOCALAPPDATA","TEMP","TMP","XDG_CONFIG_HOME","XDG_CACHE_HOME","XDG_DATA_HOME","XDG_STATE_HOME"}
                .All(k=>env[k].StartsWith(home+"\\",StringComparison.OrdinalIgnoreCase)),"private app folders");
            Check(!new[]{"OPENAI_API_KEY","CODEX_HOME","ANTHROPIC_API_KEY","CLAUDE_CONFIG_DIR","XAI_API_KEY","GROK_HOME",
                "KIMI_API_KEY","KIMI_HOME","GEMINI_API_KEY","GOOGLE_APPLICATION_CREDENTIALS","SAKANA_API_KEY"}
                .Any(env.ContainsKey),"credential environment not inherited");
        }
        static void GuardChecks(PersonalEntry first,PersonalEntry other,PersonalBook book){
            var at=ProfileRun.Locate(first);
            var changed=first.Copy();changed.Slot=2;
            Reject(()=>ProfileRun.Locate(changed),"slot mismatch");
            Reject(()=>book.Check(changed,false),"cross-slot registration");
            Check(!ProfileRun.Remove(changed) && Directory.Exists(at),"cross-slot removal");
            changed=first.Copy();changed.Provider="Kimi";
            Reject(()=>new ProfileRun(changed,false),"AI mismatch");
            Check(!ProfileRun.Remove(changed) && Directory.Exists(at),"cross-AI removal");
            changed=first.Copy();changed.Profile="..";
            Check(!ProfileRun.Valid(changed),"invalid profile name");
            changed=first.Copy();changed.Identity="unprotected";
            Check(!ProfileRun.Valid(changed),"invalid identifier");
            changed=first.Copy();changed.Kind="manual";
            Check(!ProfileRun.Valid(changed),"only login profiles");
            changed=first.Copy();changed.Slot=11;
            Check(!ProfileRun.Valid(changed),"reject row eleven");
            changed=other.Copy();changed.Identity=first.Identity;
            Reject(()=>book.Check(changed,false),"duplicate account");
            var repeat=new ProfileRun(first.Copy(),false);
            Check(!repeat.Login && repeat.Home==Path.Combine(at,"home"),"reopen exact home");
            repeat.Identify("demo-1");
            Check(repeat.Identity==first.Identity && !repeat.Changed,"matching identity");
            Reject(()=>repeat.Identify("different"),"identity changed during read");
            Check(repeat.Changed,"change flag");
            var wrong=new ProfileRun(first.Copy(),false);
            Reject(()=>wrong.Identify("different"),"saved identity mismatch");
            Check(wrong.Changed,"saved identity change flag");
            var marker=Path.Combine(at,"owner.bin");
            var original=File.ReadAllBytes(marker);
            try{
                File.WriteAllBytes(marker,File.ReadAllBytes(Path.Combine(ProfileRun.Locate(other),"owner.bin")));
                Reject(()=>ProfileRun.Locate(first),"substituted owner marker");
                Check(!ProfileRun.Remove(first) && Directory.Exists(at),"owner mismatch blocks removal");
            }finally{File.WriteAllBytes(marker,original);}
            var item=Path.Combine(repeat.Work,"synthetic.txt");
            File.WriteAllText(item,"example");
            try{Reject(()=>new ProfileRun(first.Copy(),false),"untrusted work contents");}
            finally{File.Delete(item);}
            int notices=0;
            repeat.Notice=delegate{notices++;};
            repeat.Open("sample","https://auth.openai.com/");
            Check(notices==0,"refresh cannot prompt");
        }
        static void Exercise(string folder,List<PersonalEntry> created){
            string path=Path.Combine(folder,"test-book.bin");
            var book=new PersonalBook(path);
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var profiles=new HashSet<string>();
            var ids=new HashSet<string>();
            var stamp=DateTime.UtcNow;
            for(int slot=1;slot<=10;slot++){
                foreach(string provider in Feeds.Sources){
                    var e=new PersonalEntry{Slot=slot,Provider=provider,Name="Demo "+slot};
                    var profile=new ProfileRun(e,true);
                    created.Add(e);
                    EnvironmentChecks(profile,seen);
                    Check(profiles.Add(e.Profile),"distinct folder name");
                    if(slot==1 && provider=="Codex"){
                        int prompts=0;
                        profile.Notice=(message,url,code,open)=>{if(open)prompts++;};
                        profile.Open("sample","https://auth.openai.com/login");
                        Reject(()=>profile.Open("sample","https://example.invalid"),"invalid sign-in host");
                        Reject(()=>profile.Show("sample","","code\n"),"invalid one-time code");
                        profile.Cancelled=true;
                        profile.Open("sample","https://auth.openai.com/login");
                        Check(prompts==1,"only active sign-in prompts");
                        profile.Cancelled=false;
                    }
                    profile.Identify("demo-"+slot);
                    e.Identity=profile.Identity;
                    Check(ProfileRun.Valid(e) && ids.Add(e.Identity),"namespaced identity");
                    var init=new PersonalReading{Slot=slot,Name=e.Name,Provider=provider,Kind="login",Status="sample"};
                    init.Quotas.Add(new Quota{Provider=provider,Label="synthetic quota",Remaining=created.Count-1,Utc=stamp});
                    e.Initial=init;
                    if(created.Count==1){
                        init.Kind="manual";
                        Reject(()=>book.Check(e,false),"wrong initial method");
                        init.Kind=e.Kind;init.Slot=10;
                        Reject(()=>book.Check(e,false),"wrong initial slot");
                        init.Slot=e.Slot;init.Provider="Kimi";
                        Reject(()=>book.Check(e,false),"wrong initial provider");
                        init.Provider=provider;init.Quotas[0].Provider="Kimi";
                        Reject(()=>book.Check(e,false),"wrong initial quota provider");
                        init.Quotas[0].Provider=provider;
                        init.Name="other display";
                    }
                    book.Save(e,false);
                    if(created.Count==1){
                        init.Quotas[0].Remaining=99;
                        init.Quotas.Clear();
                        init.Name="stale name";
                        var original=book.View(DateTime.UtcNow).Single();
                        Check(original.Quotas.Single().Remaining==0 && original.Name==e.Name,
                              "first observation is detached and uses the saved row name");
                    }
                    Check(book.Get(slot,provider).Initial==null,"initial observations are transient");
                }
            }
            Check(created.Count==60 && seen.Count==120,"ten by six");
            Check(!ProfileRun.Abandoned().Any(x=>created.Any(e=>e.Profile==x.Profile)),"saved connections are not pending cleanup");
            var displayed=book.View(DateTime.UtcNow);
            Check(displayed.Count==60 && displayed[0].Quotas[0].Remaining==0,"all slots with a real zero");
            for(int i=0;i<created.Count;i++){
                var entry=created[i];
                var reading=displayed.Single(x=>x.Provider==entry.Provider && x.Slot==entry.Slot);
                Check(reading.Kind=="login" && reading.Name==entry.Name && reading.Quotas.Count==1 &&
                    reading.Quotas[0].Provider==entry.Provider && reading.Quotas[0].Remaining==i,"correct initial cell");
            }
            displayed[0].Quotas[0].Remaining=88;
            Check(book.View(DateTime.UtcNow)[0].Quotas[0].Remaining==0,"view is independent");
            Check(book.View(stamp.AddMinutes(16)).All(x=>x.Quotas.Count==0 && x.Status=="期限切れ"),"stale readings expire");
            byte[] sealedBook=File.ReadAllBytes(path);
            string plain=Desk.Unseal(sealedBook);
            Check(!Encoding.UTF8.GetString(sealedBook).Contains(created[0].Profile) && plain.Contains(created[0].Profile) &&
                  !plain.Contains("synthetic quota") && !plain.Contains("demo-1"),"no raw ID or usage stored");
            var restored=new PersonalBook(path);
            var pending=restored.View(DateTime.UtcNow);
            Check(!restored.Failed && pending.Count==60 && pending.All(x=>x.Quotas.Count==0 && x.Status=="確認中"),
                "restart restores connections without replaying old values");
            foreach(var entry in created){
                var found=restored.Get(entry.Slot,entry.Provider);
                Check(found!=null && found.Profile==entry.Profile && found.Identity==entry.Identity &&
                    ProfileRun.Locate(found)==ProfileRun.Locate(entry),"restored private connection");
            }
            GuardChecks(restored.Get(1,"Codex"),restored.Get(2,"Codex"),restored);
            var victim=restored.Get(10,"Sakana");
            var victimDir=ProfileRun.Locate(victim);
            File.WriteAllText(Path.Combine(victimDir,"home","example.txt"),"example");
            restored.Save(victim,true);
            Check(ProfileRun.Abandoned().Any(x=>x.Profile==victim.Profile),"retired connection is recoverable for cleanup after restart");
            Check(ProfileRun.Remove(victim) && !Directory.Exists(victimDir) && !ProfileRun.Remove(victim),"unlink exactly one connection");
            var finalBook=new PersonalBook(path);
            Check(finalBook.View(DateTime.UtcNow).Count==59 && finalBook.Get(10,"Sakana")==null &&
                  created.Where(x=>x.Profile!=victim.Profile).All(x=>Directory.Exists(ProfileRun.Locate(x))),"other 59 untouched");
        }
        static void Main(){
            Addresses();
            string old=ProfileRun.Root;
            string scratch=Path.Combine(Path.GetTempPath(),"Sessions-test-"+Guid.NewGuid().ToString("N"));
            string root=Path.Combine(scratch,"profiles");
            if(Directory.Exists(scratch))throw new IOException();
            Directory.CreateDirectory(root);
            var created=new List<PersonalEntry>();
            try{
                ProfileRun.Root=root;
                Exercise(scratch,created);
            }finally{
                try{
                    if(ProfileRun.Root==root){
                        foreach(var entry in created)ProfileRun.Remove(entry);
                        File.Delete(Path.Combine(scratch,"test-book.bin"));
                        Directory.Delete(root,false);
                        Directory.Delete(scratch,false);
                    }
                }finally{ProfileRun.Root=old;}
            }
            Console.WriteLine("Isolated login profiles: "+checks+" offline checks passed.");
        }
    }
}
