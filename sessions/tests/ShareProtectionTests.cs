using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UsageSessions
{
    internal static class ShareProtectionTests
    {
        static int checks;
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception("Share protection check failed: "+label);
            checks++;
        }
        static void Reject(Action test,string label)
        {
            try{test();}
            catch(FormatException){checks++;return;}
            catch(IOException){checks++;return;}
            catch(InvalidDataException){checks++;return;}
            throw new Exception("Unexpectedly accepted: "+label);
        }
        static void Main()
        {
            var dir=Path.Combine(Environment.CurrentDirectory,"protected-fixture-"+Guid.NewGuid().ToString("N"));
            try{Run(dir);Console.WriteLine("Encrypted sharing and approved tasks: "+checks+" checks passed.");}
            finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        }
        static void Run(string dir)
        {
            string cfg=Path.Combine(dir,"private"), dest=Path.Combine(dir,"dest"), other=Path.Combine(dir,"other");
            Directory.CreateDirectory(cfg);Directory.CreateDirectory(dest);Directory.CreateDirectory(other);
            string token=ShareProtection.Generate(),wrong=ShareProtection.Generate(),code=Guid.NewGuid().ToString("N");
            var now=DateTime.UtcNow;
            Check(ShareProtection.Valid(token) && ShareProtection.Valid(wrong) && token!=wrong,"fresh keys");
            Check(!ShareProtection.Valid(code) && !ShareProtection.Valid("") && !ShareProtection.Valid(token+" ") &&
                !ShareProtection.Valid(token.Substring(0,10)+(token[10]=='X'?'Y':'X')+token.Substring(11)),"no passwords, invite or mistyped keys");
            Check(!Invitation.Body(code).Contains("AUBK1."),"no key in invitation");
            var sample=new PromptItem{Provider="Kimi",Kind="prompt",Text="合成データ／Fixture only 🐟",Utc=now};
            var list=new List<PromptItem>{sample};
            Check(Sharing.Check(new PromptItem{Provider="Kimi",Text=token,Utc=now})!="","key is blocked in submitted text");
            string one=Path.Combine(dest,"one"+Sharing.Extension);
            string two=Path.Combine(dest,"two"+Sharing.Extension);
            Sharing.Export(one,list,code,token);
            Sharing.Export(two,list,code,token);
            string body=File.ReadAllText(one);
            Check(body!=File.ReadAllText(two) && !body.Contains("Kimi") && !body.Contains(code) && !body.Contains(token) &&
                !body.Contains("Fixture") && !body.Contains("合成"),"fresh nonce and no plaintext metadata");
            Check(Sharing.InviteOf(one,token)==code,"invitation inside seal");
            Reject(()=>Sharing.Import(one),"sealed as plaintext");
            Reject(()=>Sharing.InviteOf(one,wrong),"foreign key");
            var peer=new Peer{Name="Alias",Enabled=true,Folder=one,Invite=code,Secret=token};
            var legacy=new Peer{Name="Existing",Enabled=false,Folder=other};
            var pending=new Peer{Name="Direct",Enabled=true,Secret=wrong};
            Sharing.SaveAt(cfg,new List<Peer>{legacy,peer,pending});
            string local=Path.Combine(cfg,"share-peers.json");
            string settings=File.ReadAllText(local);
            Check(!settings.Contains(token) && !settings.Contains("Alias") && settings.Contains("protectedPeers"),"peer DPAPI");
            var peers=Sharing.LoadAt(cfg);
            Check(peers.Count==3 && peers[1].Secret==token && peers[0].Secret=="" && peers[2].Secret==wrong,"mixed legacy settings");
            Reject(()=>Sharing.SaveAt(cfg,new List<Peer>{peer,peer}),"repeat key");
            File.Copy(local,Path.Combine(other,"share-peers.json"));
            Reject(()=>Sharing.LoadAt(other),"settings bound to local folder");
            int errors;
            Check(Sharing.ReadPeer(peers[1],out errors).Single().Text==sample.Text && errors==0,"decrypted text");
            int begin=body.LastIndexOf(':')+2;
            foreach(int i in new[]{begin,begin+18,begin+55,body.Length-5})
            {
                string changed=body.Substring(0,i)+(body[i]=='a'?'b':'a')+body.Substring(i+1);
                File.WriteAllText(one,changed);
                Check(Sharing.ReadPeer(peer,out errors).Count==0 && errors==1,"tamper rejected");
            }
            File.WriteAllText(one,body+" ");
            Reject(()=>Sharing.InviteOf(one,token),"trailing data");
            File.Delete(one);
            Sharing.Export(one,list,code);
            Check(Sharing.ReadPeer(peer,out errors).Count==0 && errors==1,"no downgrade to plain on recipient");
            File.Delete(two);File.Delete(one);
            var snap=new Snapshot();
            var r=new Row{Provider="Kimi",Id="desktop:local-only",Title="Do not forward this",Utc=now,State="作業中"};
            snap.Rows.Add(r);
            snap.Rows.Add(new Row{Provider="Kimi",Id="another",Title="Do not share this either",Utc=now,State="不明"});
            snap.Rows.Add(new Row{Provider="Codex",Id=r.Id,Title="Other AI",Utc=now,State="作業中"});
            var task=new ShareTask{Provider=r.Provider,LocalId=r.Id,Label="Reviewed label"};
            Func<AutoLink> link=()=>new AutoLink{Name="Private alias",Folder=dest,Invite=code,Secret=token,UntilUtc=now.AddDays(1),
                Providers=new[]{"Kimi"},Tasks=new[]{task}};
            Func<AutoShare.Store> open=()=>new AutoShare.Store(cfg,()=>now,
                (data,scope)=>{Check(scope.Secret=="" && scope.Tasks.Length==0,"scope separated");return new List<PromptItem>();},
                (folder,id,invite,items,create,key)=>Sharing.Publish(folder,id,invite,items,create,key));
            var invalid=link();invalid.Secret="";
            Reject(()=>open().Start(invalid,snap),"task sent without encryption");
            invalid=link();invalid.Providers=new[]{"Codex"};
            Reject(()=>open().Start(invalid,snap),"unselected provider");
            invalid=link();invalid.Tasks=new[]{new ShareTask{Provider="Kimi",LocalId="feed:dummy",Label="Private"}};
            Reject(()=>open().Start(invalid,snap),"external feed");
            invalid=link();invalid.Tasks=new[]{new ShareTask{Provider="Kimi",LocalId=r.Id,Label=token}};
            Reject(()=>open().Start(invalid,snap),"sensitive label");
            var setup=link();open().Start(setup,snap);
            var path=Path.Combine(dest,"usage-"+setup.Id+Sharing.Extension);
            var stateFile=Path.Combine(cfg,AutoShare.FileName);
            var state=File.ReadAllText(stateFile);
            Check(!state.Contains(token) && !state.Contains(task.LocalId) && !state.Contains(task.Label) && state.Contains("\"version\":2"),"protected activation");
            var sealedValue=File.ReadAllText(path);
            Check(!sealedValue.Contains(task.Label) && !sealedValue.Contains("Kimi") && !sealedValue.Contains(token),"automatic file sealed");
            File.WriteAllText(stateFile,state.Replace("\"version\":2","\"version\":1"));
            Reject(()=>open().Load(),"downgraded activation");
            File.WriteAllText(stateFile,state);
            var stored=open().Load().Single();
            Check(stored.Secret==token && stored.Tasks.Single().LocalId==task.LocalId,"activation after restart");
            peer.Folder=dest;
            var entry=Sharing.ReadPeer(peer,out errors).Single();
            Check(entry.Kind=="task" && entry.Text=="作業中   Reviewed label" && entry.Provider=="Kimi" && errors==0,"only chosen task");
            r.Title="New unreviewed title";r.State="完了";
            now=now.AddMinutes(6);open().Tick(snap);
            Check(Sharing.ReadPeer(peer,out errors).Single().Text=="完了   Reviewed label","fixed name and refreshed status");
            snap.Children.Add(r.Key);open().Tick(snap);
            Check(Sharing.ReadPeer(peer,out errors).Count==0 && errors==0,"child excluded");
            snap.Children.Clear();open().Tick(snap);
            string good=File.ReadAllText(path);
            File.WriteAllText(path,"{}");
            var fresh=open();fresh.Tick(snap);
            Check(fresh.Status(setup.Id).Contains("更新できません") && File.ReadAllText(path)=="{}","replacement rejected");
            File.WriteAllText(path,good);
            Check(fresh.Stop(setup.Id) && open().Load().Count==0,"stop");
            Check(Sharing.ReadPeer(peer,out errors).Count==0 && errors==0 && File.ReadAllText(path).Contains("sealed"),"encrypted tombstone");
            Reject(()=>Sharing.Publish(dest,setup.Id,code,list,false,token),"prompts never in live files");
            var template=ShareWriter.TemplateItem("下書きの定型文",sample.Utc);
            Check(template.Kind=="template" && template.Utc==sample.Utc && template.Provider=="共通","template is a separate kind and time");
            Reject(()=>ShareWriter.TemplateItem(token,sample.Utc),"sensitive template");
            Reject(()=>ShareWriter.TemplateItem("",sample.Utc),"empty template");
            var examples=new List<PromptItem>{template};
            Reject(()=>Sharing.Export(one,examples,code),"no plaintext template export");
            Sharing.Export(one,examples,code,token);
            peer.Folder=one;
            var read=Sharing.ReadPeer(peer,out errors).Single();
            Check(read.Kind=="template" && read.Text==template.Text && errors==0,"template encrypted roundtrip");
            var totals=MonthlyRow.Build(Activity.Period(read.Utc.ToLocalTime()),new List<Activity>(),new List<Bill>(),
                new[]{new KeyValuePair<string,PromptItem>("member",read)});
            Check(totals.All(x=>x.Prompts==0 && x.Manual==0 && x.Tasks==0),"no extra sent count");
            Reject(()=>Sharing.Publish(dest,setup.Id,code,examples,false,token),"no recurring template");
            var dto=ShareProtection.Seal(token,Encoding.UTF8.GetBytes("検証"));
            Check(ShareProtection.Unseal(token,dto)=="検証","short payload");
            File.Delete(path);
            Sharing.Export(path,list,"",wrong);
            pending.Folder=path;
            Check(Sharing.ReadPeer(pending,out errors).Single().Text==sample.Text && errors==0,"direct one-time sharing");
        }
    }
}
