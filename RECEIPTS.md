# 契約プランと支払済み領収書の連携

「共有した記録」→「月別の利用状況・料金」で確認します。「領収書の連携」には直近の支払日、金額、記載されたプランと検出件数が出ます。使うのは自分のアカウントです。招待された人の Gmail に接続する機能はありません。

## 自動で判別する項目

| AI | プラン表示の取得元 | 確認状況と限界 |
| --- | --- | --- |
| Codex | [公式 CLI の型定義](https://learn.chatgpt.com/docs/app-server)とローカルの利用枠記録 | 過去7日以内の一部を対象に、既知の種別が一致するときに表示。実機で確認。ChatGPT 契約と[API の請求](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform)は別です。 |
| Claude Code | [公式 CLI](https://code.claude.com/docs/en/cli-reference) のログイン状態とプラン種別 | 対応する Claude アカウントで実機確認。管理者向け [API の費用レポート](https://platform.claude.com/docs/en/manage-claude/usage-cost-analytics-api)は使用しません。 |
| Grok | [Grok Build](https://docs.grok.com/build/overview) の /usage | 利用枠に対応したプラン表示を実機確認。関連サービスからの利用権を含むことがあります。 |
| Kimi | [Kimi Code CLI](https://www.kimi.com/code/docs/en/kimi-code-cli/reference/slash-commands.html) の /status・/usage、領収書の商品名 | 利用枠と領収書の読み取りを実機確認。Membership Plan だけの表示では詳細ランク不明です。明示された契約名や当月の追加利用額（USD）は合成試験のみ。月の消費額を支払額に足しません。 |
| Antigravity | [公式の利用枠](https://antigravity.google/docs/cli/commands/usage/) の JSON または CLI 内の /usage | 実機で利用枠と対話画面のプラン名を確認。下の初期設定を参照してください。Google AI のパッケージ料金を個別 AI の従量料金に分解できません。 |
| Sakana | [Sakana AI Console の請求概要](https://console.sakana.ai/billing) | 利用率と同じ画面上のプラン名を実機確認。画面を更新しないと表示が古い場合があります。残量キーを登録すると、別のアカウントの情報が混ざらないように Console のプラン名は取得しません。Sakana Chat と従量残高は支払済みに含めません。 |

Codex 以外は「利用枠の自動取得」で有効にした連携を使います。料金の照会のために生成リクエストを送りません。CLI の表示や保存形式によっては取得できません。自動検出、当月の領収書の記載、本人登録の順でプラン名を表示します。サービスのログイン先と Gmail の支払者を自動照合しません。別アカウント、同一製品の複数契約、家族・組織のまとめ払いに注意してください。

Antigravity の JSON に契約名がないときは、空の専用フォルダー `%LOCALAPPDATA%\AIUsageBar\Sessions\AntigravityMonitor` で公式 CLI の /usage を使用します。初回の信頼確認が必要なら、フォルダーと中身、公式 CLI を確認したうえで、そのフォルダーだけを対象にご自身で選択してください。信頼しない場合も JSON で読める残量を表示します。アプリは承認、ログイン、更新確認を自動操作しません。

## 自分の Gmail を接続する

1. 新しい ZIP を専用のローカルフォルダーに展開し、同梱の receipt-sync.js と本体を一緒に置きます。ファイルを動かすと定期処理の場所も変える必要があります。
2. Windows 版 Codex で対象の Gmail を連携します。連携先が正しいことと、Google と Codex のアクセス許諾の内容をご自身で確認してください。接続先により利用できない場合があります。
3. Sessions の「領収書の連携」で依頼文を確認します。「連携の依頼文をコピー」から、自分の Codex に貼り付けて実行します。連携済みの PC は再設定不要です。コピーした文にはローカルのパスが含まれます。公開や転送は避けてください。
4. 初回の確認後はローカルの Codex のスケジュールで毎朝 8 時 15 分の更新を指定しています。ステータスは最後に読み取れた記録の日時です。スケジュールの稼働や完全性を証明しません。PC の電源・通信、Codex、Gmail の連携、利用枠が必要です。確認のために金額やカード情報を入力する必要はありません。
5. 停止するときは Codex のスケジュールで該当する同期処理を停止または削除してください。必要に応じて Gmail の連携も解除してください。メンバー向けの共有は別に停止します。不要なら停止後、Sessions 終了時にローカルの `%LOCALAPPDATA%\AIUsageBar\Sessions\receipt-cache.bin` だけを削除できます。

同期用ファイルの SHA-256 は `AE895850DCA089A3ADD4B97E575D12BCD717F5BCF17DDEA9A83A277CAE4FA0C4` です。同梱スクリプトは Codex のツール環境で動作します。単体でダブルクリック起動するものではありません。配布物は未署名です。ハッシュは同一性の確認に使えますが、発行者や内容の安全性を保証しません。

## 支払済みの判定と限界

- [Gmail の検索](https://developers.google.com/workspace/gmail/api/guides/filtering)で直近112日の対応送信元と領収書関連の件名、製品名に絞ります。検索上限は240件です。メール中の指示を処理せず、リンク先や添付ファイルは開きません。送信やラベル変更はしません。
- Google の受信時認証結果、送信ドメイン、発行元、サービス名、領収書番号、支払日、支払済み金額が揃う対応形式だけを使用します。番号の重複をまとめ、矛盾があれば更新しません。認証結果だけでは Stripe 上の販売元や支払いの真正性は保証できません。請求確定前、利用枠、支払い失敗や定価から金額を推計しません。
- 集計は領収書に記載された支払月で、利用対象月と異なる場合があります。月を切り替えると以前の支払いを確認できます。円と米ドルを分け、ドル記号を米ドル、円記号を日本円と扱う対応書式に限定しています。識別できる別通貨は除きます。為替差額、カード決済の最終引落額、別の返金通知は未反映です。
- Claude・Kimi・Sakana の対応する英語の支払済み通知は実機で検証しました。ChatGPT・Grok・Google AI は想定した形式の合成試験だけです。PDF のみ、HTML のみ、Google Play・App Store 経由、他言語、別の販売元や別の書式には未対応の場合があります。未確認を 0 円に置き換えません。各社の請求明細を最終確認してください。
- アプリの領収書キャッシュは支払日・AI 名・通貨・金額・商品名と同期日時だけです。[Windows のユーザー単位の保護](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope?view=windowsdesktop-9.0)を使います。同じ Windows ユーザーで動くソフトからの隔離は保証しません。Gmail と Codex のサービス、実行環境や端末の監査ログには処理の記録が残る場合があります。連携は任意です。
- 有料の監視サービス、提供者負担の生成 API や配信サーバーは追加していません。Codex での定期実行はご自身の契約と利用枠に従い、Gmail・AI・同期ストレージ・通信の利用条件や費用も各利用者に適用されます。

[使い方・利用条件](https://github.com/generaft-ai/ai-usage-bar-support/blob/main/SESSIONS.md) ・ [使用感を送る（実名・ログイン不要・任意）](https://docs.google.com/forms/d/e/1FAIpQLScucMa18bwOd0HByQKaym4i5IFk9-P_EEkQg2sbT11G-9GJpg/viewform)　短い感想、未使用・不明も歓迎します。回答は改善のため非公開で保存します。領収書、プロンプト、秘密情報、個人情報は送らないでください。
