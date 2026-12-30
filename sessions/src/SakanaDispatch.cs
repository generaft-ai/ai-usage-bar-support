using System;
using System.Net;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace UsageSessions {
 internal static class SakanaDispatch {
    internal const string Endpoint="https://api.sakana.ai/v1/chat/completions";
    static string FilePath{get{return Path.Combine(Feeds.Root,"fugu-key.bin");}}
    static bool Valid(string key){return !String.IsNullOrWhiteSpace(key)&&key.Length>=12&&key.Length<=4096&&key.All(c=>c>32&&c<127);}
    static string Key(){
        var f=new FileInfo(FilePath);
        if(!f.Exists || f.Length>12000 || (f.Attributes&FileAttributes.ReparsePoint)!=0)return "";
        string value=Desk.Unseal(File.ReadAllBytes(f.FullName));
        return value.StartsWith("Sakana.Fugu\n",StringComparison.Ordinal)?value.Substring(12):"";
    }
    internal static bool Configured{get{try{return Valid(Key());}catch{return false;}}}
    internal static void Set(string value){
        if(value==""){if(File.Exists(FilePath))File.Delete(FilePath);return;}
        if(!Valid(value))throw new FormatException();
        Desk.Write(FilePath,Desk.Seal("Sakana.Fugu\n"+value));
    }
    internal static string Parse(string result){
        var j=new JavaScriptSerializer{RecursionLimit=24,MaxJsonLength=1048576};
        var root=j.DeserializeObject(result) as Map;
        var choices=Feeds.Get(root,"choices") as object[];
        if(choices==null || choices.Length==0)return "";
        var first=choices[0] as Map;
        if(Feeds.Get(first,"finish_reason") as string!="stop")return "";
        return (Feeds.Get(Feeds.Get(first,"message") as Map,"content") as string??"").Trim();
    }
    internal static string Ask(string prompt,Func<bool> stop,out string note){
        note="Sakana API ・ 認証と利用枠をご確認ください";
        string key=Key();
        if(!Valid(key) || stop())return "";
        var body=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {model="fugu",messages=new[]{new {role="user",content=prompt}},stream=false}));
        var req=(HttpWebRequest)WebRequest.Create(Endpoint);
        req.Method="POST";req.AllowAutoRedirect=false;req.UseDefaultCredentials=false;req.KeepAlive=false;
        req.ContentType="application/json";req.ContentLength=body.Length;req.Timeout=600000;req.ReadWriteTimeout=600000;
        req.Headers[HttpRequestHeader.Authorization]="Bearer "+key;
        using(var timer=new System.Threading.Timer(o=>{if(stop())req.Abort();},null,0,350)){
            try{
                using(var dest=req.GetRequestStream())dest.Write(body,0,body.Length);
                using(var resp=(HttpWebResponse)req.GetResponse())
                using(var stream=resp.GetResponseStream())
                using(var bytes=new MemoryStream()){
                    if(resp.StatusCode!=HttpStatusCode.OK)return "";
                    byte[] buffer=new byte[8192];int n;
                    while((n=stream.Read(buffer,0,buffer.Length))>0){if(bytes.Length+n>1048576)return "";bytes.Write(buffer,0,n);}
                    return Parse(Encoding.UTF8.GetString(bytes.ToArray()));
                }
            }catch(WebException e){
                if(e.Response is HttpWebResponse && (int)((HttpWebResponse)e.Response).StatusCode==429)note=Dispatch.Limit;
                if(e.Response!=null)e.Response.Dispose();
                return "";
            }
        }
    }
 }
 internal sealed class SakanaSetup:ShareForm{
    internal SakanaSetup():base("Sakana Fugu への依頼",630,368){
        L("Sakana Fugu の API 連携",20,15,530,38,Heading);
        L("ここでのキー登録は共同依頼の送信用です。残量の自動確認は「AI をつなぐ」の「残量キーを設定」から別に登録します。",20,61,585,59);
        L("本人の API キーを Windows ユーザー単位で保護して保存します。過去のキーを表示したり、共有したりしません。利用条件により従量料金が発生します。",20,125,590,56);
        L(SakanaDispatch.Configured?"登録済み ・ 変更時だけ新しいキーを入力":"未登録 ・ 公式の Sakana AI Console で発行したキー",21,188,583,30,Strong);
        var t=Add(new TextBox{UseSystemPasswordChar=true,MaxLength=4096},20,225,587,29,"Sakana API キー");
        B("この端末から削除",20,297,178,()=>{if(Confirm("この端末の登録を削除しますか？ 発行元のキーは無効になりません。"))Store("");});
        B("戻る",325,297,125,Close);
        B("保存",459,297,147,()=>{if(t.Text.Trim()==""){Warn("新しいキーを入力してください。");return;}Store(t.Text.Trim());},true);
    }
    void Store(string s){
        try{if(Dispatch.Running){Warn("共同依頼の終了後に変更できます。");return;}SakanaDispatch.Set(s);Close();}
        catch{Warn("登録を更新できません。入力形式と保存先を確認してください。");}
    }
 }
}
