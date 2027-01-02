using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Isolated local stores, synthetic quotas and an in-memory Apps Script double.
    // This test never contacts Google or reads the user's receipt cache.
    internal static class MailRelayTests
    {
        const string Deployment="unit-Example_1234567890XYZ";
        const string Owner="owner@example.invalid", Recipient="peer@example.invalid";
        const string PrivateText="Private-fixture-session-data";
        static int count;
        static void Check(bool ok,string label){
            if(!ok)throw new Exception("Mail link fixture: "+label);
            count++;
        }
        static void Reject(Action a,string label){
            try{a();}
            catch(FormatException){count++;return;}
            catch(InvalidOperationException){count++;return;}
            catch(CryptographicException){count++;return;}
            throw new Exception("Expected rejection: "+label);
        }
        static void Envelope(){
            var now=DateTime.UtcNow;
            var link=new MailLink{Id=Guid.NewGuid().ToString("N"),Providers=new[]{"Codex"},Quotas=true};
            MailEnvelope.KeyPair(link);
            Check(link.Public.Length==342 && link.Private!="" && MailEnvelope.Pin(link.Public).Length==64,"key generation");
            var q=new PromptItem{Kind="quota",Provider="Codex",Utc=now,Text="5時間   残り 0%"};
            Func<PromptItem,string> pack=i=>MailEnvelope.Pack(link,new List<PromptItem>{i},now);
            var wrapped=pack(q);
            Check(wrapped.Length<=7000 && Convert.FromBase64String(wrapped).Length>256 && wrapped!=pack(q),"fresh sealed payload");
            var row=MailEnvelope.Unpack(link,wrapped,now).Single();
            Check(row.SharedUtc==now && row.Utc==now && row.Text==q.Text && row.Kind==q.Kind && row.Provider==q.Provider,"quota round trip");
            var b=Convert.FromBase64String(wrapped);
            b[b.Length/2]^=4;
            Reject(()=>MailEnvelope.Unpack(link,Convert.ToBase64String(b),now),"changed ciphertext");
            Reject(()=>MailEnvelope.Unpack(link,wrapped.Substring(0,200),now),"truncated frame");
            Reject(()=>MailEnvelope.Unpack(link,wrapped,now.AddDays(2)),"stale frame");
            Reject(()=>MailEnvelope.Unpack(link,wrapped,now.AddMinutes(-10)),"future frame");
            var wrong=new MailLink{Id=link.Id};MailEnvelope.KeyPair(wrong);
            Reject(()=>MailEnvelope.Unpack(wrong,wrapped,now),"wrong key");
            wrong.Private=link.Private;wrong.Id=Guid.NewGuid().ToString("N");
            Reject(()=>MailEnvelope.Unpack(wrong,wrapped,now),"wrong invite");
            foreach(var kind in new[]{"prompt","manual","template","task","billing","quota"})
                Reject(()=>pack(new PromptItem{Provider="Codex",Kind=kind,Utc=now,Text=PrivateText}),"reject non-aggregate "+kind);
            q.Session=PrivateText;Reject(()=>pack(q),"no session ID");q.Session="";
            q.Provider="Grok";Reject(()=>pack(q),"wrong provider");q.Provider="Codex";
            link.Quotas=false;Reject(()=>pack(q),"unapproved quota");link.Quotas=true;
            var month=Activity.Period(now);
            var a=new Activity{Provider="Codex",Month=month,Count=12,Days=1,Utc=now}.Item();
            var plan=new AccountData{Provider="Codex",Month=month,Stamp=now,Plan="Plus"}.Item();
            var paid=new AccountData{Provider="Codex",Month=month,Stamp=now,Jpy=1500,PaidDay=month+"-01"}.Item();
            Reject(()=>pack(a),"unapproved conversations");
            Reject(()=>pack(plan),"unapproved plan");Reject(()=>pack(paid),"unapproved payment");
            link.Plans=true;Reject(()=>pack(paid),"plan does not grant payment");
            link.Plans=false;link.Payments=true;Reject(()=>pack(plan),"payment does not grant plan");
            link.Counts=link.Plans=true;
            var ok=MailEnvelope.Pack(link,new List<PromptItem>{a,q,plan,paid},now);
            Check(MailEnvelope.Unpack(link,ok,now).Count==4,"selected scope");
            Reject(()=>MailEnvelope.Pack(link,Enumerable.Repeat(q,81).ToList(),now),"row cap");
        }

        static void RegionalSettings(){
            var sender=DateTime.UtcNow;
            var viewer=sender.AddMinutes(-2);
            var link=new MailLink{Id=Guid.NewGuid().ToString("N"),Providers=new[]{"Codex"},Quotas=true};
            MailEnvelope.KeyPair(link);
            var snap=new Snapshot{Loaded=sender};
            snap.Quotas.Add(new Quota{Provider="Codex",Label="5時間",Utc=sender,Remaining=58.4,Detail="test"});
            var thread=System.Threading.Thread.CurrentThread;
            var original=thread.CurrentCulture;
            var nonLatin=(System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            nonLatin.NumberFormat.NumberDecimalSeparator="\u066b";
            string blob;
            try{
                thread.CurrentCulture=nonLatin;
                var rows=AccountData.ForShare(snap,link.Scope());
                Check(rows.Single().Text=="5時間   残り 58.4%","stable quota wire format across locales");
                blob=MailEnvelope.Pack(link,rows,sender);
            }finally{thread.CurrentCulture=original;}
            var received=MailEnvelope.Unpack(link,blob,viewer);
            var peer=new Peer{Name="招待 / Guest",Folder="link",Secret="encrypted",Enabled=true};
            var v=new MailView{Peer=peer,Status="受信中",Items=received};
            var member=MemberUsage.Build(peer,received,0,viewer,fromMail:true);
            var q=member.Cells.Single().Quotas.Single();
            Check(q.Remaining==58.4 && q.Utc==sender && TeamGrid.Current(q,false,viewer),"two-minute skew keeps original observation");
            Check(PromptCenter.GrantedItems(v,viewer).Count()==1,"mail history uses same time tolerance");
            Check(MemberUsage.Build(peer,received,0,viewer).Cells.Count==0,"future file records still rejected");
            Check(MemberUsage.Build(peer,received,0,viewer.AddTicks(-1),fromMail:true).Cells.Count==0,"clock skew over two minutes rejected");
            Check(!PromptCenter.GrantedItems(v,viewer.AddTicks(-1)).Any(),"future history rejected");
            Reject(()=>MailEnvelope.Unpack(link,blob,viewer.AddTicks(-1)),"future payload rejected");
            received[0].Text="5時間   残り 58,4%";
            Check(MemberUsage.Build(peer,received,0,viewer,fromMail:true).Cells.Single().Quotas.Single().Remaining==58.4,
                "previous comma format remains readable");
        }

        // Before named periods were added, v1 readers understood only these fields.
        sealed class V1Frame {
            public int v{get;set;}public string id{get;set;}public long at{get;set;}public string[][] rows{get;set;}
        }
        static void ClaudeWindows(){
            const string ai="Claude Code",source="Claude Code /usage";
            var now=DateTime.UtcNow;
            var link=new MailLink{Id=Guid.NewGuid().ToString("N"),Providers=new[]{ai,"Codex"},Quotas=true};
            MailEnvelope.KeyPair(link);
            var snap=new Snapshot{Loaded=now};
            snap.Quotas.Add(new Quota{Provider=ai,Utc=now,Label="Opus 5時間",Remaining=45,Detail="Claude Desktop local"});
            snap.Quotas.Add(new Quota{Provider=ai,Utc=now,Label="Fable/Mythos",Remaining=30,
                Detail="Claude Web 表示値（CLI とのアカウント未照合・共有対象外・更新時刻不明）"});
            string[] labels={"7日","Opus","Fable/Mythos","Opus 5時間","Fable/Mythos 5時間","Fable 5.2",PrivateText,"Mythos 5.2 日間"};
            foreach(string label in labels)snap.Quotas.Add(new Quota{Provider=ai,Utc=now,Label=label,Detail=source,Remaining=12+snap.Quotas.Count});
            snap.Quotas.Add(new Quota{Provider="Codex",Utc=now,Label="Opus 5時間",Remaining=31,Detail=source});
            var items=AccountData.ForShare(snap,link.Scope());
            Check(items.Count==9 && items.Last().Text=="枠 1   残り 31%" && items.All(i=>!i.Text.Contains(PrivateText)),
                "exclude web, desktop, private labels and wrong provider");
            var f=MailEnvelope.ToFrame(link,items,now);
            string[] windows={null,null,"Fable/Mythos","Opus 5時間","Fable/Mythos 5時間",null,null,"Mythos 5.2 日間",null};
            Check(f.windows.SequenceEqual(windows),"only extended Claude meters carry an encrypted label");
            var js=new JavaScriptSerializer();
            var old=js.Deserialize<V1Frame>(js.Serialize(f));
            Check(old.v==1 && old.id==link.Id && old.at==now.Ticks && old.rows.Length==items.Count &&
                old.rows.All(r=>r.Length==4) && old.rows.Select(r=>r[3].Split(new[]{"   "},StringSplitOptions.None)[0])
                    .SequenceEqual(new[]{"7日","Opus","枠 2","枠 3","枠 4","Fable 5.2","枠 6","枠 7","枠 1"}),
                "v1 readers retain historical labels and ordinal slots");
            var plain=js.Deserialize<MailEnvelope.Frame>(js.Serialize(old));
            Check(MailEnvelope.FromFrame(link,plain,now).Select(i=>i.Text).SequenceEqual(old.rows.Select(r=>r[3])),
                "an old frame never acquires inferred model names");
            var blob=MailEnvelope.Pack(link,items,now);
            var received=MailEnvelope.Unpack(link,blob,now);
            Check(received.Select(i=>i.Text).SequenceEqual(items.Select(i=>i.Text)) && !blob.Contains("Mythos"),
                "encrypted model periods and values round trip");
            var view=MemberUsage.Build(new Peer{Name="Test",Folder="link",Secret="encrypted",Enabled=true},received,0,now,true);
            var meters=view.Cells.Single(c=>c.Provider==ai).Quotas;
            Check(meters.Count==8 && meters.Single(q=>q.Label=="Opus 5時間").Remaining==17 &&
                meters.Single(q=>q.Label=="Fable/Mythos").Remaining==16 &&
                meters.Single(q=>q.Label=="Fable/Mythos 5時間").Remaining==18 &&
                meters.Any(q=>q.Label=="枠 6"),"member table keeps separate periods without relabeling unknown slots");
            var legacy=link.Scope();legacy.NamedWindows=false;
            Check(AccountData.ForShare(snap,legacy).Skip(1).All(i=>i.Text.StartsWith("枠 ")),"folder shares stay anonymous");
            legacy.NamedWindows=true;
            foreach(var q in snap.Quotas.Where(q=>q.Detail==source))q.Detail="JSON";
            Check(AccountData.ForShare(snap,legacy).Skip(1).All(i=>i.Text.StartsWith("枠 ")),"external feed cannot opt in");
            foreach(string bad in new[]{"","Other","Fable","Fable/Mythos\n","Opus 6時間","Opus 5時間 "+PrivateText,PrivateText}){
                f.windows[2]=bad;
                Reject(()=>MailEnvelope.FromFrame(link,f,now),"invalid window name");
            }
            f.windows[2]=windows[2];
            foreach(int n in new[]{0,1,8}){
                f.windows[n]="Fable/Mythos";
                Reject(()=>MailEnvelope.FromFrame(link,f,now),"window on common, named or unrelated row");
                f.windows[n]=null;
            }
            f.windows=new string[1];
            Reject(()=>MailEnvelope.FromFrame(link,f,now),"window count must match");
            f.windows=null;
            f.rows[2][3]=items[2].Text;
            Reject(()=>MailEnvelope.FromFrame(link,f,now),"raw extensions outside compatible rows rejected");
            link.Quotas=false;
            Reject(()=>MailEnvelope.Pack(link,items,now),"named windows require quota consent");
        }

        sealed class Script
        {
            internal readonly string Admin=MailEnvelope.Token();
            internal string Id="",Pub="",Claim="",Read="",Write="",Blob="",State="";
            internal int Calls;
            internal bool DeclineStop;
            internal Action WhileAccepting,DuringGet,DuringPut;
            internal string Until="";
            internal bool Expired;
            internal string Fragment{get{return String.Join(".",Deployment,Id,Claim,MailEnvelope.Pin(Pub));}}
            internal Map Invoke(string deployment,object payload){
                Calls++;
                string wire=Encoding.UTF8.GetString(RelayHttp.Encode(payload));
                Check(deployment==Deployment && wire.Length<=8192 && !wire.Contains(PrivateText) &&
                    wire.All(c=>c>=32 && c<=126),"wire bound and scope");
                var r=(Map)new JavaScriptSerializer().DeserializeObject(wire);
                var op=(string)r["op"];
                var schema=new Dictionary<string,string>{{"ping","admin"},{"invite","admin id claim read to pub"},
                    {"preview","id claim"},{"accept","id claim write days blob"},{"put","id write blob"},
                    {"get","id read"},{"stop","id write"},{"remove","id read"}};
                var keys=("op "+schema[op]).Split(' ');
                Check(keys.Length==r.Count && keys.All(r.ContainsKey),"exact schema "+op);
                foreach(var k in keys.Where(k=>new[]{"admin","read","write","claim"}.Contains(k)))
                    Check(Regex.IsMatch((string)r[k],@"\A[a-f0-9]{64}\z"),"token shape");
                if(r.ContainsKey("admin") && (string)r["admin"]!=Admin)throw new InvalidOperationException("invalid");
                if(r.ContainsKey("id") && op!="invite" && (string)r["id"]!=Id)throw new InvalidOperationException("expired");
                if(r.ContainsKey("read") && op!="invite" && (string)r["read"]!=Read)throw new InvalidOperationException("invalid");
                if(r.ContainsKey("write") && op!="accept" && (string)r["write"]!=Write)throw new InvalidOperationException("invalid");
                if(r.ContainsKey("claim") && op!="invite" && (State!="waiting" || (string)r["claim"]!=Claim))
                    throw new InvalidOperationException("claimed");
                var reply=new Map{{"ok",true}};
                if(Expired && (op=="put" || op=="get"))
                    return RelayHttp.Decode(new MemoryStream(Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"expired\"}")));
                switch(op){
                    case "ping":reply["owner"]=Owner;break;
                    case "invite":
                        Check((string)r["to"]==Recipient,"recipient");
                        Id=(string)r["id"];Pub=(string)r["pub"];Claim=(string)r["claim"];Read=(string)r["read"];
                        Check(Id.Length==32 && Pub.Length==342 && Claim!=Read && Read!=Admin && Admin!=Claim,"distinct permissions");
                        State="waiting";break;
                    case "preview":reply["owner"]=Owner;reply["pub"]=Pub;break;
                    case "accept":
                        Write=(string)r["write"];
                        Check((int)r["days"]==7 && Write!=Claim && Write!=Read && Write!=Admin,"approved scope lifetime");
                        State="active";Blob=(string)r["blob"];
                        if(WhileAccepting!=null)WhileAccepting();
                        break;
                    case "put":
                        if(State!="active")throw new InvalidOperationException("expired");
                        if(DuringPut!=null)DuringPut();
                        Blob=(string)r["blob"];break;
                    case "get":
                        if(DuringGet!=null)DuringGet();
                        reply["state"]=State;reply["blob"]=State=="active"?Blob:"";
                        if(Until!="")reply["until"]=Until;
                        break;
                    case "stop":
                        if(DeclineStop)throw new InvalidOperationException("busy");
                        State="stopped";Blob="";break;
                    case "remove":State="";Id=Blob="";break;
                }
                return reply;
            }
        }
        static void AtRest(string root,params string[] secrets){
            var settings=File.ReadAllText(Path.Combine(root,"mail-links.v1"));
            Check(settings.Contains("\"sealed\"") && secrets.Where(t=>!string.IsNullOrEmpty(t)).All(s=>!settings.Contains(s)),"protected local store");
        }
        static void Link(string temp){
            var script=new Script();
            var home=Path.Combine(temp,"a");var other=Path.Combine(temp,"b");
            var viewer=new MailRelay(home,script.Invoke);var sender=new MailRelay(other,script.Invoke);
            Check(viewer.Configure("https://script.google.com/macros/s/"+Deployment+"/exec",script.Admin)==Owner,"confirmed owner");
            Reject(()=>viewer.Invite("Guest",Recipient+"\r\nCc: unknown@example.invalid"),"recipient injection");
            Reject(()=>viewer.Invite("自分",Recipient),"reserved name");
            Check(script.Calls==1,"invalid invite stays local");
            viewer.Invite("Guest",Recipient);
            var pending=viewer.Load().Links.Single();
            Check(!pending.Sending && pending.Private!="" && pending.Public==script.Pub && pending.Token==script.Read &&
                pending.State=="許諾待ち" && pending.Id==script.Id,"pending invitation");
            AtRest(home,script.Admin,Owner,Recipient,script.Read,script.Claim,script.Pub,pending.Private,script.Fragment);
            var now=DateTime.UtcNow;
            var snap=new Snapshot{Loaded=DateTime.Now};
            snap.Rows.Add(new Row{Id=PrivateText,Title=PrivateText,Provider="Codex",Utc=now});
            snap.Quotas.Add(new Quota{Provider="Codex",Label="5時間",Remaining=57,Detail=PrivateText,Utc=now});
            snap.Quotas.Add(new Quota{Provider="Kimi",Label="週間",Remaining=16,Detail=PrivateText,Utc=now});
            viewer.SyncOne(pending,snap);
            Check(viewer.Inbox().Single().Items.Count==0 && script.Blob=="","nothing before consent");
            string uri=script.Fragment;
            Reject(()=>sender.Preview(uri.Substring(0,uri.Length-64)+MailEnvelope.Token()),"wrong public key pin");
            var link=sender.Preview(uri);
            Check(link.Sending && link.Name==Owner && link.Private=="" && link.Public==script.Pub &&
                link.Providers.Length==0 && !link.Quotas && !link.Counts && !link.Plans && !link.Payments,"preview with no permission by default");
            Check(sender.Load().Links.Count==0 && script.State=="waiting","preview does not accept");
            Reject(()=>sender.Accept(link,uri,7,snap),"no providers or permissions");
            link.Providers=new[]{"Codex"};
            Reject(()=>sender.Accept(link,uri,7,snap),"no permissions");
            link.Quotas=true;
            Reject(()=>sender.Accept(link,uri,15,snap),"invalid duration");
            Reject(()=>sender.Accept(link,uri.Substring(0,uri.Length-64)+MailEnvelope.Token(),7,snap),"changed invite");
            Check(script.State=="waiting" && script.Blob=="","invalid accept does not transfer");
            sender.Accept(link,uri,7,snap);
            var outgoing=sender.Load().Links.Single();
            Check(outgoing.Sending && outgoing.Token==script.Write && !outgoing.Stopping && outgoing.Quotas &&
                !outgoing.Counts && !outgoing.Plans && !outgoing.Payments && outgoing.Until>now.AddDays(6).Ticks &&
                outgoing.Until<=DateTime.UtcNow.AddDays(7).Ticks,"explicit seven day grant");
            AtRest(other,script.Admin,Owner,Recipient,script.Pub,script.Read,script.Claim,script.Write,script.Blob,uri);
            Check(script.Blob!="" && script.State=="active","accepted");
            Reject(()=>sender.Preview(uri),"one-time claim");
            viewer.SyncOne(pending,snap);
            var inbox=viewer.Inbox().Single();var q=inbox.Items.Single();
            Check(PromptCenter.GrantedItems(inbox,DateTime.UtcNow).Single()==q,"received history sees active grant");
            Check(!PromptCenter.GrantedItems(inbox,DateTime.UtcNow.AddDays(2)).Any(),"expired history hidden");
            var denied=new MailView{Peer=inbox.Peer,Status="共有終了",Items=inbox.Items};
            Check(!PromptCenter.GrantedItems(denied,DateTime.UtcNow).Any(),"closed history hidden");
            denied.Status="受信中";denied.Errors=1;
            Check(!PromptCenter.GrantedItems(denied,DateTime.UtcNow).Any(),"invalid history hidden");
            denied.Errors=0;denied.Items=new List<PromptItem>{new PromptItem{Kind="prompt",Provider="Codex",Text="blocked",Utc=DateTime.UtcNow,SharedUtc=DateTime.UtcNow}};
            Check(!PromptCenter.GrantedItems(denied,DateTime.UtcNow).Any(),"never display prompt on mail grant");
            Check(q.Provider=="Codex" && q.Kind=="quota" && q.Text=="5時間   残り 57%" && q.Session=="" &&
                q.SharedUtc>=now && q.Utc==now,"only approved provider and fields");
            Check(inbox.Peer.Name.Contains("Guest") && inbox.Errors==0 && !String.IsNullOrEmpty(inbox.Peer.Secret),"member view");
            snap.Quotas[0].Remaining=0;
            sender.SyncOne(outgoing,snap);
            viewer.SyncOne(pending,null);
            Check(viewer.Inbox().Single().Items.Single().Text=="5時間   残り 57%","revocation check does not import new usage");
            viewer.SyncOne(pending,snap);
            Check(viewer.Inbox().Single().Items.Single().Text=="5時間   残り 0%","automatic refresh and zero");
            AtRest(home,Owner,Recipient,pending.Private,script.Blob,script.Admin,script.Read,PrivateText);
            var backup=script.Blob;script.Blob="invalid";
            Reject(()=>viewer.SyncOne(pending,snap),"reject damaged snapshot");
            Check(viewer.Inbox().Single().Items.Count==0,"no stale record after rejected snapshot");
            script.Blob=backup;
            viewer.SyncOne(pending,snap);
            Check(viewer.Inbox().Single().Items.Count==1,"valid response restores view");
            script.DeclineStop=true;
            Reject(()=>sender.Stop(outgoing.Id),"offline stop");
            Check(sender.Load().Links.Single().Stopping,"offline stop remains locally disabled");
            script.DeclineStop=false;
            sender.SyncOne(outgoing,snap);
            Check(sender.Load().Links.Count==0 && script.State=="stopped" && script.Blob=="","stop immediately");
            int calls=script.Calls;sender.SyncOne(outgoing,snap);
            Check(script.Calls==calls,"no more updates after stop");
            viewer.SyncOne(pending,null);
            Check(viewer.Inbox().Single().Items.Count==0 && viewer.Load().Links.Single().State=="共有終了","stop clears receiving view");
            viewer.Stop(pending.Id);
            Check(viewer.Inbox().Count==0 && script.Id=="","remove receiver");
            viewer.Disconnect();
            Check(viewer.Load().Admin=="" && viewer.Load().Owner=="","disconnect clears setup");
        }
        static void WaitingForFirstScan(string temp){
            var script=new Script();
            var viewer=new MailRelay(Path.Combine(temp,"c"),script.Invoke);
            var other=Path.Combine(temp,"d");var sender=new MailRelay(other,script.Invoke);
            viewer.Configure(Deployment,script.Admin);viewer.Invite("Guest",Recipient);
            var link=sender.Preview(script.Fragment);
            link.Providers=new[]{"Codex"};link.Quotas=true;
            var snap=new Snapshot{Loaded=DateTime.Now};
            snap.Quotas.Add(new Quota{Provider="Kimi",Label="週間",Utc=DateTime.UtcNow,Remaining=17});
            Check(sender.Accept(link,script.Fragment,7,snap),"cold approval advises manual refresh");
            var pending=viewer.Load().Links.Single();
            var epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
            var end=(long)(DateTime.UtcNow.AddDays(7)-epoch).TotalMilliseconds;
            script.Until=end.ToString(System.Globalization.CultureInfo.InvariantCulture);
            viewer.SyncOne(pending,snap);
            Check(viewer.Load().Links.Single().Until==epoch.AddMilliseconds(end).Ticks,"empty acceptance still uses relay deadline");
            var view=viewer.Inbox().Single();
            Check(view.Status==MailRelay.AwaitingData && view.Items.Count==0 && view.Errors==0,"accepted before approved data arrived");
            Check(sender.Load().Links.Single().State==MailRelay.AwaitingData,"sender awaiting first scan");
            int before=script.Calls;
            Check(sender.Tick(snap).Wait(5000) && sender.Tick(snap,true).Wait(5000) && script.Calls==before,"no redundant empty frames");
            snap.Quotas.Add(new Quota{Provider="Codex",Label="5時間",Utc=DateTime.UtcNow,Remaining=0});
            Check(sender.Tick(snap,true).Wait(5000) && script.Calls==before+1,"send first data without five minute delay");
            Check(sender.Tick(snap,true).Wait(5000) && script.Calls==before+1,"normal send interval restored");
            viewer.SyncOne(pending,snap);
            view=viewer.Inbox().Single();
            Check(view.Status=="受信中" && view.Items.Single().Text=="5時間   残り 0%","zero is data");
            var member=MemberUsage.Build(view.Peer,view.Items,view.Errors,DateTime.UtcNow);
            Check(member.Cells.Single().Provider=="Codex" && member.Cells.Single().Quotas.Single().Remaining==0,"approved dashboard cell");
            snap.Quotas.RemoveAt(1);
            sender.SyncOne(link,snap);viewer.SyncOne(pending,snap);
            Check(viewer.Inbox().Single().Status==MailRelay.AwaitingData && viewer.Inbox().Single().Items.Count==0,"invalidate disappeared data");
            sender=new MailRelay(other,script.Invoke);
            before=script.Calls;
            Check(sender.Tick(snap).Wait(5000) && script.Calls==before,"restart while waiting stays local");
            sender.Stop(link.Id);viewer.Stop(pending.Id);
            viewer.Invite("Guest",Recipient);link=sender.Preview(script.Fragment);
            link.Providers=new[]{"Codex"};link.Quotas=true;
            script.WhileAccepting=()=>sender.Stop(link.Id);
            sender.Accept(link,script.Fragment,7,snap);
            Check(sender.Load().Links.Single().Stopping,"stop during accept remains stopped");
            snap.Quotas.Add(new Quota{Provider="Codex",Label="5時間",Utc=DateTime.UtcNow,Remaining=40});
            sender.SyncOne(link,snap);
            Check(script.State=="stopped" && sender.Load().Links.Count==0,"late first scan cannot revive a grant");
            viewer.Stop(link.Id);
            viewer.Invite("Guest",Recipient);link=sender.Preview(script.Fragment);
            link.Providers=new[]{"Codex"};link.Quotas=true;
            script.WhileAccepting=null;
            sender.Accept(link,script.Fragment,7,new Snapshot());
            script.Expired=true;
            pending=viewer.Load().Links.Single();
            viewer.SyncOne(pending,snap);
            sender.SyncOne(link,snap);
            Check(viewer.Inbox().Single().Status=="共有終了" && sender.Load().Links.Single().State=="共有終了","expired while waiting");
            before=script.Calls;
            sender.SyncOne(link,snap);viewer.SyncOne(pending,snap);
            Check(script.Calls==before,"expired grant is not polled or sent again");
        }
        static Snapshot Reading(int n){
            var snap=new Snapshot{Loaded=DateTime.Now};
            snap.Quotas.Add(new Quota{Provider="Codex",Label="5時間",Remaining=n,Utc=DateTime.UtcNow});
            return snap;
        }
        static void RequestedRefresh(string root){
            var script=new Script();
            var viewer=new MailRelay(Path.Combine(root,"e"),script.Invoke);
            var sender=new MailRelay(Path.Combine(root,"f"),script.Invoke);
            viewer.Configure(Deployment,script.Admin);viewer.Invite("Guest",Recipient);
            var link=sender.Preview(script.Fragment);
            link.Providers=new[]{"Codex"};link.Quotas=true;
            var initial=Reading(0);
            Check(!sender.Accept(link,script.Fragment,7,initial),"zero is confirmed, no warning");
            var items=AccountData.ForShare(initial,link.Scope());
            Check(MailRelay.NeedsRefresh(link,initial,items,DateTime.UtcNow.AddMinutes(31)),"old observation warns");
            link.Counts=true;
            Check(MailRelay.NeedsRefresh(link,initial,items,DateTime.UtcNow),"missing authorized counts warn");
            link.Counts=false;
            var peer=viewer.Load().Links.Single();
            viewer.SyncOne(peer,initial);
            int before=script.Calls;
            Check(sender.Tick(Reading(28),freshUsage:true).Wait(5000) && script.Calls==before+1,
                "requested upload bypasses five minute interval after consent");
            System.Threading.Tasks.Task queued=null;
            script.DuringGet=()=>{
                script.DuringGet=null;
                queued=viewer.Tick(initial,freshUsage:true);
            };
            var maintenance=viewer.Tick(null);
            Check(maintenance.Wait(5000) && queued==maintenance && script.Calls==before+3,
                "scheduled request during maintenance waits for a second get");
            Check(viewer.Inbox().Single().Items.Single().Text=="5時間   残り 28%","new reading arrives after maintenance");
            before=script.Calls;
            script.DuringPut=()=>{
                script.DuringPut=null;
                sender.Tick(Reading(45),freshUsage:true);
                queued=sender.Tick(Reading(78),freshUsage:true);
            };
            var first=sender.Tick(Reading(39),freshUsage:true);
            Check(first.Wait(5000) && first==queued && script.Calls==before+2,"coalesce repeated requests");
            Check(viewer.Tick(initial,freshUsage:true).Wait(5000) &&
                viewer.Inbox().Single().Items.Single().Text=="5時間   残り 78%","newest queued reading wins");
            before=script.Calls;
            script.DuringPut=()=>{
                script.DuringPut=null;
                sender.Tick(Reading(87),freshUsage:true);
                sender.Stop(link.Id);
            };
            Check(sender.Tick(Reading(82),freshUsage:true).Wait(5000) && script.Calls==before+2 &&
                script.State=="stopped" && script.Blob=="" && sender.Load().Links.Count==0,
                "stop supersedes a queued publication");
        }
        static void Main(){
            Envelope();
            RegionalSettings();
            ClaudeWindows();
            string temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            string root=Path.GetFullPath(Path.Combine(temp,"mail-relay-fixture-"+Guid.NewGuid().ToString("N")));
            if(!String.Equals(Path.GetDirectoryName(root),temp,StringComparison.OrdinalIgnoreCase) ||
                Directory.Exists(root) || File.Exists(root))throw new IOException("Unsafe fixture location.");
            Directory.CreateDirectory(root);
            try{Link(root);WaitingForFirstScan(root);RequestedRefresh(root);}
            finally{
                foreach(var sub in new[]{"a","b","c","d","e","f"}){
                    string dir=Path.Combine(root,sub);
                    if(!Directory.Exists(dir) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint)!=0)continue;
                    File.Delete(Path.Combine(dir,"mail-links.v1"));Directory.Delete(dir);
                }
                Directory.Delete(root);
            }
            Console.WriteLine("Mail link: "+count+" offline checks passed. No email sent.");
        }
    }
}
