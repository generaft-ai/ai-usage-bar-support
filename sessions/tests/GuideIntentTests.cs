using System;
namespace UsageSessions {
    internal static class GuideIntentTests {
        static int count;
        static void Check(string expected,params string[] examples){
            foreach(string example in examples){
                count++;
                string actual=GuideIntent.Resolve(example);
                if(actual!=expected)throw new Exception("Guide phrase "+count+" expected ["+expected+"] got ["+actual+"]");
            }
        }
        internal static void Main(){
            Check("quiet","夜は静かにして","よるはしずかにしてほしいです。","２２時から８時まで静かにして","22:00〜08:00は通知をオフにして","おやすみモードをオンにして","夜はお知らせを休む");
            Check("finish","終わったら教えて","おわったらおしえて！","AIの作業が終わったら知らせてください","仕事が完了したら通知して","完了通知をオンにして");
            Check("low","残りが少なくなったら教えて","のこりがすくなくなったらおしえて","残量が１５％以下になったらしらせて","残量不足の通知をつけて");
            Check("pin","ミニ表示を一番手前にして","ミニ画面を常に最前面にして","小さい画面をいつも手前に表示して");
            Check("hide","内容を隠して","ないようをかくして","作業名を非表示にして");
            Check("active","作業中だけ見せて","いまうごいているしごとだけみせて","実行中だけ表示して","動いてるものだけにして");
            Check("reset","絞り込みを解除して","すべての作業を表示","ぜんぶみせて","検索条件をリセットして");
            Check("refresh","更新","今すぐ更新して","ざんりょうをこうしんして");
            Check("alert","気になる作業だけを見る","エラーがある作業を見せて","要確認だけ","止まっている仕事を探して");
            Check("mini","小さく表示する","ミニ表示","ちいさくして");
            Check("connect","Microsoft 365 Copilot をつないで","Gemini にログイン","コパイロットをつなぎたい","ジェミニをつないで","最初に AI をつなぐ","Codex をつないで","何から始めたらいい？","AIをつなぎたい","接続");
            Check("link-claude","Ｃｌａｕｄｅ Ｃｏｄｅをつないで","くろーどをつないで","Claudeの残量を自動取得して","クロードと連携したい");
            Check("link-grok","Grokをつないで","グロックを設定して");
            Check("link-kimi","Kimiを連携して","ＫＩＭＩにログイン","キミーをつないで");
            Check("link-antigravity","アンチグラビティーをつなぎたい","Google Antigravity と連携して");
            Check("link-sakana","Sakana AIをつないで","さかなをつないで","魚AIの自動取得をオンにして");
            Check("forecast","あとどれくらい使える？","あとどのくらい使えるか見る","Claudeの残量を教えて","のこりをみせて");
            Check("invite","友だちや仲間を招待する","メンバーを追加したい","招待メールの準備をして");
            Check("search","前の会話を見つける","まえのかいわをさがして","チャットを検索して");
            Check("new","AI に仕事を頼む","しごとをたのみたい");
            Check("results","AI からの回答を読む","答えを見せて","届いた回答を見る");
            Check("files","作ったファイルを探す","ふぁいるはどこ？");
            Check("money","料金や契約を調べる","今月の料金を見せて","お金はいくら？");
            Check("team","みんなの様子を見る","メンバーの利用状況を見せて");
            Check("monthly","月ごとに利用を比べる","月別の使用量をみたい");
            Check("receipt","領収書を取り込む");
            Check("history","共有した内容を見る");
            Check("edit","別の AI を追加する");
            Check("notice","通知の時間を決める","通知と表示");
            Check("how","引き継ぎ・整理の方法");
            Check("tray","タスクバーにしまう");
            Check("manual","詳しい説明を読む");
            Check("feedback","感想を送る");
            Check("quiet","夜22時から朝8時に通知を止める","夜はお知らせを休もう");
            Check("finish","完了通知を有効にする");
            Check("low","残り15%で通知する","残り15%で通知して");
            Check("pin","ミニ表示を常に手前にする");
            Check("hide","作業内容を隠す");
            Check("active","作業中のものだけ表示");
            Check("reset","一覧の絞り込みを解除");
            Check("refresh","最新に更新");
            Check("alert","止まった作業の確認");
            Check("tray","画面をしまう");
            Check("quiet","夜のお知らせを休む");
            Check("finish","作業が終わったら知らせる");
            Check("low","残り 15% 以下で知らせる");
            Check("pin","ミニ表示を前に出す");
            Check("",null,"","　 ","\ud800",new string('a',121),"お願い","わからない","夜は静かにしないで","内容を隠さないで",
                "完了通知をオフにして","残り10%になったら教えて","残量が20％以下になったら教えて","21時から7時まで静かにして",
                "22時から8時30分まで通知をオフにして","22:00から8:30まで静かにして","夜は静かにして、内容を隠して",
                "AIをつないで\n内容を隠して","ClaudeとGrokをつないで","内容を隠してから更新して","支払いして","全部消して",
                "友だちに今すぐメールを送信","招待メールを送って example@example.org","招待リンク https://example.org/",
                "パスワードは秘密です","Claudeをつないで sk-test","AIに勝手に頼んで","ログインしない","更新して; exit","quiet","link-claude");
            Console.WriteLine("Offline guide suggestions: "+count+" checks passed.");
        }
    }
}
