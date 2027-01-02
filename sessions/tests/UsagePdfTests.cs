using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
namespace UsageSessions {
    static class UsagePdfTests {
        [STAThread] public static int Main(){
            var exit=1;
            using(var context=new ApplicationContext())
            using(var pump=new Control()){
                var h=pump.Handle;
                pump.BeginInvoke((Action)(async delegate{
                    string path=Path.Combine(Path.GetTempPath(),"usage-report-"+Guid.NewGuid().ToString("N")+".pdf");
                    bool created=false;
                    try{
                        using(var form=new UsageReportForm(()=>new Snapshot())){
                            foreach(var name in new[]{"PDF を保存","HTML を保存","CSV を保存"}){
                                var btn=form.Controls.OfType<Button>().Single(x=>x.Text==name);
                                if(btn.Right>form.AutoScrollMinSize.Width || btn.Width<110)throw new Exception(name);
                            }
                        }
                        try{FinanceExport.SaveReport(path,Encoding.UTF8.GetBytes("oops"));throw new Exception("invalid PDF");}catch(IOException){}
                        var bytes=await UsagePdf.Render(UsageReport.Demo());
                        FinanceExport.SaveReport(path,bytes);created=true;
                        try{FinanceExport.SaveReport(path,bytes);throw new Exception("overwrite");}catch(IOException){}
                        if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new Exception("PDF readback");
                        Console.WriteLine("PDF export: rendered, readback, no overwrite, invalid payload rejected.");
                        exit=0;
                    }catch(Exception e){Console.Error.WriteLine(e);}
                    finally{if(created)File.Delete(path);context.ExitThread();}
                }));
                Application.Run(context);
            }
            return exit;
        }
    }
}
