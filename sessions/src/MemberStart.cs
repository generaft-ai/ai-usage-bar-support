using System;
using System.Drawing;
using System.Windows.Forms;

namespace UsageSessions
{
    // Navigation only. Registration, review and consent stay with the existing dialogs.
    internal sealed class MemberStart : ShareForm
    {
        internal string Choice="";

        internal MemberStart() : base("メンバーを追加  |  AI Usage Bar Sessions",720,558)
        {
            L("メンバーの利用状況を見る",24,11,670,40,Heading);
            L("招待した相手が、自分の PC で共有を許可した項目だけが一覧に表示されます。",25,51,668,25);

            Step(86,"1","あなたが相手を登録",
                "表示名と宛先を入力すると、Gmail で招待の下書きを開けます。\n宛先と本文を確認し、Gmail で送信を確定してください。");
            AcceptButton=B("登録・招待へ",524,113,170,()=>Choose("add"),true);

            var key=L("登録時に発行される共有鍵は、本人を確認し、招待メールや共有先とは別の安全な経路で渡してください。",25,176,669,39,Small);
            key.Padding=new Padding(D(10),0,D(8),0);
            key.BackColor=Color.FromArgb(223,242,240);
            key.ForeColor=Teal;

            Step(225,"2","相手が共有範囲を選択",
                "相手は招待コードと共有鍵を使い、自動共有する AI・項目・期限を指定して同意します。\n残量の共有は「最新の利用枠の残り（%）」を選びます。1 回だけのファイル共有もできます。",615);

            Step(317,"3","あなたが受け取り先を指定",
                "登録した相手を選び、自動共有なら 2 人専用の同期フォルダーを、\n1 回だけなら受け取って PC に保存したファイルを指定します。");
            B("受け取り設定へ",524,344,170,()=>Choose("settings"));

            L("",24,413,670,1).BackColor=Line;
            L("招待を受け取った方",24,425,665,27,Strong);
            L("自分の利用状況を共有する場合はこちら。1 回だけなら、次の画面で「自分の履歴・共有」を開きます。",25,454,670,27);
            B("自動共有を設定・停止",24,498,198,()=>Choose("send"));
            B("1 回だけ共有する",232,498,172,()=>Choose("once"));
            CancelButton=B("閉じる",583,498,111,Close);
        }

        void Step(int y,string number,string title,string description,int width=440)
        {
            var marker=L(number,24,y+4,32,32,Strong);
            marker.TextAlign=ContentAlignment.MiddleCenter;
            marker.BackColor=Ink;
            marker.ForeColor=Color.White;
            L(title,70,y,430,27,Strong);
            L(description,70,y+28,width,51);
        }

        void Choose(string choice)
        {
            Choice=choice;
            DialogResult=DialogResult.OK;
            Close();
        }
    }
}
