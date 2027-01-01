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
            if(id==Version)return result;
            PlanCache.Clear("Sakana");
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
        internal SakanaKeyForm():base("Sakana の残量キー",610,424){
            L("Sakana の残量を自動で確認",20,14,564,39,Heading);
            L("01 のアカウントでログインし、公式サイトでキーの発行を許可してください。接続後はブラウザーを閉じても約 1 分ごとに確認できます。",20,57,564,48);
            connect=B("公式ログインで連携",20,111,206,Connect,true);
            progress=L(SakanaLink.Registered?"登録済み ・ 変更時だけ再連携してください":"未登録 ・ キーの入力は不要です",237,105,350,47,Strong);
            manage=B("公式のキー管理を開く",20,168,206,delegate{
                try{using(Process.Start(new ProcessStartInfo(Keys){UseShellExecute=true})){}}
                catch{Warn("Sakana AI Console で「APIキー」を開いてください。");}
            });
            L("発行済みのキーを使う場合のみ下に入力",237,168,350,35);
            input=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=4096,ShortcutsEnabled=true},
                20,218,565,32,"残量確認用の Sakana API キー");
            L("この Windows ユーザー用に暗号化し、残量の照会だけに使います。キー自体は有料の実行もできる場合があります。共同依頼のキーとは別です。",20,256,567,45);
            L("キーの保存・削除はすぐに反映されます。自動取得のオン・オフは「AI をつなぐ」で保存します。",20,304,567,44);
            remove=B("この PC から削除",20,364,172,delegate{
                if(Confirm("残量キーをこの PC から削除しますか？ 発行元では無効になりません。自動取得がオンなら、請求画面の確認に戻ります。"))Store("");
            });
            remove.Enabled=SakanaLink.Registered;
            B("戻る",311,364,120,Close);
            save=B("保存",442,364,144,delegate{
                if(!SakanaLink.Valid(input.Text.Trim())){Warn("入力した API キーを確認してください。");return;}
                Store(input.Text.Trim());
            });
            FormClosing+=delegate{stopped=true;};
            Disposed+=delegate{stopped=true;};
        }
        async void Connect(){
            if(!connect.Enabled || stopped || !Confirm(
                "公式サイトを開いて新しい API キーの発行を申請します。キーは有料の処理にも使える場合があります。Sessions はこの PC に暗号化して保存し、残量の照会だけに使います。"+
                (SakanaLink.Registered?"成功すると登録先を変更します。古いキーは発行元では失効しません。":"")+
                "続けますか？"))return;
            int version=SakanaLink.Version;
            connect.Enabled=manage.Enabled=save.Enabled=remove.Enabled=input.Enabled=false;
            progress.Text="公式画面で本人のアカウントを確認し、5 分以内に許可してください。";
            try{
                string key=await Task.Run(()=>SakanaProfile.Authorize(url=>{
                    if(!stopped)using(Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}
                },()=>stopped,300000));
                if(stopped || IsDisposed)return;
                if(!SakanaLink.Valid(key) || version!=SakanaLink.Version){
                    progress.Text="連携を確認できませんでした。もう一度お試しください。";
                    return;
                }
                progress.Text="利用枠を確認しています…";
                bool valid=await Task.Run(()=>{
                    string status;
                    var quotas=SakanaUsage.Fetch(key,out status);
                    return quotas.Count>0 || status.StartsWith("Sakana API ・ プラン枠は未取得",StringComparison.Ordinal);
                });
                if(stopped || IsDisposed)return;
                if(!valid || version!=SakanaLink.Version){
                    progress.Text="照会できず保存しませんでした。公式画面で不要なキーを削除できます。";
                    return;
                }
                Store(key);
            }catch(Exception){
                if(!stopped && !IsDisposed)progress.Text="接続できません。公式画面でキーの発行状況を確認してください。";
            }finally{
                if(!stopped && !IsDisposed){
                    connect.Enabled=manage.Enabled=save.Enabled=input.Enabled=true;
                    remove.Enabled=SakanaLink.Registered;
                }
            }
        }
        void Store(string value){
            try{SakanaLink.Save(value);input.Clear();Changed=true;Close();}
            catch{Warn("登録を更新できません。Windows の保存先を確認してください。");}
        }
    }
}
