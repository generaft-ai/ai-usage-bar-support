using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace UsageSessions
{
    internal static class SharingTests
    {
        static int count;
        static void Check(bool ok,string name)
        {
            if (!ok) throw new Exception("Failed: "+name);
            count++;
        }
        static void Reject(Action operation,string name)
        {
            try { operation(); }
            catch (IOException) { count++; return; }
            catch (FormatException) { count++; return; }
            catch (ArgumentException) { count++; return; }
            throw new Exception("Accepted "+name);
        }
        static PromptItem Entry(string text,string kind="prompt")
        {
            return new PromptItem { Provider="Test AI",Session="PRIVATE_SESSION",Text=text,Kind=kind,
                Utc=new DateTime(2026,1,2,3,4,5,DateTimeKind.Utc).AddTicks(7890000) };
        }
        public static int Main()
        {
            string root=Path.Combine(Environment.CurrentDirectory,"sharing-fixture-"+Guid.NewGuid().ToString("N"));
            try { Run(root); Console.WriteLine("Sharing: "+count+" checks passed"); return 0; }
            catch (Exception e) { Console.Error.WriteLine("Failed after "+count+" checks: "+e.Message);return 1; }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }
        static void Run(string root)
        {
            string cfg=Path.Combine(root,"local"),dir=Path.Combine(root,"共有"),sub=Path.Combine(dir,"sub");
            Directory.CreateDirectory(sub);
            string path=Path.Combine(dir,"test.ai-share.json");
            string text="見本の文章 🙂\r\n引用符 \" \\ / < >\t & '";
            var items=new List<PromptItem>{Entry(text),Entry(text),Entry(text,"task"),Entry(text,"quota")};
            Check(Sharing.LoadAt(cfg).Count==0 && !Directory.Exists(cfg),"no settings read side effect");
            Sharing.Export(path,items);
            var check=Sharing.Import(path);
            Check(check.Count==3 && check[0].Text==text && check[0].Session=="" && check[0].Provider=="Test AI" &&
                check[0].Utc==items[0].Utc && check[0].Utc.Kind==DateTimeKind.Utc && check[1].Kind=="task" &&
                check[2].Kind=="quota" && Sharing.InviteOf(path)=="","Unicode roundtrip, kind and item dedupe");
            string json=File.ReadAllText(path);
            Check(!json.Contains("PRIVATE_SESSION") && !json.Contains("invite") && !json.Contains("folder") &&
                !json.Contains("SESSION_ALIAS"),"no local metadata in snapshot");
            Reject(()=>Sharing.Export(path,new List<PromptItem>{Entry("other")}),"overwrite");
            Check(File.ReadAllText(path)==json && Directory.GetFiles(dir,"*.tmp").Length==0,"atomic export");
            foreach (string bad in new[]{"local.ai-share.json","../test.ai-share.json",@"\\server\share\fake.ai-share.json",
                "https://example.org/example.ai-share.json",Path.Combine(dir,@"sub\..\test.ai-share.json"),
                path+":alt.ai-share.json",dir+@"\bad<name>.ai-share.json",Path.Combine(dir,"con.ai-share.json"),
                Path.Combine(dir,"log.jsonl"),Path.Combine(dir,".ai-share.json")})
                Reject(()=>Sharing.Export(bad,items),"bad path");
            string f=Path.Combine(sub,"broken.ai-share.json");
            foreach (var malformed in new[]{json+"{}",json.Replace("\"version\":1","\"version\":2"),
                json.Replace("\"version\":1","\"version\":1,\"version\":1"),json.Replace("\"items\":","\"session\":\"x\",\"items\":"),
                json.Replace("\"provider\":","\"prov\\u0069der\":\"duplicate\",\"provider\":"),json.Replace("prompts","other"),
                json.Replace("\"task\"","\"unknown\""),json.Replace(".7890000Z",".7890000+02:00"),
                json.Replace("Test AI","\\uD800"),json.Replace("Test AI","Test AI\\q"),json.Replace("Test AI","Test AI\n"),
                json.Replace("Test AI","Test AI\",\"invite\":\"xxx"),"{\"__type\":\"Unknown\"}","{}","[]","null"})
            {
                File.WriteAllText(f,malformed);
                Reject(()=>Sharing.Import(f),"malformed JSON");
            }
            File.WriteAllBytes(f,new byte[]{0xf0,0xff,0x21});
            Reject(()=>Sharing.Import(f),"bad UTF8");
            File.WriteAllBytes(f,new byte[Sharing.MaxBytes+1]);
            Reject(()=>Sharing.Import(f),"size cap");
            File.Delete(f);
            Reject(()=>Sharing.Export(f,new List<PromptItem>()),"zero prompts");
            Reject(()=>Sharing.Export(f,Enumerable.Range(0,101).Select(i=>Entry("sample"+i)).ToList()),"too many prompts");
            Reject(()=>Sharing.Export(f,Enumerable.Range(0,80).Select(i=>Entry(new string('文',8000)+i)).ToList()),"long prompts");
            Reject(()=>Sharing.Export(f,Enumerable.Range(0,80).Select(i=>Entry(new string('文',7900)+i)).ToList()),"byte cap");
            foreach (var bad in new[]{"","   ","password=example","Authorization: Bearer sample0000",
                "sk-proj-xxxxxxxxxxxxxxxxxx","-----BEGIN OPENSSH PRIVATE KEY-----","private@example.org",
                "C:/Users/private/test","x\u0001","GHp_000000000000000000000000","x\u202E","APIキー：サンプル"})
                Check(Sharing.Check(Entry(bad))!="","red flag");
            var wrong=Entry("test");
            wrong.Utc=DateTime.Now;
            Check(Sharing.Check(wrong)!="","local timestamp");
            wrong=Entry("test");wrong.Provider="https://example.net";
            Check(Sharing.Check(wrong)!="","invalid provider");
            Reject(()=>Sharing.Export(f,new List<PromptItem>{Entry("test"),Entry("secret=example")}),"all-or-nothing");
            Check(!File.Exists(f),"rejected payload not written");

            string a=Guid.NewGuid().ToString("N"), b=Guid.NewGuid().ToString("N");
            var one=new Peer{Name="SESSION_ALIAS",Folder=dir,Enabled=true,Invite=a};
            var two=new Peer{Name="紙",Folder=dir,Enabled=true,Invite=b};
            var pending=new Peer{Name="pending",Folder="",Enabled=true,Invite=Guid.NewGuid().ToString("N")};
            var off=new Peer{Name="off",Folder=dir,Enabled=false};
            Sharing.SaveAt(cfg,new List<Peer>{one,two,pending,off});
            var peers=Sharing.LoadAt(cfg);
            Check(peers.Count==4 && peers[0].Folder==dir && peers[1].Invite==b && peers[1].Name=="紙" &&
                !peers[3].Enabled,"shared directory with distinct invites");
            string conf=File.ReadAllText(Directory.GetFiles(cfg).Single());
            Check(!conf.Contains("見本") && !conf.Contains("PRIVATE_SESSION") && !conf.Contains("Test AI"),"no snapshot retention");
            Sharing.SaveAt(cfg,new List<Peer>{one});
            Check(Sharing.LoadAt(cfg).Count==1 && Directory.GetFiles(cfg).Length==1,"settings replaced");
            Reject(()=>Sharing.SaveAt(cfg,new List<Peer>{new Peer{Name="p",Folder="relative"}}),"relative settings path");
            Reject(()=>Sharing.SaveAt(cfg,new List<Peer>{new Peer{Name="p"}}),"empty unsigned target");
            Reject(()=>Sharing.SaveAt(cfg,Enumerable.Repeat(one,65).ToList()),"peer limit");
            Check(Sharing.LoadAt(cfg).Count==1,"failed save leaves old settings");
            Reject(()=>Sharing.Export(f,items,a.ToUpperInvariant()+"1"),"bad invite");
            string first=Path.Combine(dir,"a.ai-share.json"), second=Path.Combine(dir,"b.ai-share.json");
            Sharing.Export(first,new List<PromptItem>{Entry("first")},a);
            Sharing.Export(second,new List<PromptItem>{Entry("second")},b);
            Sharing.Export(f,new List<PromptItem>{Entry("nested")},a);
            File.Copy(first,Path.Combine(dir,"copy.ai-share.json"));
            File.WriteAllText(Path.Combine(dir,"raw.jsonl"),"raw");
            Check(Sharing.InviteOf(first)==a && Sharing.Import(first).Single().Text=="first","invite of explicit file");
            int errors;
            Check(Sharing.ReadPeer(one,out errors).Single().Text=="first" && errors==0,"exact filtered read, no duplicates or recursion");
            Check(Sharing.ReadPeer(two,out errors).Single().Text=="second" && errors==0,"second invite");
            Check(Sharing.ReadPeer(new Peer{Name="local",Folder=dir,Enabled=true},out errors).Count==3 && errors==0,"untagged only");
            Check(Sharing.ReadPeer(pending,out errors).Count==0 && errors==0,"pending ignored");
            off.Folder="not valid <>";
            Check(Sharing.ReadPeer(off,out errors).Count==0 && errors==0,"disabled not resolved");
            off.Enabled=true;
            Check(Sharing.ReadPeer(off,out errors).Count==0 && errors==1,"invalid path counted");
            two.Folder=first;
            Check(Sharing.ReadPeer(two,out errors).Count==0 && errors==1,"wrong file invite");
            two.Folder=second;
            Check(Sharing.ReadPeer(two,out errors).Count==1 && errors==0,"exact file");
            File.WriteAllText(Path.Combine(dir,"bad.ai-share.json"),"not json");
            Check(Sharing.ReadPeer(one,out errors).Count==1 && errors==1,"one corrupt file isolated");
            Check(Directory.GetFiles(cfg).Length==1 && File.ReadAllText(Directory.GetFiles(cfg)[0]).IndexOf("first",StringComparison.Ordinal)<0,
                "no imported content in settings");
            uint point=(uint)FileAttributes.ReparsePoint;
            Check(Enumerable.Range(0,16).All(n=>Sharing.LocalAttributes(point,0x9000001aU|((uint)n<<12))),"hydrated cloud tags");
            Check(!Sharing.LocalAttributes(point,0xa0000003) && !Sharing.LocalAttributes(point,0xa000000c) &&
                !Sharing.LocalAttributes(point,0x9000001b),"junction, symlink, unfamiliar tags");
            Check(!Sharing.LocalAttributes(point|0x00400000,0x9000001a) && !Sharing.LocalAttributes(point|0x40000,0x9000001a) &&
                !Sharing.LocalAttributes(point|(uint)FileAttributes.Offline,0x9000001a),"no recall or offline data");
            File.Delete(second);
            Sharing.SaveAt(cfg,new List<Peer>{two,one});
            Check(Sharing.LoadAt(cfg).Count==2 && Sharing.ReadPeer(two,out errors).Count==0 && errors==1,"save even after missing file");
            Sharing.Export(second,new List<PromptItem>{Entry("written"),Entry("written","manual")},b);
            Check(Sharing.ReadPeer(two,out errors).Select(x=>x.Kind).SequenceEqual(new[]{"prompt","manual"}),"self-reported prompt distinct");
        }
    }
}

