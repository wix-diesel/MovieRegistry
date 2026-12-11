# 認証切替・復元手順

この文書の切替設定はリハーサル時点の記録。切替後の設定と旧権限の扱いは [撤去手順](PostCutoverCleanup.md) を参照する。

対象は #600。[採用設計 D2](AdoptedDesign-20261115.md#d2-切替手順将来実施する工程) と 親 Issue の本番切替条件 に従う。リハーサルの結果と未解消項目は [検証レポート](CutoverVerification.md) に記録する。

## 実行環境と切替判断

- 運用責任者、DB／ストレージ担当者、認証担当者、復旧判断者を割り当てる。対象の SHA・イメージ digest・構成版、作業枠、許容停止時間とデータ損失の上限、公開再開の承認者を作業前に記録する。
- ステージングは復元した三つの DB、分離した Blob／画像領域・インポートペイロード領域、専用 Firebase プロジェクトと Entra 登録を使う。既存データの照合を行う端末と環境を制限し、実ユーザーの通知や本番ストレージへの書き込みを止める。OAuth・故障試験には専用のテストアカウントを使う。復元した既存 identity と保留同期は棚卸しし、検証用 UID に対応しない行をジョブの対象に含めない。既存行を含む DB と独立した検証用コピーを使い、実 UID 宛ての更新を防ぐ。
- 現行の Firebase 経路は `Development` / `Testing` に制限されている。隔離した受入環境では `Testing` を選び、[ローカル構成例](LocalDockerFirebase.md) を基に、実 OAuth 用には [同一オリジンの HTTPS proxy](FirebaseOAuthHelper.md) を設定する。テスト用の署名・認証バイパス・Emulator は実プロバイダーの受入環境から外す。
- 本番開始には [検証レポートの全条件](CutoverVerification.md#本番切替判定) の合格と、`Production` のまま明示切替できる承認済みの成果物が必要。現行の起動ガードが残る間は開始不可。環境名を `Testing` に変更して本番を稼働させる手順は禁止する。

## 1. 保守停止・バックアップ・復元

1. 現行の ingress と直接アクセス経路を棚卸しする。UI のログイン開始・callback、人間の API、インポート受付、CLI／内部 caller の書き込みを閉じる。ルーティング側でメンテナンス応答を返し、旧・新 revision の直接 URL からも到達できないことを別クライアントで確認する。
2. 処理中のインポートを監視して排出する。排出できない場合は Register を停止し、タスク状態・lease・完了済み書き込み・ペイロードの所在を控える。Claims Job の定期起動と進行中の実行、他の全 writer・管理操作を停止する。インポートや同期処理を再開するまで、起動時の処理も動かないようにする。
3. 書き込み停止時点 `T0` を UTC で記録する。UserManager・Collector・Register の各 DB の復元点、画像・プロフィールサムネイル・インポートペイロードのバックアップ、デプロイ設定・ルート・revision・Secret の参照版を一組で保全する。保護された台帳に保管先、取得時刻、バックアップの整合性検査結果を記録する。
4. 別名 DB と別の保存領域へ実際に復元する。SQL Server ではバックアップを検証してからデータ／ログのファイル名を分けて復元し、DB 整合性と `dbo.__EFMigrationsHistory` を確認する。Azure SQL では使用中の SKU に対応したポイントインタイム復元を使う。Blob／ファイルは元キーを維持してコピーし、欠落・余分なキー・サイズ／内容 digest の差分を検査する。復元先への接続、画像の取得とタスク参照まで確認し、実測した停止・復元時間を記録する。

隔離 SQL Server での再現例。まず対象インスタンスと未使用の復元先名を確認する。三 DB それぞれで同じ操作を行い、バックアップ先と復元先ファイル名を分ける。`FILELISTONLY` で判明した論理ファイル全件の `MOVE` を指定する。

```sql
BACKUP DATABASE [FixtureSource] TO DISK = N'<新しいバックアップパス>'
    WITH COPY_ONLY, CHECKSUM;
RESTORE VERIFYONLY FROM DISK = N'<新しいバックアップパス>' WITH CHECKSUM;
RESTORE FILELISTONLY FROM DISK = N'<新しいバックアップパス>';
RESTORE DATABASE [FixtureRestored] FROM DISK = N'<新しいバックアップパス>'
    WITH CHECKSUM,
         MOVE N'<データ論理名>' TO N'<別のデータファイルパス>',
         MOVE N'<ログ論理名>' TO N'<別のログファイルパス>';
DBCC CHECKDB ([FixtureRestored]) WITH NO_INFOMSGS;
```

## 2. スキーマと対応表の投入

1. 復元先で実際の migration 履歴を始点として、三つの DB の適用予定 SQL を対象 SHA から生成・レビューする。[UserManager の明示適用手順](UserManagerACAOperations.md#migrationの明示工程) に従い、`AddIdentityMaintenanceReceipts` までの全必要 migration、Collector の `AddLegacyUserDataOwners`、Register の `AddImportTaskRequester` と先行 migration の有無を照合する。アプリ起動時の migration は無効にし、保守工程で承認済みの SQL を適用する。
2. [移行 CLI](IdentityMigrationCli.md) の dry-run を実行する。内部 GUID、旧 OID、4 種の所有者、プロフィール画像参照を照合し、孤立・衝突・重複・未分類を解消する。承認済み fingerprint で `--apply` を実行し、別の dry-run で `CutoverReady=true`、`MissingMappings=0`、`Problems=[]` と前後の fingerprint・テーブル別件数・digest の一致を確認する。失敗・commit 結果不明時は保守停止を維持し、journal と DB を突き合わせる。
3. [Register の補完手順](RegisterImportTaskOwners.md) で、保護した照合済みのタスクだけを補完する。旧 GUID がサービス主体、旧メール等から生成された GUID、本人未確認のいずれかなら `Unknown` のまま管理者専用経路に隔離し、判断根拠と未解消件数を残す。待機中の旧タスクを人間タスクとして一括再投入しない。再依頼が必要なら現行権限を持つ本人が内容を照合してから新規受付する。
4. [データ照合表](CutoverVerification.md#データ照合) の各項目を比較する。既存キーや件数に説明のつかない差分があれば停止する。

## 3. 本人確認・UID 紐付け・Claims 配布

1. [保守 CLI](UserManagerIdentityMaintenance.md) の手順で対象の provider subject・UID と既存 GUID/OID を独立した本人確認経路で照合する。既存の Active Admin がいる場合は `bind-legacy-uid` を使う。Active または再開処理中の Admin がいない場合は `bootstrap-admin` で初期 Admin を作る。続いて、確認済みの既存ユーザーを `bind-legacy-uid` で紐付ける。未確認ユーザーは権限を付与せず保留する。
2. 保守 CLI は紐付けを DB に確定してから、そのユーザーの Claims 同期を試行する。各実行の監査受付、DB の UID・Role・Active・版、外部 read-back を突き合わせる。終了コード `2` や結果不明は公開待ちとし、同じ `OperationId` での再実行または [Claims 再同期](UserManagerClaimsSync.md#終了型ジョブ) で確認する。
3. 対象の UID で再認証し、新規 token の `app_user_id`、`role`、`claims_version` と DB の一致を確認する。最新権限照会、停止済み／未紐付け UID、期限切れ招待、権限付与前の token は次工程で確認する。詳細の UID、token、一時ファイルを公開証跡へ転記しない。

## 4. API・UI・M2M の切替と公開

保守停止を維持して、候補一式を閉じた検証経路に配置する。以下は隔離ステージングで使う明示設定。接続先・CORS・Firebase project・issuer・audience と caller は [設定契約](Configuration.md) を実環境の値と照合する。

| 対象 | 明示設定と検査 |
|---|---|
| UserManager | `FirebaseAdmin__Enabled=true`、`InternalAuthorization__Enabled=true`、`InvitationRegistration__Enabled=true`、`InvitationApproval__Enabled=true`。同じ project の最小権限 SA を read-only で注入。`Migrations__RunOnStartup=false` |
| Collector | `Authentication__Mode=Firebase`、`InternalCatalog__Enabled=true`。UserManager の最新権限照会と Register のタスク照会を別 resource／scope で設定。Register と CLI を別の allowlist に分類 |
| Register | `Authentication__Mode=Firebase`、`MovieRegisterApi__UseInternalCatalog=true`。Register 専用 caller で Collector と UserManager へ送信。`ImportTask.Verify` は Collector caller に限定。起動が処理再開を伴うため、検証用タスクと保全対象タスクを事前に区別 |
| UI | ビルド時 `UI_BUILD_MODE=firebase-staging`、`VITE_AUTH_MODE=Firebase`。実際の三 API の URL、同一オリジンの Firebase `authDomain` と固定 project の helper proxy を照合 |
| CLI／Claims Job | CLI は `MovieRegisterApi__UseInternalCatalog=true` と専用 CCF caller。Claims Job は [終了型ジョブの手順](UserManagerClaimsSync.md#終了型ジョブ) で同じ UserManager 構成と照合し、手動試行の結果を確認して定期実行を再開 |

1. UserManager の準備と最新権限確認、Collector の所有者解決と内部カタログ、Register の受付・タスク再開・実行時照会、UI の OAuth 復帰を順に検証する。公開経路切替前に Register／Collector の相互照会と CLI の実 CCF を通す。停止済み／未紐付け UID、期限切れ招待、権限付与前の token が、各操作で想定どおり拒否されることを確認する。
2. 対象ユーザーの 4 種のデータ・画像・旧タスクと、別ユーザーからの拒否を再確認する。現行構成の旧人間 Entra token で新しい公開 API を呼び 401 を確認する。実 OAuth・CCF、権限剥奪、同期 timeout、UserManager 停止、インポート再起動を [検証レポート](CutoverVerification.md) の順に演習する。
3. 全判定の承認後、UI／三 API／内部 caller を同じ変更枠で公開し、旧 revision からの書き込みを遮断したまま受付を再開する。403／503、同期未確定数、lease・タスク失敗、cold start、SQL・メモリ、画像の取得を監視する。監視期間と終了条件を作業票に残す。旧人間 Entra／Graph の撤去は監視期間後の #601 で扱う。

## 5. 障害時の maintenance と差分の保全

1. 誤った本人対応、重要操作の認可異常、旧 token の受理、欠落データ、結果不明の書き込みを検出したら公開を停止する。入口の maintenance を先に有効化し、ログイン・重要 API・直接経路・内部 caller の書き込みを閉じる。DB 破損や所有者誤解決が疑われる場合は閲覧と画像の入口も閉じる。Register・Claims Job を停止し、進行中処理と lease を確認する。
2. 現在時点 `T1` の DB・監査・対応表・画像・ペイロード・構成を別の復元点として保全する。`T0` から `T1` までの新規・更新・削除を記録する。4 種の個人データ、画像の参照／内容、タスクとそのカタログ書き込み、招待・UID 履歴、Role/Active・失効・版・保留同期を含める。削除や剥奪も差分として扱い、受付済みで結果が不明な操作は監査と DB／Blob を照合するまで再送を保留する。
3. まず現行 DB を保持したまま、修正済み構成・revision と最新権限で復帰できるか判断する。DB 復元が必要な場合は `T0` と `T1` を別々に復元し、同じスキーマ版にそろえて主キー・Blob キーで比較する。監査、タスク結果、保存物の版を突き合わせて追加・更新・削除の適用台帳を作る。依存順にレビュー済みの差分を適用し、DB ごとの commit とファイル適用の成功をキー単位で記録する。再試行前に適用台帳と現在値を照合し、すでに確定した変更を重複適用しない。既存の GUID・Blob キー、監査、失効済み UID、停止・降格状態を維持する。DB と外部 Claims を照合し、新旧 token を検査する。差分や二重実行を説明できない場合は maintenance を継続する。
4. 件数・所有者・digest・参照、剥奪の拒否、通常操作・重要操作、CCF、再開タスクを再確認し、担当者の承認後に公開・定期 Job を再開する。旧 Role への復元、無条件の Legacy 再開、down migration は復旧手順に含めない。
