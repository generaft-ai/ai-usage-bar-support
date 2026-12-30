# AI Usage Bar Sessions の月別集計と参考資料

**2026年12月29日 beta.6 での変更**　プランの自動検出と、Gmail で確認できた支払済み領収書の別集計、許諾した項目の継続共有を追加しました。[取得元・条件・制約](RECEIPTS.md)をご覧ください。以下は beta.5 の設計調査時点の記録です。

2026年12月28日確認。チームで利用状況を把握するとき、会話の本文まで共有せずに済むことと、実際の請求額と見積もりを混同しないことを優先しました。

## 集計と共有の考え方

- **利用状況**　月ごとにメンバー別・AI 別のセッション件数を表示します。件数の集計に本文は必要ありません。送信文は別の画面で、本人が選んで共有を許可した分だけ扱います。
- **契約と費用**　プランは任意で入力し、端末内で管理できます。相手の情報は、相手が明示的に共有した範囲に限ります。月額固定費と変動費を分け、変動費の申告額と見積額を区別します。利用枠の残り％やセッション件数から請求額を逆算しません。
- **予算**　円と米ドルは別々に集計します。予算は目安の表示に使います。サービスの利用停止や支払い制限は行いません。

## GitHub で確認した設計の参考例

2026年12月28日 22時58分ごろ（日本時間）に GitHub の公開情報で、本家リポジトリであること、フォークでないこと、スター数が 1,000 以上であることを確認しました。表の件数は同日23時09分の再確認時点です。先にセキュリティ方針、公開勧告と修正版、リリースと署名情報を確認し、その後に公式の機能説明を比較しました。

| 参考例 | 公開勧告と修正版の例 | リリースの確認範囲 |
| --- | --- | --- |
| [Langfuse](https://github.com/langfuse/langfuse)（39,144 スター）・[方針](https://github.com/langfuse/langfuse/security/policy)・[公開勧告 4 件](https://github.com/langfuse/langfuse/security/advisories) | [メンバー・招待一覧の閲覧範囲](https://github.com/langfuse/langfuse/security/advisories/GHSA-94hf-6gqq-pj69)は 3.124.1 と 2.95.11、[モデル接続の権限制御](https://github.com/langfuse/langfuse/security/advisories/GHSA-2524-j966-gfgh)は 3.167.0 で修正と記載。 | 12月27日公開の [v4.106.0](https://github.com/langfuse/langfuse/releases/tag/v4.106.0) は、タグと対象コミットの署名を GitHub で確認できませんでした。 |
| [Opik](https://github.com/comet-ml/opik)（23,739 スター）・[方針](https://github.com/comet-ml/opik/security/policy)・[公開勧告 5 件](https://github.com/comet-ml/opik/security/advisories) | [ワークスペースの利用枠管理](https://github.com/comet-ml/opik/security/advisories/GHSA-c6rh-xvfm-649p)は 2.2.144、[データセットの閲覧権限](https://github.com/comet-ml/opik/security/advisories/GHSA-4q9p-679h-2hwg)は 2.2.147 で修正と記載。 | 12月28日公開の [2.5.18](https://github.com/comet-ml/opik/releases/tag/2.5.18) は軽量タグで、対象コミットの署名を GitHub が検証済みです。 |

Langfuse の [利用者別集計](https://langfuse.com/docs/observability/features/users)、[報告額と推計額の区別](https://langfuse.com/docs/observability/features/token-and-cost-tracking)、[送信前の機密情報の除去](https://langfuse.com/docs/observability/features/masking)を参考にしました。Opik では[会話単位の整理](https://www.comet.com/docs/opik/tracing/overview)と[契約単価に基づく見積もり](https://www.comet.com/docs/opik/tracing/advanced/cost-center)を確認しました。[表示時の匿名化](https://www.comet.com/docs/opik/production/pii-redaction/data-anonymization)では元の情報が保存されるため、共有前に対象を絞ることが重要です。

両リリースとも GitHub の変更不可設定は無効でした。公開勧告数は各リポジトリで確認できた件数です。スター数や署名だけで安全性は判断できません。今回は両製品のソースコードを読んだり実行したりせず、バイナリの出所や修正の有効性を独自には検証していません。製品の導入や接続は不要です。

## 商用サービスとの違い

| 公式資料 | 比較した点 |
| --- | --- |
| [ChatGPT Workspace Analytics](https://help.openai.com/en/articles/10875114-workspace-analytics-for-chatgpt-enterprise-and-edu) | Enterprise・Edu のワークスペースで個々の会話本文を公開せずに利用傾向を確認できます。Sessions の集計対象は各端末と共有された記録の範囲です。 |
| [Claude Team・Enterprise の利用分析](https://support.claude.com/en/articles/12883420-view-usage-analytics-for-team-and-enterprise-plans) | 組織のプランや管理権限に応じて閲覧できる情報が変わります。Sessions にメンバーを登録しても、相手の契約や履歴を取得する権限は付与されません。 |
| [Datadog の LLM 費用見積もり](https://docs.datadoghq.com/llm_observability/investigate/cost/) | リクエストのトークン数とモデル単価から費用を推計できます。Sessions は利用者が入力した金額を扱い、実際の請求額は各サービスの請求明細で確認します。 |


## Codex CLI の確認

[公式の App Server 資料](https://learn.chatgpt.com/docs/app-server)にある型定義の出力機能を使い、手元の CLI 0.180.0-alpha.5.1 の PlanType を照合しました。利用枠のローカル記録から特定できる既知のプラン名・種別のみを表示します。プラン種別から金額や特典は推定しません。

## 費用と運用

この集計では外部の分析基盤、課金 API、追加ストレージ契約を使用しません。配布は既存の公開リポジトリの [GitHub Releases](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases) を利用します。確認時点の上限はリリースあたり 1,000 ファイル、各 2 GiB 未満で、今回追加するのは 1 MiB 未満の ZIP 1 件です。署名や有料サービスは追加していません。AI、通信、同期、メール等は各自の既存の契約条件に従います。使用感の受付は既存の共通フォームを継続使用します。
