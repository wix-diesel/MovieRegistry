# 初版の導入と復旧リハーサル

対象は #128 のステージング切替。実際の本番反映は別工程で行う。運営承認、本文と日時の確定、事前告知、負荷試験、結合テストおよび以下の実測記録を本番切替の判断に使う。

## 準備と先行配備

1. ステージング専用の UserManager・Collector・Register・Web、SQL Server、Firebase、重要なお知らせ配信先を確認する。既存登録者、新規の招待、移行招待、旧承認、未消費の招待・申請、未対応の登録者、対話中のインポートを検証用アカウントで再現できるよう準備する。
2. 対応版と復旧用の対応版のイメージ digest、DB マイグレーション、現在の各アクティブ revision とトラフィック配分を記録する。DB のバックアップを作り、別 DB への復元を試す。[DB の保守工程](UserManagerACAOperations.md) で文書用のマイグレーションを適用し、[新版登録手順](UserManagerDocumentRegistration.md) に従って非公開の Markdown 配信先を設定する。
3. 新しい revision を先に配備する。UserManager と Collector の `Documents__EnforcementEnabled`、Web の `MOVIE_REGISTRY_DOCUMENT_CHECKS_ENABLED` は切替までは無効。Register の人間向け最新権限照会は UserManager の判定に従うため、対応 revision と内部疎通を確認する。
4. 旧 revision、直接到達できる revision のラベル URL、旧 Web の配信先、管理・保守経路を台帳に載せる。通常トラフィックと権限照会のベースラインを測る。招待受諾は新コード側で初版を必要とするため、初版が施行されるまでメンテナンス経路に置く。

## 事前告知と切替

1. [承認済み原稿](FirstLogin-ManuscriptReview.md) を使い、両初版を同じ施行日時で登録する。公開日時に版指定リンクと施行日時を [事前告知](FirstLogin-Publication.md) する。先行配備した文書閲覧経路で両全文が参照でき、施行前の確認が拒否されることを確認する。
2. 施行前の保守枠に入り、ユーザー作成経路（招待受付、旧承認、管理・移行ジョブ）と通常の書込みを入口で停止する。実行中のインポートやキューを処理境界まで排出・停止し、旧 Web からの直接 API 呼出しを含めて書込みが終了したことを確認する。文書閲覧とログアウトの経路は維持する。
3. DB 接続先を確認し、停止中に `SELECT COUNT(*) FROM dbo.Users;` と `SELECT COUNT(*) FROM dbo.DocumentActions;` の集計を記録する。 `Users` の既存内部 ID を対象とし、招待・申請だけの利用者は `UserInvitations` にあるため含まれない。利用停止中や移行前の既存ユーザーも、既に `Users` 行があれば対象になる。
4. 施行前に UserManager の対応イメージから次のコマンドを1回実行する。保守 DB 接続は `ConnectionStrings__DefaultConnection` で渡し、値の出力を避ける。

   ```sh
   dotnet UserManager.API.dll initialize-document-exemptions "$EXPECTED_USERS"
   ```

   `EXPECTED_USERS` には停止後に照合した件数を使用する。終了コード 0 と基準 UTC 時刻を記録し、以下の集計と操作履歴が増えていないことを確認する。タイムアウトや接続断の場合は同じ件数で再実行し、初回確定済みかを照合する。中断して未確定なら、書込み停止中に当初の件数を再確認する。

   ```sql
   SELECT CapturedAt, UserCount, TermsCount, PrivacyCount
   FROM dbo.InitialDocumentExemptionRuns;
   SELECT Kind, Version, COUNT(*) AS Exemptions
   FROM dbo.InitialDocumentExemptions GROUP BY Kind, Version;
   SELECT COUNT(*) AS DocumentActions FROM dbo.DocumentActions;
   ```

   一方の初版が存在しない・取消済み・施行済み、件数不一致、実行記録のない免除がある場合は作業を中断する。空 DB でも件数ゼロの実行記録が残る。
5. 旧 API revision のトラフィックをすべて外し、ラベル・直接 URL・内部呼出しからも到達できないことを確認する。施行日時を DB UTC 時刻で確認し、書込み停止中に UserManager、Collector、Web の判定を有効にした対応 revision に揃える。Register が対応 UserManager の `check` を参照していることを確認する。
6. 検証アカウントだけで疎通する。旧クライアント相当の API 直接呼出しでは必須文書が未対応なら通常閲覧、共有更新、単件・bulk 更新、インポートが拒否される。既存の免除対象者は初版に対応済みとして利用できる。招待から登録した利用者の履歴には同意・確認が1件ずつ入り、免除行がない。文書閲覧・ログアウト・対応送信と再開を確認してから書込みとワーカーを再開する。

## 障害復旧

- DB 照合不能、移行の件数不一致、旧 revision の到達、想定外の許可があれば書込み停止を続ける。施行後の判定不能は 503 で止め、判定フラグを有効にしたまま対応版の revision に戻す。判定を持たない旧 revision にはトラフィックを戻さない。
- SQL Server 内の既存本文、版情報、操作履歴、免除、実行記録と、配信用の版別 Markdown を保持する。DB 障害では確定済みの履歴を含む時点へ別 DB に復元し、整合を検証する。書込み再開前に、対象件数と対応済み・未対応の両方の応答を確認する。
- Markdown の取得障害では対象版の Blob と読み取り経路を復旧する。お知らせの配信障害ではお知らせの配信経路を復旧する。文書や施行日時自体の誤りは [取消・訂正手順](FirstLogin-Publication.md#取消と訂正) に従う。
- 再開後は、同じアカウントから拒否→確認→手動再送の順序を再確認する。旧 revision への到達結果、件数、応答の集計、停止・復旧・再開の UTC 時刻、残課題を [検証記録](FirstLogin-Verification.md) の形式で残す。
