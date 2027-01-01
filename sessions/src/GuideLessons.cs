namespace UsageSessions {
    internal sealed class GuideLesson {
        internal string Title,Hint,Action,Button,Check;
        internal const string PracticePrompt="空はどうして青いの？ 小学生にもわかる言葉で、3文で教えて。";

        GuideLesson(string action,string title,string hint,string button,string check){
            Action=action;Title=title;Hint=hint;Button=button;Check=check;
        }

        internal static readonly GuideLesson[] All={
            new GuideLesson("connect","使う AI をつなごう",
                "会社の Copilot や Gemini は上のボタンから。使いたい AI にチェックして「保存して再確認」を押そう。Muse はホームの「残量」→「全枠」で「＋ ログイン」を押すと 10 アカウントまでつなげるよ。",
                "AI を選ぶ","使いたい AI の名前は見つかった？"),
            new GuideLesson("forecast","あとどれくらい使える？",
                "AI の名前を探して「残量」を見よう。50% ならあと半分。「連携待ち」なら、まだ残りがわからないよ。",
                "残りを見てみる","残りの量はどこに書いてあるかな？"),
            new GuideLesson("practice","質問を作ってみよう",
                "AI を１つ選んで「送信内容を確認」を押そう。練習だから、質問は送られないよ。",
                "例文で練習する","どの AI に何を聞くか、送る前に見られた？"),
            new GuideLesson("results","答えはどこに届く？",
                "このアプリで頼んだことを上の表で１つ選ぼう。下に質問と答えが出るよ。まだ送っていなければ空でも大丈夫。",
                "届いた回答を見る","答えが出る場所はわかった？"),
            new GuideLesson("how","続きを忘れないようにしよう",
                "ホームの作業を１つ選んで「メモする」を押すと、次にやることを書けるよ。ほかの AI に続きを頼む方法も見てみよう。",
                "整理のしかたを見る","続きを書き残すボタンはわかった？"),
            new GuideLesson("search","前の会話を探そう",
                "「キーワード」に覚えている言葉を１つ入れて「検索」を押そう。見つからないときは言葉を短くしてみてね。",
                "会話を探す","探したい言葉を入れて「検索」を押せた？"),
            new GuideLesson("files","作ったものを探そう",
                "ファイルの名前の一部を入れてみよう。見つけたら選んで「フォルダーで選択」を押すと、しまってある場所が開くよ。",
                "ファイルを探す","名前で探す場所は見つかった？"),
            new GuideLesson("money","いくらかかった？",
                "「今月」を押そう。「支払済み」は領収書でわかった金額だよ。「翌月予測」は来月いくらかかりそうかの目安だよ。",
                "今月の料金を見る","払った金額と来月の予想を見分けられた？"),
            new GuideLesson("notice","夜はお知らせを休もう",
                "「おやすみ時間」にチェックを入れよう。夜１０時から朝８時までなら、左を２２、右を８にして「保存」を押そう。",
                "お知らせを決める","お知らせを休む時間を選べた？"),
            new GuideLesson("invite","仲間と使ってみよう",
                "１人で使うなら飛ばしてね。招待するときは、送る前に相手のアドレスを確かめよう。相手が許したことだけが見えるよ。",
                "招待の手順を見る","何を見せるか決めるのはだれかな？")
        };
    }
}
