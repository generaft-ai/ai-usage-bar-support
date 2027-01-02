using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UsageSessions
{
    internal static class UsagePdf
    {
        // Render the same allow-listed aggregate as HTML in an isolated, script-free
        // profile. Do not spool through a printer, navigate to a URL or stage files.
        internal static async Task<byte[]> Render(UsageReport report)
        {
            var source=UsageHtml.Render(report);
            var path=Path.Combine(Feeds.Root,"ReportRenderer");
            foreach(var key in new[]{"WEBVIEW2_USER_DATA_FOLDER","WEBVIEW2_BROWSER_EXECUTABLE_FOLDER",
                "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS","WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER"})
                if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))throw new IOException();
            DuetSite.Loader();
            ProfileRun.Local(path);
            using(var host=new Panel{Size=new Size(920,1220)})
            using(var view=new WebView2{Dock=DockStyle.Fill}){
                host.Controls.Add(view);
                var handle=host.Handle; handle=view.Handle;
                var options=new CoreWebView2EnvironmentOptions{Language="ja-JP",ExclusiveUserDataFolderAccess=true};
                var env=await Timeout(CoreWebView2Environment.CreateAsync(null,path,options));
                if(!String.Equals(Path.GetFullPath(env.UserDataFolder).TrimEnd('\\'),Path.GetFullPath(path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new IOException();
                ProfileRun.Local(path);
                var config=env.CreateCoreWebView2ControllerOptions();
                config.IsInPrivateModeEnabled=true;
                var init=view.EnsureCoreWebView2Async(env,config);
                if(await Task.WhenAny(init,Task.Delay(25000))!=init)throw new TimeoutException();
                await init;
                var core=view.CoreWebView2;
                core.Settings.IsScriptEnabled=false;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.IsWebMessageEnabled=false;
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.IsPasswordAutosaveEnabled=false;
                core.Settings.IsGeneralAutofillEnabled=false;
                core.NewWindowRequested+=(s,e)=>e.Handled=true;
                core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                core.WebResourceRequested+=(s,e)=>{
                    if(e.Request.Uri.StartsWith("http",StringComparison.OrdinalIgnoreCase) ||
                        e.Request.Uri.StartsWith("file:",StringComparison.OrdinalIgnoreCase))
                        e.Response=env.CreateWebResourceResponse(null,403,"Forbidden","");
                };
                var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                core.NavigationCompleted+=(s,e)=>ready.TrySetResult(e.IsSuccess);
                core.NavigateToString(source);
                if(!await Timeout(ready.Task))throw new IOException();
                var settings=env.CreatePrintSettings();
                settings.ShouldPrintBackgrounds=true;
                settings.ShouldPrintHeaderAndFooter=false;
                settings.PageWidth=210.0/25.4;
                settings.PageHeight=297.0/25.4;
                using(var stream=await Timeout(core.PrintToPdfStreamAsync(settings)))
                using(var buffer=new MemoryStream()){
                    stream.CopyTo(buffer);
                    var bytes=buffer.ToArray();
                    if(bytes.Length<1024 || Encoding.ASCII.GetString(bytes,0,5)!="%PDF-" ||
                        !Encoding.ASCII.GetString(bytes,bytes.Length-128,128).Contains("%%EOF"))throw new IOException();
                    return bytes;
                }
            }
        }
        static async Task<T> Timeout<T>(Task<T> task){
            if(await Task.WhenAny(task,Task.Delay(25000))!=task)throw new TimeoutException();
            return await task;
        }
    }
}
