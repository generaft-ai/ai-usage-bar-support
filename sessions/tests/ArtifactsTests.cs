using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace UsageSessions
{
    internal static class ArtifactsTests
    {
        static int tests;
        static void Check(bool value){tests++;if(!value)throw new Exception("Artifacts check "+tests);}
        static void Main()
        {
            Check(!ArtifactScan.Shape(@"\\computer\share\work"));
            Check(!ArtifactScan.Shape(@"C:\"));
            Check(!ArtifactScan.Shape(@"C:\a\..\b"));
            Check(!ArtifactScan.Shape(@"C:\work\report.pdf:extra"));
            Check(!ArtifactScan.Shape(@"C:\work\COM1.pdf"));
            Check(!ArtifactScan.Shape("C:\\work\\name\u202Etxt.exe"));
            Check(!ArtifactScan.Local(0x400) && !ArtifactScan.Local(0x40000) && !ArtifactScan.Local(0x400000) && !ArtifactScan.Local(0x1000));
            Check(ArtifactScan.SkipName(".git") && ArtifactScan.SkipName("node_modules") && ArtifactScan.SkipName("x.ai-share.json"));
            var root=Path.GetFullPath(Path.Combine(Environment.CurrentDirectory,"artifacts-"+Guid.NewGuid().ToString("N")));
            var folders=new List<string>();
            var files=new List<string>();
            if(!ArtifactScan.Safe(Environment.CurrentDirectory,true))throw new Exception("Use a local fixed drive for the artifact tests.");
            try{
                Action<string> add=relative=>{
                    var target=Path.Combine(root,relative);
                    var dir=Path.GetDirectoryName(target);
                    if(!ArtifactScan.Shape(target))throw new Exception("Test path too long.");
                    Directory.CreateDirectory(dir);
                    while(dir.StartsWith(root,StringComparison.OrdinalIgnoreCase)){
                        if(!folders.Contains(dir))folders.Add(dir);
                        dir=Path.GetDirectoryName(dir);
                    }
                    File.WriteAllText(target,"synthetic");files.Add(target);
                };
                add(@"Codex\2025-12-25\demo\outputs\Report.PDF");
                add(@"Codex\2025-12-25\demo\work\ignored.txt");
                add(@"Codex\unexpected\demo\outputs\out.txt");
                add(@"kimi\tasks\2025-12-25\sample\proof.tex");
                add(@"kimi\tasks\2025-12-25\sample\private.ai-share.json");
                add(@"extra\hello.xlsx");
                add(@"extra\a\b\c\d\hello.png");
                add(@"extra\a\b\c\d\e\ignored.txt");
                add(@"extra\node_modules\ignored.js");
                add(@"extra\ignored.lnk");
                add(@"extra\.env.json");
                string dirExtra=Path.Combine(root,"extra");
                var extra=new List<ArtifactFolder>{new ArtifactFolder{AI="Claude Code",Folder=dirExtra}};
                var result=ArtifactScan.Run(new[]{root,root},extra,CancellationToken.None);
                Check(result.Files.Count==4 && !result.Limited);
                Check(result.Files.Count(f=>f.AI=="Kimi")==1 && result.Files.Single(f=>f.AI=="Kimi").Name=="proof.tex");
                var report=result.Files.Single(f=>f.AI=="Codex");
                Check(report.Match(new[]{"report",".pdf","2025-12-25"}));
                Check(!report.Match(new[]{"synthetic"}));
                Check(result.Files.Single(f=>f.Extension==".xlsx").AI=="Claude Code");
                Check(result.Files.Count(f=>f.AI=="Claude Code")==2);
                Check(ArtifactScan.Run(new[]{root},extra,new CancellationToken(true)).Files.Count==0);
                var row=new Row{Id="x",Title="Report",Provider="Kimi",Utc=DateTime.UtcNow};
                var combined=FindPrompts.Search(new[]{row},"",DateTime.MinValue,"report",false,null,CancellationToken.None,null,null,result);
                Check(combined.Hits.Count==2 && combined.Hits.Count(x=>x.File==report && x.Session==null && x.Text==report.Full && x.AI=="Codex")==1);
                var filtered=FindPrompts.Search(new[]{row},"Kimi",DateTime.MinValue,"report",false,null,CancellationToken.None,null,null,result);
                Check(filtered.Hits.Single().Session==row);
                var paths=FindPrompts.Search(new[]{row},"Claude Code",DateTime.MinValue,"extra",false,null,CancellationToken.None,null,null,result);
                Check(paths.Hits.Count==2 && paths.Hits.All(x=>x.Source=="成果物候補" && x.AI=="Claude Code"));
                var noBody=FindPrompts.Search(new[]{row},"",DateTime.MinValue,"synthetic",false,null,CancellationToken.None,null,null,result);
                Check(noBody.Hits.Count==0);
                var noDates=FindPrompts.Search(new[]{row},"",DateTime.UtcNow.AddDays(1),"report",false,null,CancellationToken.None,null,null,result);
                Check(noDates.Hits.Count==0);
                for(int i=0;i<202;i++)result.Files.Add(new ArtifactFile{AI="Codex",Full="sample"+i+".pdf",Name="sample"+i+".pdf",Changed=DateTime.Now});
                result.Files.Add(new ArtifactFile{AI="Codex",Full="sample@example.org.pdf",Name="sample@example.org.pdf",Changed=DateTime.Now});
                var many=FindPrompts.Search(new[]{row},"Codex",DateTime.MinValue,"sample",false,null,CancellationToken.None,null,null,result);
                var tail=FindPrompts.Search(new[]{row},"Codex",DateTime.MinValue,"sample",false,null,CancellationToken.None,null,many.Next,result);
                Check(many.Hits.Count==200 && tail.Hits.Count==2 && tail.Next==null);
                Check(many.Hits.Concat(tail.Hits).Select(x=>x.Text).Distinct().Count()==202);
                Artifacts.Save(root,extra);
                string path=Path.Combine(root,"artifact-folders.json");files.Add(path);
                Check(!File.ReadAllText(path).Contains("Claude Code"));
                Check(Artifacts.Load(root).Single().Folder==dirExtra);
                bool failed=false;
                try{Artifacts.Save(root,extra.Concat(extra).ToList());}catch(FormatException){failed=true;}
                Check(failed);
            }finally{
                foreach(var file in files)if(file.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) && ArtifactScan.Safe(file,false))File.Delete(file);
                foreach(var d in folders.OrderByDescending(x=>x.Length))if((d==root || d.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) && ArtifactScan.Safe(d,true))Directory.Delete(d,false);
            }
            Console.WriteLine("Artifacts: "+tests+" checks passed.");
        }
    }
}
