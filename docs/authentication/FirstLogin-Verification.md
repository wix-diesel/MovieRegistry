# 文書対応の検証記録

## ステージングでの負荷測定

1. 専用のテストデータとトークンを使い、他のトラフィックと区別できる時間帯に測る。導入前後で同じイメージ digest、データ量、レプリカ数、試行数・同時数・ウォームアップに揃え、判定フラグだけを切り替える。
2. Collector のステージング用 HTTPS オリジンを `DOCUMENT_PROBE_ORIGIN`、テスト利用者の ID トークンを `DOCUMENT_PROBE_TOKEN` に渡し、次の順で計測する。各コマンドは一覧と検索を同じ条件で送信し、HTTP 状態の件数、期待値との不一致、p50/p95/p99 を出力する。

   ```sh
   node docs/authentication/scripts/probe-document-checks.mjs baseline 100 4
   node docs/authentication/scripts/probe-document-checks.mjs enforced 100 4
   node docs/authentication/scripts/probe-document-checks.mjs required 10 2
   node docs/authentication/scripts/probe-document-checks.mjs outage 10 2
   node docs/authentication/scripts/probe-document-checks.mjs recovered 100 4
   ```

   `baseline` は無効時、`enforced` は対処済み、`required` は未対応、`outage` は UserManager の照会先停止中、`recovered` は復旧後の対処済み利用者で実施する。停止中と復旧後には、直接の個人・共有書込みと Register の新規インポートも確認する。文書操作には旧版を送って 409、招待登録はステージングの失敗ケースで拒否を確認する。
3. 各区間の UserManager の `http.server.request.duration` をルート `/internal/v1/authorization/check-documents` で集計し、HTTP リクエスト数と比較する。通常の一覧・検索の照会は無効時0回、有効時1回／要求を期待する。p95 の差と 403・503 の率を記録し、承認済みのレイテンシ予算内かを確認する。

## 監視

| 対象 | 集計 |
| --- | --- |
| 判定遅延・結果 | OTLP の `movieregistry.documents.authorization.duration`。判定件数、p95/p99、`outcome`（Allowed、ActionRequired、Unavailable）を集計。 |
| 通常 API の 403・503 | Collector・Register・UserManager の HTTP ルートと状態コードで集計する。停止中は Collector の `documents_unavailable` を確認する。判定先に届かない障害も呼出し側の状態コードに現れる。 |
| 旧版送信・登録失敗 | `movieregistry.documents.submission.failures` の `operation`（invitation、reconfirmation）と `outcome`（stale、rejected、unavailable）。認証段階やモデルバインドで終了する要求はルート別 HTTP 状態で把握する。 |

計測するルート、件数、時間、固定の結果区分だけを記録する。トークン、メール、UID、本文、招待や利用者データ、個別の検索語を記録しない。ステージングのエクスポーターでもヘッダー、クエリ、リクエスト／レスポンス本文の収集設定を確認する。

## 記録欄

| 対象 | ローカルの根拠 | 実ステージングで記録する項目 |
| --- | --- | --- |
| #121 初版免除 | SQL Server での並行実行、履歴保存失敗のロールバック、コマンド再実行 | 対象・両文書の免除数、履歴差分、基準時刻 |
| #124 事前告知・訂正 | SQL Server と HTTP で施行前の送信拒否、取消済みの版の閲覧、版の判定を検証。Playwright で重要なお知らせの既読・配信失敗を再現 | お知らせ既読／未読／配信不可での拒否・復帰、実際の訂正表示 |
| #125 負荷と障害 | Collector の一覧・検索で照会数を比較し、照会先への接続障害と復旧を検証 | 期間、測定設定、導入前後の件数と分位、負荷予算、障害と復旧の時刻 |
| #126 初回登録 | SQL Server と HTTP で新規・移行・旧承認の名前と履歴数を照合。Playwright でスマホと PC の登録・文書閲覧・復帰を検証 | 実ブラウザー、実ステージングの認証で3経路を照合 |
| #127 改定と復帰 | SQL Server で単独・同時・通知のみ・最新通知版がある場合の必要操作を検証。Collector で直接更新の拒否、Playwright で別コンテキストからの確認と下書き維持を検証 | 2端末での時刻またぎ、状態コード、下書きの維持と手動再送 |
| #128 切替 | ローカル SQL Server にスキーマを適用し、CLI で両初版導入・免除・再実行を検証 | 対応 digest、旧 revision 除外、書込み停止・再開、旧クライアント直接呼出し、復旧時刻 |

実ステージングの結果欄は未実施。正式原稿の承認と、上記のステージング記録が本番切替の残項目。

## ローカル計測結果

2026年12月23日、Collector の TestServer と照会先を模擬した HTTP ハンドラーで、一覧と検索を各条件40件ずつ直列に計測した。単位はミリ秒。照会先の接続エラーでは 503 `documents_unavailable`、未対応では 403 `document_action_required` を確認し、復旧後は同じトークンで 200 になった。

| 操作 | 文書判定 | 照会回数 | p50 | p95 | p99 |
| --- | --- | ---: | ---: | ---: | ---: |
| 一覧 | 無効 | 0 | 4.8 | 15.6 | 73.1 |
| 一覧 | 有効 | 40 | 5.4 | 12.3 | 23.8 |
| 検索 | 無効 | 0 | 4.2 | 7.9 | 10.8 |
| 検索 | 有効 | 40 | 3.8 | 8.0 | 8.4 |

照会回数はいずれも期待どおり。時刻の分位にはテスト環境の揺れが含まれる。ネットワーク、Firebase、実 DB の待ち時間と、同時実行時の性能はステージングで測定する。
