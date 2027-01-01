using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageSessions
{
    internal static class MuseBackground
    {
        // A worker STA keeps WebView2 initialization and rendering off the dashboard.
        // This page has no top-level window, keyboard input or desktop dependency.
        internal static Quota Read(string folder,out string status){
            Quota reading=null;
            string message="Muse 公式サイトを確認できません";
            var worker=new Thread(new ThreadStart(delegate{
                try{
                    using(var context=new ApplicationContext())
                    using(var timer=new System.Windows.Forms.Timer{Interval=45000})
                    using(var pump=new Control()){
                        var handle=pump.Handle;
                        MuseSite browser=null;
                        timer.Tick+=delegate{timer.Stop();if(browser!=null)browser.Dispose();context.ExitThread();};
                        timer.Start();
                        pump.BeginInvoke((Action)(async delegate {
                            try{
                                using(var site=new MuseSite(null)){
                                    browser=site;
                                    await site.Open(folder);
                                    int signIn=0;
                                    for(int i=0;i<54;i++){
                                        await Task.Delay(650);
                                        if(site.Blocked)break;
                                        if(site.Reading!=null){reading=site.Reading;message="Muse 公式 Web から取得";break;}
                                        await site.Step();
                                        if(site.LoginNeeded){
                                            if(++signIn>=8){message=Allowance.Login;break;}
                                        }else signIn=0;
                                    }
                                }
                            }catch{message="Muse の接続を確認してください";}
                            finally{timer.Stop();context.ExitThread();}
                        }));
                        Application.Run(context);
                    }
                }catch{}
            }));
            worker.IsBackground=true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            if(!worker.Join(50000)){status="Muse の確認がタイムアウトしました";return null;}
            status=message;
            return reading;
        }
    }
}
