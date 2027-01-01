using System;
using System.Text;
using System.Text.RegularExpressions;

namespace UsageSessions {
    // Only suggest a known guide card. Never dispatch a task or pass the input
    // through as a setting, command, provider name, URL or message.
    internal static class GuideIntent {
        const string Show=@"(?:を|が|は)?(?:(?:見|み)(?:る|たい|せて|て|せてほしい|てみる)|(?:表示|ひょうじ|確認)(?:して|したい|する)?|(?:調べ|しらべ)(?:る|たい|て)|(?:開|ひら)(?:く|いて|きたい)|(?:探|さが)(?:す|して|したい))";
        const string Ask=@"(?:を|で|に|が)?(?:教えて|おしえて|知らせて|しらせて|通知して|つうちして|通知する|通知がほしい|知らせる)";
        const string Left=@"(?:残り(?:の量|時間|枠|容量)?|のこり(?:じかん)?|残量|ざんりょう|利用枠|使用量|利用量|使える量)";
        const string Task=@"(?:仕事|しごと|作業|さぎょう|タスク|依頼)";
        const string Notice=@"(?:通知|つうち|お知らせ)";
        const string Mini=@"(?:ミニ(?:表示|画面|ウィンドウ)?|小さい画面|小さな画面)";
        const string Enable=@"(?:を?(?:設定して|設定する|つけて|(?:オン|有効)?に(?:して|する|したい|してほしい)))?";
        const string Connect=@"(?:つないで|繋いで|つなげて|つなぐ|つなぎたい|つなげたい|連携|れんけい|接続|せつぞく|ログイン|追加|登録|設定)(?:して|したい|する|してほしい)?";
        const string Setup=@"(?:(?:の)?(?:自動取得|自動更新|自動連携|連携|接続|ログイン)(?:を|の)?(?:設定)?(?:して|したい|する|をオンにして|を有効にして)?|(?:の)?"+Left+@"を?自動(?:で)?(?:取得|更新|確認)(?:する|して|したい)?)";
        const string Night=@"(?:夜(?:間)?|よる|寝るとき|ねるとき|(?:夜?22(?:時|:00)?|夜10時)(?:から|~|〜|-)(?:朝)?0?8(?:時|:00)?(?:まで)?)";

        // Match the entire utterance, including optional polite wording. In
        // particular, do not strip numbers, negations or a second request.
        static Regex Pattern(string text){
            return new Regex(@"\A(?:"+Kana(text)+@")\z",RegexOptions.CultureInvariant|RegexOptions.ExplicitCapture,
                TimeSpan.FromMilliseconds(100));
        }
        static string Kana(string text){
            var chars=text.ToCharArray();
            for(int i=0;i<chars.Length;i++)
                if(chars[i]>='ァ' && chars[i]<='ヶ')chars[i]=(char)(chars[i]-0x60);
            return new string(chars);
        }
        sealed class Rule {
            internal readonly string Id;
            internal readonly Regex Match;
            internal Rule(string id,string pattern){Id=id;Match=Pattern(pattern);}
        }
        static Rule Link(string id,string name){
            return new Rule(id,@"(?:"+name+@")(?:を|と|に|の)?(?:"+Connect+"|"+Setup+@")");
        }
        static readonly Rule[] Rules={
            new Rule("quiet",Night+@"(?:は|に|だけ|の間は|の)?(?:"+Notice+@"(?:を|は)?)?(?:静か|しずか)(?:に|にして|にする|にしたい|にしてほしい)|"+
                Night+@"(?:は|の|だけ|に)?"+Notice+@"を?(?:止めて|止める|とめて|オフにして|休む|休もう)|(?:"+Night+@"の?)?おやすみ(?:モード)?"+Enable),
            new Rule("finish",@"(?:aiの?)?(?:"+Task+@"(?:が|の)?)?(?:終わったら|おわったら|終わるとき|完了したら|できたら|終わったときに?)"+Ask+
                @"|(?:"+Task+@"の?)?(?:完了|かんりょう|終了)(?:の)?"+Notice+Enable),
            new Rule("low",@"(?:aiの?)?"+Left+@"(?:が|は)?(?:少なくなったら|すくなくなったら|あと少しになったら|15(?:%|パーセント)(?:以下)?(?:になったら|で))"+Ask+
                @"|"+Left+@"が?15%で通知する"+
                @"|"+Left+@"(?:が少ないとき|が少ない時|不足|低下|が15%以下のとき)の?"+Notice+Enable),
            new Rule("pin",@"(?:"+Mini+@"(?:を|は)?)?(?:いつも|常に)?(?:一番|いちばん|最)?(?:手前|てまえ|前面)に(?:表示して|出して|固定して|して|する|したい|置いて)|"+Mini+@"を?(?:(?:常に|いつも)上に(?:表示|出す|表示して)|前に(?:出す|出して))"),
            new Rule("hide",@"(?:(?:作業|画面|会話|メンバー)の?)?(?:内容|ないよう|名前|なまえ|作業名|個人情報|情報|名前や内容)(?:を|は)?(?:隠す|隠して|かくす|かくして|隠したい|かくしたい|非表示にして)"),
            new Rule("active",@"(?:今|いま)?(?:作業中|さぎょうちゅう|実行中|進行中|動いている|動いてる|うごいている|うごいてる|やっている|やってる)(?:の)?(?:"+Task+@"|もの|物)?(?:だけ|のみ)(?:"+Show+@"|にして|に絞って)?"),
            new Rule("reset",@"(?:一覧の)?(?:絞り込み|しぼりこみ|検索条件|フィルター?)(?:を)?(?:解除して|解除|リセットして|リセット|消して|外して)|(?:すべて|全部|ぜんぶ)(?:の)?(?:"+Task+@")?"+Show),
            new Rule("refresh",@"(?:今すぐ|いますぐ)?(?:(?:一覧|情報|画面|データ|"+Left+@")を?)?(?:(?:最新に)?(?:更新|こうしん|再読み込み|再確認)(?:して|する|したい)?|最新にして)"),
            new Rule("alert",@"(?:要確認|異常|エラー|気になる|フリーズした|止まった|止まっている|止まってる|とまってる)(?:の|がある)?(?:"+Task+@")?(?:だけ)?(?:"+Show+@"|の確認)?"),
            new Rule("mini",Mini+@"(?:"+Show+@"|にして|にしたい)?|(?:(?:画面|アプリ)を)?(?:小さく|ちいさく)(?:表示して|して|したい|表示する)"),
            Link("link-claude",@"claude(?:code)?|クロード(?:コード)?"),
            Link("link-grok",@"grok|グロック|グローク|グロク"),
            Link("link-kimi",@"kimi(?:code)?|キミ|キミー"),
            Link("link-antigravity",@"(?:google)?antigravity|アンチグラビティー?|アンティグラビティー?"),
            Link("link-sakana",@"sakana(?:ai)?|サカナ(?:ai)?|魚ai"),
            Link("link-muse",@"(?:meta)?muse|ミューズ"),
            new Rule("link-muse",@"(?:(?:meta)?muse|ミューズ)(?:の)?(?:公式ログイン|(?:を閉じても|の設定画面を開かずに)?(?:残量とリセット日時|残量|リセット日時)を?自動(?:で)?(?:取得|更新|確認))(?:して|する|したい)?"),
            new Rule("forecast",@"(?:(?:meta)?muse|ミューズ)の?(?:"+Left+@"(?:とリセット(?:日時|時刻|日)?)?|リセット(?:日時|時刻|日)?)(?:"+Show+"|"+Ask+@")?"),
            Link("connect",@"(?:(?:microsoft|マイクロソフト)?365|microsoft)?(?:copilot|コパイロット)|(?:google)?(?:gemini|ジェミニ)|ai|codex|コーデックス|使っているai|使いたいai"),
            new Rule("connect",@"つないで|つなぎたい|接続|連携|ログイン|最初にaiをつなぐ|(?:まず|最初に)?(?:何|なに)から(?:始める|はじめる|始めたらいい|はじめたらいい)|初期設定|はじめの設定|aiを使いたい"),
            new Rule("forecast",@"(?:(?:ai|codex|claude(?:code)?|クロード|grok|kimi|antigravity|sakana(?:ai)?)の)?"+Left+@"(?:"+Show+"|"+Ask+@"|の予測|はどれくらい|はどのくらい)?|あと(?:何時間|どれくらい|どのくらい|どれだけ|どのぐらい|どれぐらい)(?:使える|つかえる)(?:か見る|の|か|か教えて)?"),
            new Rule("invite",@"(?:(?:友達|友だち|ともだち|仲間|メンバー|友だちや仲間)(?:を|に)?)?(?:招待|しょうたい)(?:メール|リンク)?(?:する|して|したい|の確認|の準備|の準備をして)?|メンバーを追加(?:したい|して)?"),
            new Rule("search",@"(?:(?:前|以前|昔|まえ|昨日|過去)の)?(?:会話|かいわ|チャット|指示|プロンプト|会話履歴)(?:"+Show+@"|を?検索して|を?検索|を?見つける)?|横断検索"),
            new Rule("new",@"(?:aiに)?(?:新しい)?(?:"+Task+@"を?)?(?:頼む|たのむ|頼みたい|たのみたい|お願いしたい|依頼したい)|新しい依頼|新規タスク"),
            new Rule("files",@"(?:aiが)?(?:作った|つくった)?(?:ファイル|資料|成果物|文書|画像)(?:"+Show+@"|はどこ|を?見つける)?"),
            new Rule("results",@"(?:ai(?:から)?の|届いた|とどいた)?(?:回答|返事|へんじ|結果|答え|こたえ)(?:"+Show+@"|を?読む|を?読みたい|はどこ)?"),
            new Rule("money",@"(?:aiの|今月の)?(?:料金|りょうきん|お金|費用|利用料|支払い|請求額|プラン|契約|料金とプラン|料金や契約)(?:"+Show+@"|はいくら|を知りたい)?|いくらかかった"),
            new Rule("monthly",@"(?:月ごと|毎月|月別)(?:の|に)?(?:利用|使用量|利用状況|会話数|記録)?(?:を?(?:比べる|比べたい|比べて)|"+Show+@")?"),
            new Rule("receipt",@"(?:領収書|りょうしゅうしょ)(?:を)?(?:取り込む|取り込んで|取り込みたい|集める|集めたい|の設定)?"),
            new Rule("history",@"共有(?:した|の)?(?:内容|記録|履歴|ファイル)(?:"+Show+@")?"),
            new Rule("team",@"(?:メンバー|みんな|チーム|仲間)(?:の)?(?:使い方|利用状況|使用量|様子|ようす|残量)?(?:"+Show+@"|を比べて)?"),
            new Rule("edit",@"(?:他の|ほかの|別の|新しい)aiを?追加(?:して|する|したい)?|aiを編集|残量を手入力"),
            new Rule("notice",Notice+@"(?:と表示|の設定|設定|の時間|の時間を決める|の時間を変えたい|を設定したい|を設定して)?"),
            new Rule("how",@"引き継ぎ|引き継ぎ・整理の方法|(?:作業を)?(?:引き継ぐ|引き継ぎたい|引き継ぐ方法|整理する方法|整理したい)|メモの書き方"),
            new Rule("tray",@"(?:画面を)?(?:タスクバー|トレイ|通知領域)(?:に|へ)?(?:しまう|しまって|しまいたい|入れて|常駐させて|隠して)|画面をしまう|常駐(?:して|したい)?"),
            new Rule("manual",@"(?:詳しい|くわしい)?(?:説明|説明書|使い方|つかいかた|マニュアル|ヘルプ)(?:"+Show+@"|を読む|を読みたい|を教えて)?"),
            new Rule("feedback",@"(?:感想|かんそう|使用感|フィードバック)(?:を)?(?:送る|送りたい|を書く|を書きたい)?")
        };

        internal static string Resolve(string text){
            if(String.IsNullOrWhiteSpace(text) || text.Length>120)return "";
            try{
                string value=Kana(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
                    .Replace(" ","").Replace("\t","").TrimEnd('。','!','?','.');
                foreach(var suffix in new[]{"ください","下さい","お願いします","おねがいします","ですか","です"})
                    if(value.EndsWith(suffix,StringComparison.Ordinal)){
                        value=value.Substring(0,value.Length-suffix.Length);break;
                    }
                string suggestion="";
                foreach(var rule in Rules){
                    if(!rule.Match.IsMatch(value))continue;
                    if(suggestion!="" && suggestion!=rule.Id)return "";
                    suggestion=rule.Id;
                }
                return suggestion;
            }catch(ArgumentException){return "";}
            catch(RegexMatchTimeoutException){return "";}
        }
    }
}
