using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace UsageSessions
{
    internal partial class Snapshot
    {
        // Display only. A previous console reading must never be shared, counted
        // as a new observation or used to route requests.
        internal List<Quota> SakanaLast=new List<Quota>();
    }
    // Independent of the paid Fugu dispatch key. Use only a key registered in
    // this dialog, never automatically select a credential from another app.
    internal static class SakanaLink
    {
        const string Purpose="Sessions.Sakana.Usage.1\n";
        static string PathName {get{return Path.Combine(Feeds.Root,"sakana-usage.bin");}}
        internal static List<Quota> Recent(List<Quota> items,DateTime now){
            if(items.Count!=2 || items[0].Utc!=items[1].Utc ||
                !items.All(q=>q.Provider=="Sakana" && q.Utc<=now && q.Utc>now.AddMinutes(-30)
                && (q.Detail??"").StartsWith("Sakana AI Console",StringComparison.Ordinal) && q.Fresh(now)))
                return new List<Quota>();
            return new List<Quota>(items);
        }
        internal static bool Valid(string value){
            return value!=null && value.Length>=12 && value.Length<=4096 &&
                Regex.IsMatch(value,@"\A[A-Za-z0-9._~+/-]+=*\z");
        }
        internal static string Open(byte[] bytes){
            string value=Desk.Unseal(bytes);
            if(!value.StartsWith(Purpose,StringComparison.Ordinal))throw new FormatException();
            value=value.Substring(Purpose.Length);
            if(!Valid(value))throw new FormatException();
            return value;
        }
        internal static byte[] Protect(string value){
            if(!Valid(value))throw new FormatException();
            return Desk.Seal(Purpose+value);
        }
        static readonly object gate=new object();
        static int generation;
        internal static int Version {get{lock(gate)return generation;}}
        internal static bool Registered{get{lock(gate)return File.Exists(PathName);}}
        // Bind metadata to the active 01 key. Never fall back to a different
        // account on a profile read error or a manual account change.
        internal static string Active01(){
            var book=new PersonalBook();
            if(book.Failed)throw new IOException();
            var entry=book.Get(1,"Sakana");
            if(entry!=null){
                string dir=Path.Combine(ProfileRun.Locate(entry),"home");
                ProfileRun.Local(dir);
                string key=SakanaProfile.Restore(Path.Combine(dir,"sakana-profile.bin"));
                if(entry.Identity!=SakanaApiLog.Identity(key))throw new IOException();
                return key;
            }
            lock(gate){
                if(!Registered)return null;
                ProfileRun.Local(Feeds.Root);
                var f=new FileInfo(PathName);
                if(f.Length<1 || f.Length>12000 || (f.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
                return Open(File.ReadAllBytes(f.FullName));
            }
        }
        internal static bool IsPrimary(string key){
            lock(gate){
                if(!Registered)return false;
                var f=new FileInfo(PathName);
                if(f.Length>12000 || ((f.Attributes|f.Directory.Attributes)&FileAttributes.ReparsePoint)!=0)throw new IOException();
                return Open(File.ReadAllBytes(PathName))==key;
            }
        }
        internal static void Save(string value){
            lock(gate){
                if(value==""){
                    if(Registered){
                        if(((File.GetAttributes(PathName)|File.GetAttributes(Feeds.Root))&FileAttributes.ReparsePoint)!=0)
                            throw new IOException();
                        File.Delete(PathName);
                    }
                }else Desk.Write(PathName,Protect(value));
                generation++;
                PlanCache.Clear("Sakana");
            }
        }
        internal static List<Quota> Fetch(out string status){
            status="残量キーを読み取れません。再登録してください";
            string key=null;
            int id;
            try{
                lock(gate){
                    id=generation;
                    if(Registered){
                        var f=new FileInfo(PathName);
                        if(f.Length<1 || f.Length>12000 || ((f.Attributes|File.GetAttributes(Feeds.Root))&FileAttributes.ReparsePoint)!=0)
                            return new List<Quota>();
                        key=Open(File.ReadAllBytes(f.FullName));
                    }
                }
            }catch{return new List<Quota>();}
            // An API failure must not silently select a different web account.
            var result=key==null?Sakana.Probe(out status):SakanaUsage.Fetch(key,out status);
            lock(gate){
                if(id==generation){
                    if(key!=null){
                        if(result.Count>0 && result[0].LocalPlan!="")PlanCache.Observe("Sakana",result[0].LocalPlan,true);
                        else PlanCache.Clear("Sakana");
                    }
                    return result;
                }
                if(key==null)PlanCache.Clear("Sakana");
            }
            status="接続先を変更しました";
            return new List<Quota>();
        }
    }

    internal sealed class SakanaKeyForm:ShareForm
    {
        const string Keys="https://console.sakana.ai/api-keys";
        readonly TextBox input;
        internal bool Changed;
        readonly Button connect,save,remove,manage;
        readonly Label progress;
        volatile bool stopped;
        volatile int attempt;
        internal SakanaKeyForm():base("Sakana の残量キー",610,424){
            L("Sakana の残量を自動で確認",20,14,564,39,Heading);
            L("01 のアカウントでログインし、公式サイトでキーの発行を許可してください。接続後はブラウザーを閉じても"+UsageSchedule.Timing("約 1 分ごと")+"に確認できます。",20,57,564,48);
            connect=B("公式ログインで連携",20,111,206,Connect,true);
            progress=L(SakanaLink.Registered?"登録済み ・ 変更時だけ再連携してください":"未登録 ・ キーの入力は不要です",237,105,350,47,Strong);
            manage=B("公式のキー管理を開く",20,168,206,delegate{
                try{using(Process.Start(new ProcessStartInfo(Keys){UseShellExecute=true})){}}
                catch{Warn("Sakana AI Console で「APIキー」を開いてください。");}
            });
            L("自動送信できない場合は、発行済みキーを下に入力",237,168,350,35);
            input=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=4096,ShortcutsEnabled=true},
                20,218,565,32,"残量確認用の Sakana API キー");
            L("Windows ユーザー単位で暗号化します。自動処理は残量の照会のみです。活用レポートの「Sakana 01 で会話」から毎回許可したときだけ送信します。",20,256,567,45);
            L("キーの保存・削除はすぐに反映されます。自動取得のオン・オフは「AI をつなぐ」で保存します。",20,304,567,44);
            remove=B("この PC から削除",20,364,172,delegate{
                if(Confirm("残量キーをこの PC から削除しますか？ 発行元では無効になりません。自動取得がオンなら、請求画面の確認に戻ります。"))Store("");
            });
            remove.Enabled=SakanaLink.Registered;
            B("戻る",311,364,120,Close);
            save=B("保存",442,364,144,delegate{
                if(!SakanaLink.Valid(input.Text.Trim())){Warn("入力した API キーを確認してください。");return;}
                ValidateKey(input.Text.Trim(),++attempt,SakanaLink.Version);
            });
            FormClosing+=delegate{stopped=true;};
            Disposed+=delegate{stopped=true;};
        }
        bool Active(int id){return !stopped && id==attempt && !IsDisposed;}
        void Ready(){
            connect.Enabled=manage.Enabled=save.Enabled=input.Enabled=true;
            remove.Enabled=SakanaLink.Registered;
        }
        // The console can display a one-time key when the browser cannot
        // reach loopback. Let the user paste it without requesting another key.
        internal void WaitForConsole(){
            connect.Enabled=manage.Enabled=remove.Enabled=false;
            input.Enabled=save.Enabled=true;
            progress.Text="公式サイトで 5 分以内に許可。キーが表示されたら下に貼り付けて「保存」。";
        }
        async void Connect(){
            if(!connect.Enabled || stopped || !Confirm(
                "公式サイトで新しい API キーの発行を申請します。同じ接続名で発行済みのキーは置き換わる場合があります。キー自体は有料処理にも使える場合がありますが、Sessions はこの PC に暗号化して保存し、自動では残量の照会だけに使います。「Sakana 01 で会話」で毎回許可した場合だけ質問を送信します。続けますか？"))return;
            int id=++attempt,version=SakanaLink.Version;
            input.Clear();
            WaitForConsole();
            string key=null;
            try{
                key=await Task.Run(()=>SakanaProfile.Authorize(url=>{
                    if(!stopped && id==attempt)using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}
                },()=>stopped || id!=attempt,300000));
            }catch(Exception){}
            if(!Active(id))return;
            if(!SakanaLink.Valid(key) || version!=SakanaLink.Version){
                progress.Text="受信できませんでした。発行済みのキーがあれば下に貼り付けてください。";
                Ready();
                return;
            }
            ValidateKey(key,id,version);
        }
        // Manual submission supersedes any pending callback. Both paths must
        // verify an actual usage response before replacing the active key.
        async void ValidateKey(string key,int id,int version){
            if(!Active(id))return;
            connect.Enabled=manage.Enabled=save.Enabled=remove.Enabled=input.Enabled=false;
            progress.Text="利用枠を確認しています…";
            try{
                bool valid=await Task.Run(()=>{
                    string status;
                    var quotas=SakanaUsage.Fetch(key,out status);
                    return quotas.Count>0 || SakanaUsage.BalanceOnly(status);
                });
                if(!Active(id))return;
                if(!valid || version!=SakanaLink.Version){
                    progress.Text="照会できず保存しませんでした。入力と通信を確認して再度保存してください。";
                    return;
                }
                Store(key);
            }catch(Exception){
                if(Active(id))progress.Text="接続できません。公式画面でキーの発行状況を確認してください。";
            }finally{
                if(Active(id))Ready();
            }
        }
        void Store(string value){
            try{SakanaLink.Save(value);input.Clear();Changed=true;Close();}
            catch{Warn("登録を更新できません。Windows の保存先を確認してください。");}
        }
    }
}
