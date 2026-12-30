using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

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
        internal SakanaKeyForm():base("Sakana の残量キー",610,372){
            L("Sakana の残量を自動で確認",20,14,564,39,Heading);
            L("最初に一度だけ、本人の Sakana API キーを登録します。登録後はブラウザーを閉じても約 1 分ごとに確認できます。",20,60,564,48);
            B("公式のキー管理を開く",20,115,206,delegate{
                try{using(Process.Start(new ProcessStartInfo(Keys){UseShellExecute=true})){}}
                catch{Warn("Sakana AI Console で「APIキー」を開いてください。");}
            });
            L(SakanaLink.Registered?"登録済み ・ 変更時だけ入力してください":"未登録 ・ チャットには貼らないでください",244,114,346,38,Strong);
            input=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=4096,ShortcutsEnabled=true},
                20,168,565,32,"残量確認用の Sakana API キー");
            L("この Windows ユーザー用に暗号化し、残量の照会だけに使います。キー自体は有料の実行もできる場合があります。共同依頼のキーとは別です。",20,210,567,45);
            L("キーの保存・削除はすぐに反映されます。自動取得のオン・オフは「AI をつなぐ」で保存します。",20,256,567,40);
            B("この PC から削除",20,310,172,delegate{
                if(Confirm("残量キーをこの PC から削除しますか？ 発行元では無効になりません。自動取得がオンなら、請求画面の確認に戻ります。"))Store("");
            }).Enabled=SakanaLink.Registered;
            B("戻る",311,310,120,Close);
            B("保存",442,310,144,delegate{
                if(!SakanaLink.Valid(input.Text.Trim())){Warn("入力した API キーを確認してください。");return;}
                Store(input.Text.Trim());
            },true);
        }
        void Store(string value){
            try{SakanaLink.Save(value);input.Clear();Changed=true;Close();}
            catch{Warn("登録を更新できません。Windows の保存先を確認してください。");}
        }
    }
}
