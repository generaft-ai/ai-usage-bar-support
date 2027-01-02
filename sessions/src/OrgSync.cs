using Microsoft.Win32;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace UsageSessions
{
    // Persist just the dedicated OAuth registration and rotating refresh token.
    // Never deserialize configured auth URLs or accept a service account key.
    internal sealed class OrgCredential
    {
        public bool Microsoft,Pilot;
        public string Client,Secret,Refresh;
        internal OrgCredential WithToken(string refresh){
            return new OrgCredential{Microsoft=Microsoft,Client=Client,Secret=Secret,Refresh=refresh,Pilot=Pilot};
        }
        internal static OrgCredential FromGoogle(string path){
            if(String.IsNullOrEmpty(path) || !path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Google のデスクトップ用 JSON を選んでください。");
            var b=Sharing.ReadBytes(path);
            try {
                if(b.Length>65536)throw new InvalidDataException();
                var source=Codec().Deserialize<GoogleFile>(new UTF8Encoding(false,true).GetString(b).TrimStart('\uFEFF'));
                if(source==null || source.installed==null)throw new InvalidDataException();
                var value=new OrgCredential{Client=source.installed.client_id,Secret=source.installed.client_secret};
                OrgOAuth.Validate(false,value.Client,value.Secret);
                return value;
            }catch{throw new FormatException("デスクトップ用 OAuth クライアントの JSON を選んでください。Web 版やサービスアカウント用の鍵は使えません。");}
            finally{Array.Clear(b,0,b.Length);}
        }
        sealed class GoogleFile {public InstalledApp installed{get;set;}}
        sealed class InstalledApp {public string client_id{get;set;} public string client_secret{get;set;}}
        internal static OrgCredential Provisioned(bool ms){
            var value=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\AIUsageBar\Sessions",
                ms?"MicrosoftClient":"GoogleDesktopFile",null) as string;
            if(String.IsNullOrEmpty(value))return null;
            if(!ms)return FromGoogle(value);
            OrgOAuth.Validate(true,value,null);
            return new OrgCredential{Microsoft=true,Client=value};
        }
        static JavaScriptSerializer Codec(){return new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=8};}
        static byte[] Purpose(bool ms){return Encoding.UTF8.GetBytes("AIUsageBar.Sessions.org.v1."+(ms?"copilot":"workspace"));}
        internal static OrgCredential Open(string path,bool ms){
            var b=ProtectedData.Unprotect(Sharing.ReadBytes(path),Purpose(ms),DataProtectionScope.CurrentUser);
            try{
                var value=Codec().Deserialize<OrgCredential>(Encoding.UTF8.GetString(b));
                if(value==null || value.Microsoft!=ms || String.IsNullOrEmpty(value.Refresh))throw new InvalidDataException();
                OrgOAuth.Validate(ms,value.Client,value.Secret);
                return value;
            }finally{Array.Clear(b,0,b.Length);}
        }
        internal void Save(string path){
            if(String.IsNullOrEmpty(Refresh))throw new InvalidDataException();
            OrgOAuth.Validate(Microsoft,Client,Secret);
            byte[] b=Encoding.UTF8.GetBytes(Codec().Serialize(this));
            try{Desk.Write(path,ProtectedData.Protect(b,Purpose(Microsoft),DataProtectionScope.CurrentUser));}
            finally{Array.Clear(b,0,b.Length);}
        }
    }

    internal sealed class OrgView
    {
        internal bool Connected,Busy,Reauth;
        internal DateTime ReadUtc,DueUtc;
        internal string Message="";
        internal OrgReport Report;
        internal OrgView Copy(){return (OrgView)MemberwiseClone();}
    }

    // One serialized job per provider. Publish whole snapshots, including failures.
    // The UI timer only schedules work. Authentication is never opened by the timer.
    internal sealed class OrgSync
    {
        static readonly OrgSync msSync=new OrgSync(true,Feeds.Root,new OrgBackend());
        static readonly OrgSync googleSync=new OrgSync(false,Feeds.Root,new OrgBackend());
        internal static OrgSync For(bool ms){return ms?msSync:googleSync;}
        internal static void Tick(){msSync.Poll(DateTime.UtcNow);googleSync.Poll(DateTime.UtcNow);}
        // Start without a credential only runs for an existing, authorized connection.
        internal static void RefreshConnected(){msSync.Start();googleSync.Start();}
        internal static void Stop(){msSync.Cancel();googleSync.Cancel();}
        readonly string path;
        readonly bool ms;
        readonly object gate=new object();
        readonly OrgBackend backend;
        volatile OrgView state;
        CancellationTokenSource running;
        internal OrgView Current{get{return state;}}
        internal OrgCredential Registered(){
            if(!state.Connected || !state.Reauth)return null;
            try{return OrgCredential.Open(path,ms).WithToken(null);}
            catch{return null;}
        }
        internal OrgSync(bool microsoft,string root,OrgBackend client){
            ms=microsoft;backend=client;
            path=Path.Combine(root,ms?"org-copilot-v1.bin":"org-workspace-v1.bin");
            state=new OrgView{Connected=File.Exists(path)};
        }
        internal Task Poll(DateTime now){
            var old=state;
            return old.Connected && !old.Reauth && !old.Busy && now>=old.DueUtc?Start(null,old):null;
        }
        internal Task Start(OrgCredential login=null,OrgView expected=null){
            lock(gate){
                var old=state;
                if(old.Busy || (expected!=null && old!=expected) ||
                   (login==null && (!old.Connected || old.Reauth)))return null;
                if(login!=null && (login.Microsoft!=ms || login.Refresh!=null || (old.Connected&&!old.Reauth)))
                    throw new InvalidOperationException();
                var next=old.Copy();
                next.Busy=true;
                next.Message=login==null?"公式レポートを確認中です…":"ブラウザーで会社のアカウントを選び、許可を確認してください。";
                running=new CancellationTokenSource(TimeSpan.FromMinutes(15));
                var source=running;
                state=next;
                return Task.Run(()=>Run(old,login,source));
            }
        }
        void Run(OrgView old,OrgCredential login,CancellationTokenSource job){
            var next=old.Copy();
            bool badLocal=false;
            try{
                OrgCredential c=login;
                if(c==null){
                    try{c=OrgCredential.Open(path,ms);}
                    catch{badLocal=true;throw new OrgSignInRequiredException();}
                }
                var grant=backend.Authorize(c,job.Token);
                job.Token.ThrowIfCancellationRequested();
                c=c.WithToken(grant.RefreshToken);
                // Save rotated tokens even if the reporting service is temporarily unavailable.
                if(login==null)c.Save(path);
                var report=backend.Download(ms,grant.AccessToken,DateTime.UtcNow,job.Token);
                job.Token.ThrowIfCancellationRequested();
                if(report==null || report.Members==null || report.Summary==null ||
                    report.Members.Count!=report.Summary.Rows)throw new InvalidDataException();
                if(login!=null)c.Save(path);
                var now=DateTime.UtcNow;
                next=new OrgView{Report=report,Connected=true,ReadUtc=now,DueUtc=now.AddHours(6)};
            }catch(Exception e){
                var now=DateTime.UtcNow;
                next.DueUtc=now.AddMinutes(30);
                if(job.IsCancellationRequested || e is OperationCanceledException){
                    next.Message="取得を中止しました。";
                }else if(e is OrgDenied || e is OrgSignInRequiredException){
                    next.Report=null;next.Reauth=old.Connected;
                    next.Message=badLocal?"この PC の接続情報を読めません。解除してから再接続してください。":e.Message;
                }else if(e is OrgRetry){
                    next.DueUtc=now.Add(((OrgRetry)e).Delay);
                    next.Message=old.Connected?e.Message:"サービスが混み合っています。しばらくしてから接続してください。";
                }else if(e is FormatException)next.Message=e.Message;
                else next.Message="更新できません。接続先と、この PC の保存先を確認してください。";
                if(next.Report!=null)next.Message+=" 前回の結果を表示中です。";
            }finally{
                lock(gate){state=next;running=null;}
                job.Dispose();
            }
        }
        internal void Cancel(){
            lock(gate){if(running!=null)running.Cancel();}
        }
        internal bool Forget(){
            lock(gate){
                if(state.Busy)return false;
                if(File.Exists(path)){
                    if((File.GetAttributes(Path.GetDirectoryName(path))&FileAttributes.ReparsePoint)!=0 ||
                       (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
                    File.Delete(path);
                }
                state=new OrgView{Message="この PC の連携を解除しました。必要な場合は会社の管理画面でも許可を取り消してください。"};
                return true;
            }
        }
    }
}
