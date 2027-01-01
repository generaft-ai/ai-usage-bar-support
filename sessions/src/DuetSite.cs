using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UsageSessions
{
    // A single site, a single dedicated user-data folder. WebView2 owns authentication.
    // No browser or CLI credentials, network responses or web storage are inspected.
    internal sealed class DuetSite : IDuetReader
    {
        internal const string Usage="https://claude.ai/settings/usage";
        internal const string Account="https://claude.ai/settings/account";
        internal const string StartPage="https://claude.ai/new";
        readonly bool interactive;
        readonly WebView2 view;
        readonly Panel host;
        readonly bool owned;
        internal bool Closed,LoginNeeded,Blocked,OwnerUnconfirmed;
        public string VerifiedPlan {get;private set;}
        internal string Origin="";
        int sequence,menuOpened=-1;
        CoreWebView2 core;
        static bool loader;
        internal DuetSite(Panel surface){
            interactive=surface!=null;
            owned=!interactive;
            host=surface??new Panel{Width=1050,Height=850};
            view=new WebView2{Dock=DockStyle.Fill,AccessibleName="Claude 公式サイト"};
            host.Controls.Add(view);
        }
        internal static bool Trusted(string address,bool login){
            Uri uri;
            if(!Uri.TryCreate(address,UriKind.Absolute,out uri) || uri.Scheme!="https" || !uri.IsDefaultPort ||
               uri.UserInfo!="" || uri.HostNameType!=UriHostNameType.Dns)return false;
            if(uri.Host=="claude.ai")return true;
            return login && (uri.Host=="accounts.google.com" || uri.Host=="login.microsoftonline.com" ||
                uri.Host=="auth.anthropic.com" || uri.Host=="auth.claude.ai" || uri.Host=="console.anthropic.com" ||
                uri.Host=="appleid.apple.com");
        }
        internal static bool NeedsLogin(string address){
            if(!Trusted(address,false))return false;
            string path=new Uri(address).AbsolutePath;
            return path=="/login" || path.StartsWith("/login/") || path=="/signin" || path.StartsWith("/verify") || path=="/oauth/authorize";
        }
        internal static bool UsageAddress(string address){
            return address==Usage+"?" || ClaudeWeb.IsPage(address);
        }
        internal static bool WaitingForLogin(bool prior,bool canInteract,string source){
            if(NeedsLogin(source))return true;
            return prior && !(canInteract && UsageAddress(source));
        }
        internal static void Loader(){
            if(loader)return;
            string arch=IntPtr.Size==4?"x86":String.Equals(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"),"ARM64",StringComparison.OrdinalIgnoreCase)?"arm64":"x64";
            var dir=AppDomain.CurrentDomain.BaseDirectory;
            if(arch!="x64")dir=Path.Combine(dir,"runtimes","win-"+arch,"native");
            CoreWebView2Environment.SetLoaderDllFolderPath(dir);
            loader=true;
        }
        internal async Task Open(string dir){
            Loader();
            if(Closed)return;
            var h=host.Handle;h=view.Handle;
            foreach(var key in new[]{"WEBVIEW2_USER_DATA_FOLDER","WEBVIEW2_BROWSER_EXECUTABLE_FOLDER","WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS","WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER"})
                if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))throw new IOException();
            var options=new CoreWebView2EnvironmentOptions{ExclusiveUserDataFolderAccess=true,Language="ja-JP"};
            var env=await CoreWebView2Environment.CreateAsync(null,dir,options);
            if(Closed)return;
            if(!String.Equals(Path.GetFullPath(env.UserDataFolder).TrimEnd('\\'),Path.GetFullPath(dir).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new IOException();
            ProfileRun.Local(dir);
            await view.EnsureCoreWebView2Async(env);
            if(Closed)return;
            core=view.CoreWebView2;
            var settings=core.Settings;
            settings.AreDevToolsEnabled=false;settings.AreDefaultContextMenusEnabled=false;
            settings.IsWebMessageEnabled=false;settings.AreHostObjectsAllowed=false;
            settings.IsPasswordAutosaveEnabled=false;settings.IsGeneralAutofillEnabled=false;
            settings.AreDefaultScriptDialogsEnabled=false;
            settings.AreBrowserAcceleratorKeysEnabled=false;
            core.IsMuted=true;
            core.DownloadStarting+=(s,e)=>{e.Cancel=true;e.Handled=true;};
            core.PermissionRequested+=(s,e)=>{e.State=CoreWebView2PermissionState.Deny;};
            core.LaunchingExternalUriScheme+=(s,e)=>{e.Cancel=true;};
            core.NewWindowRequested+=(s,e)=>{
                e.Handled=true;
                if(!Closed && interactive && Trusted(e.Uri,true)){
                    var address=e.Uri;
                    host.BeginInvoke((Action)delegate{if(!Closed)core.Navigate(address);});
                }else Blocked=true;
            };
            core.NavigationStarting+=(s,e)=>{
                sequence++;
                if(!Trusted(e.Uri,interactive) || Closed){e.Cancel=true;Blocked=true;return;}
                LoginNeeded=NeedsLogin(e.Uri);
                if(!interactive && LoginNeeded)e.Cancel=true;
                Origin=new Uri(e.Uri).Host;
            };
            core.SourceChanged+=(s,e)=>{
                sequence++;
                if(!Closed)LoginNeeded=WaitingForLogin(LoginNeeded,interactive,core.Source);
            };
            core.ProcessFailed+=(s,e)=>{Blocked=true;};
            core.Navigate(Usage);
        }
        internal string Address{get{return Closed || core==null?"":core.Source;}}
        internal void GoUsage(){if(!Closed && core!=null){Blocked=false;core.Navigate(Usage);}}
        internal void GoAccount(){if(!Closed && core!=null)core.Navigate(StartPage);}
        internal void GoSettings(){if(!Closed && core!=null)core.Navigate(Account);}
        internal static bool AccountAddress(string url){
            return url==StartPage || url==Account || url==Account+"/" || url==StartPage+"#settings/account";
        }
        internal bool InAccount{get{return !Blocked && !LoginNeeded && AccountAddress(Address);}}
        // Some versions only display the address in the signed-in user menu.
        // Open that menu on a blank chat only for identity checks. Never scan the
        // conversation list, profile text boxes, sign-in form or browser storage.
        const string Menu=@"(() => {
            if(window!==top || location.href!=='https://claude.ai/new' ||
               document.querySelector('[role=dialog],input[type=password],[data-testid=login-form]'))return null;
            const visible=el=>el.getClientRects().length && !el.closest('form,[hidden],[inert],[aria-hidden=true],[contenteditable=true]') &&
                (!el.checkVisibility || el.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}));
            const buttons=Array.from(document.querySelectorAll('button[data-testid=user-menu-button][aria-haspopup=menu]')).filter(visible);
            if(buttons.length!==1 || buttons[0].disabled || buttons[0].getAttribute('aria-disabled')==='true')return null;
            const menus=Array.from(document.querySelectorAll('[role=menu]')).filter(visible);
            if(buttons[0].getAttribute('aria-expanded')!=='true'){
                if(!menus.length && buttons[0].getAttribute('aria-expanded')==='false'){
                    buttons[0].click();return true;
                }
                return null;
            }
            if(menus.length!==1 || menus[0].querySelector('input,textarea,[contenteditable=true]'))return null;
            const id=buttons[0].getAttribute('aria-controls');
            if(id && id!==menus[0].id)return null;
            const lines=(menus[0].innerText||'').split(/\r?\n/).map(s=>s.trim().toLowerCase());
            if(lines.filter(s=>s.includes('@')).length!==1)return null;
            const emails=lines.filter(s=>s.length<=254 && /^[a-z0-9.!#$%&'*+\/=?^_~{|}-]+@[a-z0-9.-]+\.[a-z]{2,}$/.test(s));
            return emails.length===1?emails[0]:null;
        })()";
        const string Who=@"(() => {
            if(window!==top || !['https://claude.ai/settings/account','https://claude.ai/settings/account/','https://claude.ai/new#settings/account'].includes(location.href))return null;
            if(document.querySelector('input[type=password],[data-testid=login-form]'))return null;
            const visible=el=>el.getClientRects().length && !el.closest('[hidden],[inert],[aria-hidden=true],[contenteditable=true]') &&
                (!el.checkVisibility || el.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}));
            let panels=Array.from(document.querySelectorAll('[role=dialog]')).filter(visible);
            if(!panels.length)panels=Array.from(document.querySelectorAll('main')).filter(visible);
            if(panels.length!==1)return null;
            const panel=panels[0];
            const emails=[];
            for (const el of panel.querySelectorAll('input[type=email][disabled],input[type=email][readonly]'))
              if(visible(el) && el.value) emails.push(el.value.toLowerCase());
            const uniq=[...new Set(emails)];
            return uniq.length===1 && uniq[0].length<=254 && !uniq[0].endsWith('@anthropic.com') && !uniq[0].endsWith('@claude.ai')?uniq[0]:null;
        })()";
        internal async Task<string> Principal(){
            if(!InAccount)return "";
            int before=sequence;
            var raw=await core.ExecuteScriptAsync(Address==StartPage?Menu:Who);
            // Claude may omit aria-controls. Require that we opened the user
            // menu ourselves on this same navigation, never use an existing one.
            if(raw=="true" && before==sequence && Address==StartPage)menuOpened=before;
            if(Address==StartPage && menuOpened!=before)return "";
            if(before!=sequence || !InAccount || raw==null || raw.Length>256 ||
                !Regex.IsMatch(raw,@"\A""[a-z0-9.!#$%&'*+/=?^_~{|}-]+@[a-z0-9.-]+\.[a-z]{2,}""\z"))return "";
            return raw.Substring(1,raw.Length-2);
        }
        internal async Task<DuetCredits> Read(){
            if(!UsageAddress(Address) || LoginNeeded || Blocked)return null;
            int before=sequence;
            string raw=await core.ExecuteScriptAsync(DuetCard.Script);
            if(before!=sequence || !UsageAddress(Address) || Blocked || LoginNeeded)return null;
            return DuetCard.Parse(raw,DateTime.UtcNow);
        }
        string IDuetReader.Failure {get{return LoginNeeded?"再ログインが必要です":Blocked?"接続を確認してください":
            OwnerUnconfirmed?"Duet のアカウントを確認してください":"Duet の表示を確認してください";}}
        public async Task<DuetCredits> Fetch(string path,string expected=""){
            VerifiedPlan="";
            await Open(path);
            for(int i=0;i<25 && !Closed && !LoginNeeded && !Blocked;i++){
                await Task.Delay(640);
                int before=sequence;
                var d=await Read();
                if(Closed || before!=sequence || !UsageAddress(Address) || Blocked || LoginNeeded)continue;
                if(expected==""){if(d!=null)return d;continue;}
                // A missing or changed credit card must not hide the plan badge.
                // Give both parts of the page time to load independently.
                if(d==null && i<24)continue;
                string plan=ClaudeGrokPlans.Badge(await core.ExecuteScriptAsync(ClaudeGrokPlans.UsageBadge));
                if(Closed || before!=sequence || !UsageAddress(Address) || Blocked || LoginNeeded)continue;
                if(plan=="" && (d==null || i<5))continue;
                // Use only this row's authenticated WebView. The observed amounts
                // stay local to this call until the displayed identity matches.
                OwnerUnconfirmed=true;
                GoAccount();
                for(int step=0;step<22 && !Closed && !LoginNeeded && !Blocked;step++){
                    await Task.Delay(450);
                    if(Closed || LoginNeeded || Blocked)return null;
                    var email=await Principal();
                    if(email==""){
                        if(step==11 && Address==StartPage && InAccount)GoSettings();
                        continue;
                    }
                    if(Closed || !InAccount || !DuetOwner.SameWeb(expected,email))return null;
                    OwnerUnconfirmed=false;
                    VerifiedPlan=plan;
                    return d;
                }
                return null;
            }
            return null;
        }
        public void Dispose(){
            if(Closed)return;
            Closed=true;sequence++;
            try{view.Dispose();}catch{}
            if(owned)host.Dispose();
        }
    }
}
