using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Pair=System.Collections.Generic.KeyValuePair<string,UsageSessions.PromptItem>;

namespace UsageSessions
{
    // No organisation, browser, credentials, or live mail are needed. Only synthetic local events.
    internal static class WorkMemberTests
    {
        static readonly string[] Work={WorkAi.Copilot,WorkAi.Gemini};
        static int checks;
        static void Check(bool pass,string label){
            if(!pass)throw new Exception(label);
            checks++;
        }
        static void Reject(Action fn,string label){
            try{fn();}catch(FormatException){checks++;return;}
            throw new Exception("accepted "+label);
        }
        static Snapshot Sample(){
            var now=DateTime.UtcNow;
            var data=new Snapshot{Loaded=now.ToLocalTime()};
            var prefs=new WorkPrefs();
            foreach(var ai in Work){
                prefs.Entries.Add(new WorkEvent{Service=ai,Id=Guid.NewGuid().ToString("N"),Utc=now.Ticks});
                data.Rows.Add(new Row{Provider=ai,Id="feed:other",Title="unrelated",Utc=now});
                data.Rows.Add(new Row{Provider=ai,Id="work-ai:invalid",Title="unrelated",Utc=now});
                data.Quotas.Add(new Quota{Provider=ai,Label=ai==WorkAi.Copilot?"契約枠":"週間",
                    Utc=now,Detail=WorkMeters.Primary,Remaining=ai==WorkAi.Copilot?20:70});
                foreach(string detail in new[]{"本人確認・02","JSON","手動入力"})
                    data.Quotas.Add(new Quota{Provider=ai,Label="月間",Utc=now,Detail=detail,Remaining=97});
                data.Quotas.Add(new Quota{Provider=ai,Label="5時間",Utc=now.AddDays(-2),Detail=WorkMeters.Primary,Remaining=34});
            }
            prefs.Entries.Add(new WorkEvent{Service=WorkAi.Gemini,Id=Guid.NewGuid().ToString("N"),Api=true,Tokens=9876,Utc=now.Ticks});
            prefs.Check();prefs.Merge(data);
            return data;
        }
        static void Validate(Peer peer,List<PromptItem> items,bool mail,int copilot){
            Check(items.Count==4 && items.All(i=>i.Kind=="quota" || i.Kind=="activity"),"counts and percentages only");
            Check(items.All(i=>i.Session=="" && !i.Text.Contains("9876") && !i.Text.Contains("unrelated")),"no session content");
            var member=MemberUsage.Build(peer,items,0,DateTime.UtcNow,mail);
            var lines=TeamBoard.Build(peer,items,0,DateTime.UtcNow);
            var report=UsageReport.Build(new Snapshot(),DateTime.Now,true,items.Select(i=>new Pair(peer.Name,i)),false);
            Check(member.Cells.Count==2 && !member.Alert && member.Encrypted && report.Current.Shared==1,"member registration");
            foreach(var ai in Work){
                int n=ai==WorkAi.Gemini?2:1;
                var cell=member.Cells.Single(c=>c.Provider==ai);
                Check(cell.Conversations==n && cell.Quotas.Single().Remaining==(n==1?copilot:70),"member cell "+ai);
                Check(lines.Single(r=>r.Provider==ai).Conversations==n,"team dashboard "+ai);
                Check(report.Providers.Single(p=>p.Name==ai).Count==n,"report "+ai);
            }
        }
        static void Scopes(){
            var data=Sample();
            Check(WorkAi.ShareSources.SequenceEqual(Feeds.Sources.Concat(Work)) &&
                Work.All(ai=>!Feeds.Sources.Contains(ai)) && !WorkAi.ShareSources.Contains("Muse"),"separate sharing grants");
            var grant=new AutoLink{Providers=Feeds.Sources,Counts=true,Quotas=true};
            Check(AccountData.ForShare(data,grant).Count==0,"legacy grants unchanged");
            grant.Providers=Work;grant.Counts=grant.Quotas=false;grant.Plans=grant.Payments=true;
            Check(AccountData.ForShare(data,grant).Count==0,"no personal plans or payments");
            grant.Providers=new[]{WorkAi.Gemini};grant.Counts=true;
            Check(Activity.Parse(AccountData.ForShare(data,grant).Single()).Count==2,"selected recorded sends only");
            grant.Providers=new[]{WorkAi.Copilot};grant.Counts=false;grant.Quotas=true;
            Check(AccountData.ForShare(data,grant).Single().Text=="契約枠   残り 20%","one provider, only 01");
            data.Quotas[0].Detail=WorkMeters.PrimaryFile;
            Check(AccountData.ForShare(data,grant).Single().Text=="契約枠   残り 20%","personal file for 01");
            data.Quotas[0].Label="unlisted";
            Check(!AccountData.ForShare(data,grant).Any(),"only known meter labels");
            var mail=new MailLink{Providers=Work,Quotas=true,Counts=true,Plans=true,Payments=true};
            foreach(string kind in new[]{"activity","task","prompt","account","billing","quota"}){
                var bad=new PromptItem{Provider=WorkAi.Gemini,Utc=DateTime.UtcNow,Kind=kind,Text="private   残り 55%"};
                Reject(()=>MailEnvelope.ToFrame(mail,new List<PromptItem>{bad},DateTime.UtcNow),kind);
            }
            foreach(var row in data.Rows)Check(!ShareTask.Eligible(data,row),"no work task sharing");
        }
        static void Folder(string root){
            var data=Sample();
            var now=DateTime.UtcNow;
            var store=new AutoShare.Store(Path.Combine(root,"private"),()=>now,AccountData.ForShare,Sharing.Publish);
            var link=new AutoLink{Name="demo",Invite=Guid.NewGuid().ToString("N"),Secret=ShareProtection.Generate(),
                Providers=Work,Folder=Directory.CreateDirectory(Path.Combine(root,"shared")).FullName,UntilUtc=now.AddDays(7),Plans=true};
            Reject(()=>store.Start(link,data),"plans only");
            link.Plans=false;link.Counts=link.Quotas=true;
            store.Start(link,data);
            Check(store.Load().Single().Providers.SequenceEqual(Work),"persisted folder grant");
            var peer=new Peer{Name="demo",Enabled=true,Invite=link.Invite,Folder=link.Folder,Secret=link.Secret};
            int errors;
            Validate(peer,Sharing.ReadPeer(peer,out errors),false,20);
            Check(errors==0,"folder read");
            var extra=new PromptItem{Provider=WorkAi.Copilot,Kind="task",Utc=now,Text="完了   test"};
            Reject(()=>Sharing.Publish(link.Folder,link.Id,link.Invite,new List<PromptItem>{extra},false,link.Secret),"folder task");
            now=now.AddMinutes(6);data.Quotas[0].Remaining=0;store.Tick(data);
            Validate(peer,Sharing.ReadPeer(peer,out errors),false,0);
            Check(store.Stop(link.Id) && Sharing.ReadPeer(peer,out errors).Count==0,"folder stop");
        }
        static void Mail(string root){
            const string deploy="unit-Example_1234567890XYZ";
            string fragment="",pub="",blob="",state="waiting";
            Func<string,object,Map> local=(key,value)=>{
                var request=(Map)new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(RelayHttp.Encode(value)));
                var response=new Map();
                switch((string)request["op"]){
                    case "ping":case "preview":response["owner"]="owner@example.invalid";response["pub"]=pub;break;
                    case "invite":pub=(string)request["pub"];fragment=String.Join(".",deploy,request["id"],request["claim"],MailEnvelope.Pin(pub));break;
                    case "accept":case "put":state="active";blob=(string)request["blob"];break;
                    case "get":response["state"]=state;response["blob"]=blob;break;
                    case "stop":state="stopped";blob="";break;
                    case "remove":break;
                    default:throw new InvalidOperationException();
                }
                return response;
            };
            var sender=new MailRelay(Path.Combine(root,"sender"),local);
            var viewer=new MailRelay(Path.Combine(root,"viewer"),local);
            viewer.Configure(deploy,MailEnvelope.Token());viewer.Invite("demo","recipient@example.invalid");
            var pending=viewer.Load().Links.Single();
            var offer=sender.Preview(fragment);var data=Sample();
            viewer.SyncOne(pending,data);
            Check(viewer.Inbox().Single().Items.Count==0 && sender.Load().Links.Count==0,"no pre-consent share");
            offer.Providers=Work;offer.Plans=true;
            Reject(()=>sender.Accept(offer,fragment,7,data),"mail unsupported scope");
            offer.Plans=false;offer.Counts=offer.Quotas=true;
            sender.Accept(offer,fragment,7,data);viewer.SyncOne(pending,data);
            var received=viewer.Inbox().Single();
            Validate(received.Peer,PromptCenter.GrantedItems(received,DateTime.UtcNow).ToList(),true,20);
            Check(FinanceDashboard.FinancePeers(new Pair[0],new[]{received},DateTime.UtcNow).Count==2,"activity only");
            data.Quotas[0].Remaining=82;sender.SyncOne(offer,data);viewer.SyncOne(pending,data);
            received=viewer.Inbox().Single();
            Validate(received.Peer,received.Items,true,82);
            sender.Stop(offer.Id);viewer.SyncOne(pending,data);
            Check(viewer.Inbox().Single().Items.Count==0,"mail stop");
            viewer.Stop(pending.Id);
        }
        static void Options(Form f,bool mail){
            var boxes=f.Controls.OfType<CheckBox>().ToList();
            var choices=boxes.Where(b=>WorkAi.ShareSources.Contains(b.Text)).ToList();
            Check(choices.Count==8 && choices.All(b=>b.Checked==(mail && !WorkAi.Known(b.Text))),"optional new services");
            foreach(var box in choices){
                Check(!f.Controls.Cast<Control>().Any(c=>c!=box && c.Bounds.IntersectsWith(box.Bounds)),"choice overlap "+box.Text);
                Check(TextRenderer.MeasureText(box.Text,box.Font).Width+16<=box.Width,"choice width "+box.Text);
            }
            if(mail){
                const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
                typeof(MailConsent).GetField("pending",flags).SetValue(f,new MailLink());
                typeof(MailConsent).GetMethod("EnableChoices",flags).Invoke(f,new object[]{true});
            }
            foreach(var box in choices)box.Checked=WorkAi.Known(box.Text);
            Check(!boxes.Single(b=>b.Text.StartsWith("契約プラン") || b.Text.StartsWith("プラン名")).Enabled,"unsupported options disabled");
            if(mail){
                var accept=f.Controls.OfType<Button>().Single(b=>b.Text=="許諾して共有");
                Check(accept.Enabled,"opt in to quota");
                boxes.Single(b=>b.Text=="残りの利用枠").Checked=false;
                Check(!accept.Enabled,"empty consent");
                boxes.Single(b=>b.Text=="会話数").Checked=true;
                Check(accept.Enabled,"opt in to counts");
            }
        }
        [STAThread] static void Main(){
            string dir=Path.Combine(Path.GetTempPath(),"ai-work-share-"+Guid.NewGuid().ToString("N"));
            string profile=Path.Combine(dir,"empty");
            typeof(Feeds).GetField("Root",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,profile);
            Check(Feeds.Root==profile && !Directory.Exists(dir),"isolated profile");
            Application.EnableVisualStyles();
            try{
                Scopes();
                using(var consent=new MailConsent("",Sample))Options(consent,true);
                using(var automatic=new AutoShareForm(Sample))Options(automatic,false);
                Folder(dir);Mail(dir);
                Console.WriteLine("Work member sharing: "+checks+" passed");
            }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
        }
    }
}
