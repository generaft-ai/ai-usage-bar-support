using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UsageSessions
{
    // One WebView2 profile owned by this app, independent of Muse for Windows.
    // The web client performs its own sign-in and requests. Never export cookies,
    // request headers, bearer tokens, input values, or browser storage.
    internal sealed class MuseSite : IDisposable
    {
        internal const string Home="https://muse.ai/";
        readonly WebView2 view;
        readonly Panel host;
        readonly bool interactive;
        CoreWebView2 core;
        bool closed;
        int generation,armed=-1;
        internal bool Blocked,LoginNeeded;
        internal string Origin="";
        Quota pending;
        bool verified;
        internal Quota Reading{get{return verified && !closed && !Blocked && !LoginNeeded && core!=null && HomePage(core.Source)?pending:null;}}
        internal static bool Own(string url){
            Uri u;
            return Uri.TryCreate(url,UriKind.Absolute,out u) && u.Scheme=="https" && u.IsDefaultPort &&
                u.UserInfo=="" && u.HostNameType==UriHostNameType.Dns && (u.Host=="muse.ai" || u.Host=="www.muse.ai");
        }
        internal static bool Trusted(string url,bool login){
            if(Own(url))return true;
            Uri u;
            if(!login || !Uri.TryCreate(url,UriKind.Absolute,out u) || u.Scheme!="https" || !u.IsDefaultPort ||
                u.UserInfo!="" || u.HostNameType!=UriHostNameType.Dns)return false;
            switch(u.Host){
              case "auth.muse.ai":case "auth.meta.com":case "accountscenter.meta.com":case "accounts.meta.com":
              case "www.meta.com":case "meta.com":case "www.facebook.com":case "www.instagram.com":
              case "accounts.google.com":case "appleid.apple.com":return true;
            }
            return false;
        }
        internal static bool HomePage(string url){
            return Own(url) && new Uri(url).AbsolutePath=="/";
        }
        internal static bool MeterResponse(string source,string url,string method,int code,string type){
            return HomePage(source) && HomePage(url) && new Uri(url).Host==new Uri(source).Host &&
                method=="POST" && code==200 && String.Equals((type??"").Split(';')[0].Trim(),"text/x-component",StringComparison.OrdinalIgnoreCase);
        }
        internal MuseSite(Panel parent){
            interactive=parent!=null;
            host=parent??new Panel{Width=1100,Height=780};
            view=new WebView2{Dock=DockStyle.Fill,AccessibleName="Muse 公式サイト"};
            host.Controls.Add(view);
        }
        internal async Task Open(string path){
            DuetSite.Loader();
            ProfileRun.Local(path);
            foreach(var k in new[]{"WEBVIEW2_USER_DATA_FOLDER","WEBVIEW2_BROWSER_EXECUTABLE_FOLDER","WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS","WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER"})
                if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable(k)))throw new IOException();
            var h=host.Handle; h=view.Handle;
            var opt=new CoreWebView2EnvironmentOptions{ExclusiveUserDataFolderAccess=true,Language="ja-JP"};
            var env=await CoreWebView2Environment.CreateAsync(null,path,opt);
            if(closed)return;
            if(!String.Equals(Path.GetFullPath(env.UserDataFolder).TrimEnd('\\'),Path.GetFullPath(path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new IOException();
            ProfileRun.Local(path);
            await view.EnsureCoreWebView2Async(env);
            if(closed)return;
            core=view.CoreWebView2;
            var s=core.Settings;
            s.AreDevToolsEnabled=false;s.AreDefaultContextMenusEnabled=false;
            s.IsWebMessageEnabled=false;s.AreHostObjectsAllowed=false;
            s.IsPasswordAutosaveEnabled=false;s.IsGeneralAutofillEnabled=false;
            s.AreDefaultScriptDialogsEnabled=false;s.AreBrowserAcceleratorKeysEnabled=false;
            core.IsMuted=true;
            core.DownloadStarting+=(v,e)=>{e.Cancel=true;e.Handled=true;};
            core.PermissionRequested+=(v,e)=>{e.State=CoreWebView2PermissionState.Deny;};
            core.LaunchingExternalUriScheme+=(v,e)=>{e.Cancel=true;};
            core.NewWindowRequested+=(v,e)=>{
                e.Handled=true;
                if(interactive && !closed && Trusted(e.Uri,true)){
                    string url=e.Uri;
                    host.BeginInvoke((Action)delegate{if(!closed)core.Navigate(url);});
                }
            };
            core.NavigationStarting+=(v,e)=>{
                generation++;armed=-1;pending=null;verified=false;
                if(closed || !Trusted(e.Uri,interactive)){
                    LoginNeeded=Trusted(e.Uri,true);Blocked=!LoginNeeded;e.Cancel=true;return;
                }
                Origin=new Uri(e.Uri).Host;
                LoginNeeded=!HomePage(e.Uri);
            };
            core.ProcessFailed+=(v,e)=>{if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited || e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)Blocked=true;};
            core.WebResourceResponseReceived+=Receive;
            core.Navigate(Home);
        }
        internal static async Task<string> Small(Stream body){
            if(body==null || !body.CanRead || (body.CanSeek && body.Length>MuseUsage.MaxBytes))return null;
            using(var buffer=new MemoryStream()){
                var chunk=new byte[8192];int n;
                while((n=await body.ReadAsync(chunk,0,chunk.Length))>0){
                    if(buffer.Length+n>MuseUsage.MaxBytes)return null;
                    buffer.Write(chunk,0,n);
                }
                return new UTF8Encoding(false,true).GetString(buffer.GetBuffer(),0,(int)buffer.Length);
            }
        }
        async void Receive(object sender,CoreWebView2WebResourceResponseReceivedEventArgs e){
            if(closed || Blocked || armed!=generation || pending!=null)return;
            try{
                if(!HomePage(core.Source) || !HomePage(e.Request.Uri) || e.Request.Method!="POST")return;
                var headers=e.Response.Headers;
                if(!headers.Contains("Content-Type") || !MeterResponse(core.Source,e.Request.Uri,e.Request.Method,e.Response.StatusCode,headers.GetHeader("Content-Type")))return;
                int from=generation;
                string data;
                using(var body=await e.Response.GetContentAsync())data=await Small(body);
                if(closed || from!=generation || armed!=from || Blocked || !HomePage(core.Source) || data==null)return;
                var q=MuseUsage.Parse(data,DateTime.UtcNow);
                if(q!=null){pending=q;armed=-1;}
            }catch{ /* discard unrelated or incomplete responses */ }
        }
        internal async Task<string> Step(){
            if(closed || core==null || Blocked || !HomePage(core.Source))return "";
            var from=generation;

            var state=await core.ExecuteScriptAsync(MuseNavigation.Script);
            if(closed || generation!=from)return "";
            state=(state??"").Trim('"');
            LoginNeeded=state=="login";
            if(state=="menu")armed=from;
            if(state=="usage")verified=true;
            if(LoginNeeded){armed=-1;pending=null;verified=false;}
            return state;
        }
        public void Dispose(){
            if(closed)return;
            closed=true;generation++;armed=-1;
            try{if(core!=null)core.WebResourceResponseReceived-=Receive;view.Dispose();}catch{}
            if(!interactive)host.Dispose();
        }
    }
}
