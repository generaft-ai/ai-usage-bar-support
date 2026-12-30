using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    // Only a reviewed single snapshot can be copied. A time-limited live
    // document must never be converted into a permanent one-off snapshot.
    internal sealed class TeamUpgrade:ShareForm
    {
        readonly Peer peer;
        internal TeamUpgrade(Peer selected):base("平文の受け取りを見直す",704,448)
        {
            peer=selected;
            L("暗号化に切り替え",22,10,655,38,Heading);
            L("対象　"+peer.Name,22,54,654,30,Strong);
            L("今後の共有を暗号化",22,97,654,27,Strong);
            L("「受け取り設定」で「暗号化された共有だけを受け取る」をオンにして保存します。\n新しい共有鍵を相手に別経路で渡します。自動共有は送信側で平文の共有を停止し、\n新しい専用フォルダー、共有鍵、項目、期限を確認してから再度開始してください。",22,129,663,79);
            L("登録済みの単発ファイルを暗号化して保存",22,218,660,28,Strong);
            L("本人の許可を得た単発の受信ファイルだけを、相手専用の新しい鍵で暗号化してこの PC に\nコピーし、受け取り先をそのコピーに切り替えます。自動共有やフォルダーは対象外です。\nどちらの方法でも元の平文や同期先の履歴は残ります。共有先のアクセス権も確認してください。",22,250,663,82);
            L("この画面から送信、元ファイルの上書き・削除は行いません。",22,338,654,27);
            var copy=B("単発の暗号化コピー…",22,387,230,Copy);
            copy.Enabled=CanCopy(peer);
            B("受け取り設定を開く",263,387,232,()=>DialogResult=DialogResult.OK,true);
            CancelButton=B("閉じる",547,387,133,Close);
        }
        internal static bool CanCopy(Peer p)
        {
            return p!=null && p.Enabled && p.Secret=="" && !String.IsNullOrEmpty(p.Folder) &&
                p.Folder.EndsWith(Sharing.Extension,StringComparison.OrdinalIgnoreCase);
        }
        internal static List<PromptItem> SnapshotOf(Peer original)
        {
            if(!CanCopy(original))throw new FormatException();
            // Enforce a single local file before and after reading.
            Sharing.InviteOf(original.Folder);
            int errors;
            var rows=Sharing.ReadPeer(original,out errors);
            if(errors!=0 || rows.Count==0 || rows.Any(x=>x.SharedUtc!=DateTime.MinValue) ||
                Sharing.InviteOf(original.Folder)!=(original.Invite??""))throw new FormatException();
            return rows;
        }
        static bool Match(List<PromptItem> a,List<PromptItem> b)
        {
            return a.Count==b.Count && a.Zip(b,(x,y)=>x.Provider==y.Provider && x.Text==y.Text &&
                x.Kind==y.Kind && x.Utc==y.Utc && x.SharedUtc==y.SharedUtc).All(ok=>ok);
        }
        internal static Peer CopyVerified(string root,Peer original,List<PromptItem> reviewed)
        {
            var peers=Sharing.LoadAt(root);
            var current=peers.Single(p=>p.Name==original.Name && p.Folder==original.Folder &&
                p.Invite==original.Invite && p.Enabled && p.Secret=="");
            var items=SnapshotOf(current);
            if(!Match(items,reviewed))throw new FormatException();
            var next=new Peer{Name=current.Name,Invite=current.Invite,Enabled=true,Secret=ShareProtection.Generate(),
                Folder=Path.Combine(root,"saved-"+Guid.NewGuid().ToString("N")+Sharing.Extension)};
            Sharing.Export(next.Folder,items,next.Invite,next.Secret);
            int errors;
            if(!Match(items,Sharing.ReadPeer(next,out errors)) || errors!=0)throw new FormatException();
            peers[peers.IndexOf(current)]=next;
            Sharing.SaveAt(root,peers);
            return next;
        }
        void Copy()
        {
            List<PromptItem> items;
            try{items=SnapshotOf(peer);}
            catch{Warn("本人が共有した有効な単発ファイルを選んでください。自動共有の履歴はコピーできません。");return;}
            var types=String.Join("、",items.GroupBy(x=>Kind(x)).Select(x=>x.Key+" "+x.Count()+" 件"));
            if(!Confirm("対象　"+peer.Name+"\n元のファイル　"+peer.Folder+"\n内容　"+types+
                "\n保存先　"+Feeds.Root+"\n\nこのファイル全体の保存について相手の許可を得ていますか？"+
                "\n元の平文は残ります。コピー後、元のファイルの変更は反映されません。"+
                "\n\n暗号化コピーを作り、登録を切り替えますか？"))return;
            Peer updated;
            try{updated=CopyVerified(Feeds.Root,peer,items);}
            catch{Warn("切り替えを確認できません。登録や内容の変更、ファイルサイズ、保存先を確認してください。保存先に暗号化コピーが残る場合があります。");return;}
            Warn("暗号化したコピーに切り替えました。元の平文は残ります。\n保存先　"+updated.Folder+
                 "\n今後の共有に使う鍵は「受け取り設定」で確認できます。");
            DialogResult=DialogResult.Cancel;
        }
    }
}
