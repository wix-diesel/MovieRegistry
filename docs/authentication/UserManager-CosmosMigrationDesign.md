# UserManager の Cosmos DB 移行設計

[設計 Issue #186](https://github.com/wix-diesel/MovieRegistry/issues/186) / [親 Issue #185](https://github.com/wix-diesel/MovieRegistry/issues/185)

UserManager の正本を Cosmos DB for NoSQL に移す。初期構成は単一リージョン、Strong 整合性、手動プロビジョニングの DB 共有スループットとする。ユーザー、招待、フレンド、文書、Claims の相互更新を同一トランザクションに収めるため、業務データは一つのコンテナの一つの論理パーティションに置く。内部 GUID と Firebase の対応、既存の API 契約、機能フラグの状態を維持する。Catalog の映画所有・共有設定と Import の SQL は現状を維持する。

実環境の SQL 集計、休止時の応答時間、Azure の RU は未測定。以下の容量・RU は検証用の初期仮定であり、採取結果と [#187](https://github.com/wix-diesel/MovieRegistry/issues/187) の無料枠確認を設計の承認条件にする。

## 現行 SQL の棚卸し

テーブルと列制約の基準は [UserDbContext](../../src/UserManager/UserManager.API/Infrastructures/Repository/UserDbContext.cs)、[UserManagementModelConfiguration](../../src/UserManager/UserManager.API/Infrastructures/Repository/UserManagementModelConfiguration.cs)、[モデルスナップショット](../../src/UserManager/UserManager.API/Infrastructures/Migrations/UserDbContextModelSnapshot.cs)。

| SQL テーブル | 現行のキー・制約・用途 | Cosmos の `id` |
| --- | --- | --- |
| Users | `UserId` は DB 採番 GUID。非 null の Entra OID、Email、計算列 NormalizedEmail が一意。Role・Status・CanInvite・プロフィール・ログイン時刻を保持。rowversion あり | `user:{userId}` |
| UserIdentities | GUID PK、発行者＋外部 ID が失効済みを含め一意、ユーザー＋プロバイダーは有効行だけ一意。Firebase のみ。Users への削除制限 FK | `identity:{identityId}` |
| UserInvitations | GUID PK、32 バイトのトークンハッシュが一意。作成者・承認者・移行先を Users に参照、削除制限。候補発行者＋UID、期限で検索。初期ロール制約と行の rowversion あり | `invite:{invitationId}` |
| ClaimsSyncStates | UserId が PK 兼削除制限 FK。同期版は 1〜2^53−1、同期済み版は希望版以下。状態・操作ビット・試行回数の制約、状態＋次回時刻の索引、rowversion あり | `claims:{userId}` |
| UserAuditLogs | GUID PK。操作 ID・相関 ID・作成日時に索引。操作受付は実行者種別ごとの絞り込み一意索引と受付の形式制約で二重確定を防止 | `audit:{auditId}` |
| FriendCodes | UserId が PK 兼 cascade FK。16 桁コードは一意 | `friend-code:{userId}` |
| FriendRegistrations | 方向付きの (UserId, FriendId) が PK。両側は Users への削除制限 FK。表示条件は逆方向の行と双方の Active 状態 | `friend:{userId}:{friendId}` |
| DocumentVersions | (Kind, Version) が PK、(Kind, EffectiveAt) が一意。種別・正の版番号・要対応・公開/施行/取消順序・本文ソースの制約 | `doc:{kind}:{version}` |
| DocumentActions | (UserId, Kind, Version) が PK。Users と文書版への削除制限 FK。Terms/Agree と Privacy/Acknowledge の対応、Source 必須、DB UTC の記録時刻 | `doc-action:{userId}:{kind}:{version}` |
| InitialDocumentExemptions | (UserId, Kind) が PK。Users と文書版への削除制限 FK。初版のみ | `exemption:{userId}:{kind}` |
| InitialDocumentExemptionRuns | Id=1 の単一行。対象者数は非負、利用規約・プライバシーの投入数がそれぞれ対象者数と一致 | `exemption-run:1` |

| SQL 依存 | 現行の挙動と移植先 |
| --- | --- |
| [UserRepository](../../src/UserManager/UserManager.API/Infrastructures/Repository/UserRepository.cs) | 生 SQL で `UPPER(LTRIM(RTRIM(email)) COLLATE Latin1_General_100_CI_AS_SC)` を計算し、`Latin1_General_100_BIN2` で計算列と比較。生 Email の一意索引には実 DB の列照合順序が効く。検索キーと両方の一意性を検証する |
| [UserManagementUnitOfWork](../../src/UserManager/UserManager.API/Infrastructures/Repository/UserManagementUnitOfWork.cs) / [CurrentUserResolver](../../src/UserManager/UserManager.API/Application/Services/CurrentUserResolver.cs) | トランザクション所有の `sp_getapplock` を管理変更、招待 ID、応募者 UID、フレンド変更、文書種別の排他に使用。Serializable で管理者を取り直し、登録は ReadCommitted と一意制約・条件付き更新で競合検出。管理者・対象状態と範囲条件を Cosmos のトランザクションで検証する |
| [ClaimsSyncExecutionRepository](../../src/UserManager/UserManager.API/Infrastructures/Repository/ClaimsSyncExecutionRepository.cs) | 専用の非プール接続でセッション所有の `sp_getapplock` を issuer/UID ごとに取得。同期結果と再開状態を User・Identity・Claims の版を照合して条件付き確定。外部通信をまたぐ排他に移植する |
| [UserInvitationRepository](../../src/UserManager/UserManager.API/Infrastructures/Repository/UserInvitationRepository.cs) / [UserService.Firebase](../../src/UserManager/UserManager.API/Application/Services/UserService.Firebase.cs) | 招待の条件付き `ExecuteUpdate`、プロフィールのトランザクションと一意制約違反処理。条件付き書き込みと一意キーの作成で置換する |
| [UserDbContext](../../src/UserManager/UserManager.API/Infrastructures/Repository/UserDbContext.cs) / [DocumentActionService](../../src/UserManager/UserManager.API/Application/Services/DocumentActionService.cs) | `UPDLOCK, ROWLOCK` の本人行、種別の共有ロック、RepeatableRead、既定値 `SYSUTCDATETIME()` を使って文書対応を記録する |
| [DocumentVersionService](../../src/UserManager/UserManager.API/Application/Services/DocumentVersionService.cs) / [DocumentStatusService](../../src/UserManager/UserManager.API/Application/Services/DocumentStatusService.cs) | `SYSUTCDATETIME()` を生 SQL で参照する公開版取得・状態判定。一つの UTC 基準時刻で両文書を判定する |
| [CLI](../../src/UserManager/UserManager.API/Cli) | `register-document` は種別ロック下で版・時刻を検証し登録。 `cancel-document` は DB UTC と条件付き UPDATE で施行前に取消。 `initialize-document-exemptions` は種別ロック、`TABLOCK/HOLDLOCK` の件数、DB UTC、`INSERT…SELECT` で対象全員と実行記録を確定。各 CLI を Cosmos に移す |
| [API と Job の起動](../../src/UserManager/UserManager.API/Program.cs) / [Claims Job](../../src/UserManager/UserManager.API/Cli/ClaimsSyncJob.cs) | SQL Server DI・接続プール・起動時 EF Migration・設計時 DbContext factory。Job は同一配布物の `claims-sync` で期限到来分を再同期。Cosmos SDK と明示的なコンテナ構築へ移す |
| [IdentityMigration.CLI](IdentityMigrationCli.md) / [ID 保守モード](UserManagerIdentityMaintenance.md) | 既定の照合・投入は UserManager SQL の Users と Catalog SQL の旧所有データを Serializable で照合し、Catalog に対応を投入する歴史的移行作業。 `bootstrap-admin` / `bind-legacy-uid` / `recover-uid` は UserManager SQL と Firebase を使用。前者は旧版の保守用に固定し、後者の継続利用は Cosmos 専用保守 CLI に移す |
| [SQL CI](../../.github/workflows/usermanager-db.yml) / [E2E host](../../src/Web/MovieRegistry.E2EHost/Scenario.cs) | UserManager の SQL 制約・EF スクリプト生成・既存 IdentityMigration のテストと E2E の DbContext 差し替え・シード。現行 UserManager の回帰試験とシードを Emulator に移す。Catalog/Import および旧版移行用の SQL 検証は維持する |

履歴上の生 SQL も移行時に確認する。EF migration は旧 OID からの内部 GUID 採番、メール重複の事前検出、初版免除実行記録の補完と Markdown 参照への変更を含む。適用済みの結果を取り込み、Cosmos 上で SQL migration を再演しない。[EF migrations](../../src/UserManager/UserManager.API/Infrastructures/Migrations)

## 実環境の測定

| 項目 | 状態 | 記録する集計 |
| --- | --- | --- |
| 11 テーブルの件数・容量・照合順序 | 未取得 | UTC、適用済み schema 版、テーブル名、行数、使用/予約バイト、非クラスタ索引分、DB と Email の照合順序 |
| 件数・容量の伸び率 | 未取得 | 同条件の2時点（原則30日間隔）の件数と使用バイト、経過日数、差分/日、30日換算増加率 |
| SQL 休止時・温間の登録確認 | 未取得 | API revision、試行条件、状態別件数、最初の HTTP 結果と所要時間、復帰までの時間、温間 p50/p95/p99 |
| SQL 休止時・温間の文書状態取得 | 未取得 | 登録確認と同じ項目を、独立した休止サイクルで記録 |

### SQL の件数と容量

1. 許可済みの読み取り専用アカウントで既存の UserManager DB を指定する。11 テーブルの SELECT と `sys.dm_db_partition_stats` の参照権限を確認する。バージョンに応じて DMV の権限が必要。権限付与やスナップショット分離の設定変更が必要なら、既存の復元コピーを使い、取得元を記録する。[DMV の権限](https://learn.microsoft.com/ja-jp/sql/relational-databases/system-dynamic-management-views/sys-dm-db-partition-stats-transact-sql)
2. 低負荷時間帯に [measure-usermanager-sql.sql](scripts/measure-usermanager-sql.sql) を実行する。既存の認証方式を使う。SQL 認証を利用する環境では、例えば ODBC 版 sqlcmd の対話入力で `sqlcmd -N -b -l 10 -t 60 -S "$sql_server" -d "$user_manager_db" -U "$measurement_user" -i docs/authentication/scripts/measure-usermanager-sql.sql`。SNAPSHOT を用いて正確な件数を数える。容量は 8 KiB ページの割当値で、索引・LOB を含む。非クラスタ索引分は予約容量の内数。実行は SQL を起こすので、休止測定と時間帯を分ける。
3. 11 行がそろい容量に null がないことを確認する。各表と合計について `(今回−前回)/経過日数` を求め、前回が正ならさらに `差分/日 × 30 / 前回 × 100` を記録する。前回がゼロなら絶対増加のみ記録する。復元コピーの比較日は実行日ではなくバックアップ時刻を使う。監査に関しては `CreatedAt` の日別件数も集計し、平均とピークを比べる。行データ、ID、接続先、資格情報を作業記録へ出さない。

### SQL 休止時の登録確認と文書状態取得

- 対象は実環境と同じ API revision・接続予算を使う。登録済みの専用テストユーザーの短命 Firebase ID トークンを安全な経路で環境変数 `USERMANAGER_PROBE_TOKEN` に渡し、`USERMANAGER_PROBE_ORIGIN` に UserManager の HTTPS origin を指定する。招待登録と文書取得が元の設定で利用でき、両方とも温間で 200 を返すことを確認する。実測のために本番の機能フラグや自動休止設定を変更しない。
- Azure 側で SQL が自然に `Paused` になるのを確認してから、ログイン UI や他の DB 照会を挟まず、次のどちらか一つを実行する。API レプリカの有無を別に記録し、ACA 起動待ちと SQL 再開待ちを混同しない。両 API の初回測定はそれぞれ別の休止サイクルで行い、可能なら各3回以上を採取する。
- 最初の試行が 503・タイムアウト等ならその結果を保存する。以後は他のトラフィックを確認しながら同じ API を5秒間隔、最長120秒で試行し、最初の 200 までの経過時間か復帰未確認を記録する。温間測定では各 API 20 回を逐次実行する。非200は失敗としても出力集計に残る。プローブは応答本文、URL、token を出力せず、クライアント期限は15秒。

```sh
node docs/authentication/scripts/probe-usermanager-sql-pause.mjs registration paused
node docs/authentication/scripts/probe-usermanager-sql-pause.mjs documents paused
node docs/authentication/scripts/probe-usermanager-sql-pause.mjs registration warm 20
node docs/authentication/scripts/probe-usermanager-sql-pause.mjs documents warm 20
```

SQL の休止が利用できない場合は対象 SKU と実施不可の理由を記録する。隔離環境の SQL 再開試験を別条件で記録できる。運用の確認条件は [現行 ACA 手順](UserManagerACAOperations.md#障害復旧未実施の実測) を参照する。

## Cosmos のキー、索引、保持

- DB は `user-manager`、業務コンテナは `state`、パーティションキーは `/pk`、初期値は全業務型で `global`。棚卸し表の各型を `type` と `schemaVersion: 1` で識別する。派生項目にも型と版を付ける。未知の版の業務状態を確認した場合は失敗として扱う。GUID は小文字の D 形式で保存し値を変更しない。新規ユーザーのみアプリが GUID を生成する。旧 OID、UID の大小、失効履歴、方向付きフレンド、文書版、同期世代と外部の参照を維持する。
- 複合キーは長さ付き UTF-8 等で一意に符号化する。メール・UID・トークンハッシュなどのキーは直接 `id` に含めず、固定長のダイジェストを使う。予約項目に保持した正規化済みの元キーも照合し、衝突や不整合時はエラーにする。識別・受付用のダイジェストも内部データとして扱う。
- `unique:{namespace}:{digest}` の項目を主レコードと一緒に Create/Delete し、一意性とポイントリードを兼ねる。対象は旧 OID、Email の現行列照合順序と NormalizedEmail の各キー、(Issuer, UID) の全履歴、(UserId, Firebase) の有効紐付け、招待トークンハッシュ、フレンドコード、文書の (Kind, EffectiveAt)。失効した UID の履歴キーを再利用しない。操作受付は `receipt:{actorKind}:{digest}` にし、現行の actor/action/operationId の3種類の範囲と request hash、再送に必要な結果を保つ。いずれも既存項目の無条件 Upsert を使わない。
- Cosmos の文字列比較を SQL 照合順序の代替にしない。SQL で計算済みの NormalizedEmail から移行し、新規・検索とも同じ結果を生成する正規化を契約化する。現行列照合順序の Email 一意性、SQL の末尾空白の比較、Unicode の大小・アクセント・補助文字、招待メールの IDNA 正規化、UID・発行者・provider subject・文書種別・操作 ID の BIN2 比較を実データの集計と合成ベクトルで照合する。差や衝突を解消し、旧版と同じ入力で一意性と検索結果が一致するまで切替を保留する。
- SQL の FK・CHECK・長さ・バイナリ長・削除制約を入力検証、確定時の参照チェック、全件移行検査へ移す。SQL の論理削除を保持し、物理削除が必要な業務操作は cascade/制限を同一確定境界で検証する。本文 Markdown とサムネイルは既存 Blob に置く。旧 inline 本文は承認済み Blob の版と内容を照合してから参照へ変換し、欠落・混在・ハッシュ不一致を移行エラーにする。
- 索引は既定の全パス索引から始めず、条件・整列に使うパスを選ぶ。単一パーティション指定のクエリ用に次表の候補を用意し、複合 ORDER BY の向きと RU を測って確定する。本文、変更点、メール、UID、操作・招待・本人確認のハッシュ、監査の詳細、日時検索に使わない属性は索引から除外する。申請の一覧化には UID を露出しない `applicantKey` を使う。TTL は監査記録の保持規則を確認した上で監査項目にのみ設定する。

| 用途 | ポイントリード・索引の方針 |
| --- | --- |
| 本人・最新権限 | 主体の issuer/UID 予約、有効紐付け、ユーザー、Claims を id＋pk で読む。旧 OID 等の完全一致も予約項目。管理者一覧は `type/createdAt/userId` |
| 招待と登録状態 | 招待 ID、トークン予約、本人と操作受付は点読み。本人が複数申請を持つ場合は `type/applicantKey/claimedAt/id` と必要箇所の `acceptedAt` で候補を絞り、現行の期限・取消・優先順で選択。管理一覧は `type/createdAt/id`、期限検索は `type/expiresAt` |
| Claims Job | `claims:{userId}` と UID の排他項目は点読み。対象抽出は `type/status/nextAttemptAt/userId` でページングし、取得後の状態は取り直す |
| フレンド | コードと逆引き、個別の双方向登録は点読み。一覧は `type/userId` で本人の方向行をページングし、逆方向と相手の Active を照合する |
| 文書 | `doc:{kind}:{version}`、種別ごとの版管理項目 `doc-versions:{kind}`、本人・種別ごとの対応要約 `doc-coverage:{userId}:{kind}` を点読み。範囲照会は `type/kind/version`・`effectiveAt`、履歴は `type/userId/kind/actedAt/version`。版一覧や履歴全件を一つの項目に格納しない |
| 監査 | オンライン調査は `type/createdAt`、`operationId`、`correlationId` と必要な `targetUserId/action/desiredVersion` の組。再送や Claims 再開判断は受付または同期予定の状態を点読みし、監査 TTL に依存させない |

### 監査の永続化と増加

成功監査と受付を、業務更新と一緒に `state/global` に確定する。失敗監査は失敗として独立に記録し、成功受付との区別を保つ。運用初期値は監査をオンラインで作成日から365日保持し、アクセス制限した既存ストレージの監査領域で作成日から3年保持とする。保存済みを監査 ID 単位で突合できた項目にだけ残期間の TTL を設定し、既に365日を過ぎた項目は保全確認後に削除する。書込み後の export 失敗、重複適用、滞留を監視し、容量のために未保全ログを削除しない。既存監査の早期削除は行わず、期間は運用・プライバシー担当の確認後に適用する。受付の再送照合は、現行が許す再送を維持するため TTL を設定しない。入力ハッシュ、応答の再構成に必要な最小情報を保持し、件数とサイズを継続計測する。

## 原子性、最新読み取り、競合制御

SDK は Strong のコンテナ読み取りを使う。最新権限、規約、共有可否の許可をアプリでキャッシュしない。複数項目で一つのセキュリティ判定を行う場合は、同一パーティションのトランザクション内で読む。ページをまたぐ判定は関連するガード項目の版を前後で強整合読み取りし、一致した集合のみを使う。失効確認等の依存先が失敗した場合、タイムアウト、429 の再試行予算超過、整合した読み取りを確定できない場合は現行契約どおり 503 で閉じる。Firebase のトークン失効確認は引き続き行い、`claims_version` を最新の DB 状態と照合する。

- **書き込み境界**　同一 `pk` の Transactional Batch と `IfMatchEtag` 付き書き込みを使う。読み取りだけの依存項目にも、同じバッチの条件付き更新で版の検査を含める。件数・不存在・範囲を判定する処理は、全該当 writer が同じガード項目を更新する。例は有効管理者の集合、文書種別ごとの版集合、フレンドのペア。DB 内の多項目読み取りや時刻境界を厳密に判定する処理は、同一パーティションのストアドプロシージャで読み取り・検証・確定する。スナップショット分離だけでは write skew を防げないため、ストアドプロシージャでもガードを更新して競合を検出する。中間失敗では全件ロールバックし、公開済みの状態を確認できない場合は受付を読み直す。
- **管理と招待**　Firebase の失効・本人性確認は外部通信として先に行う。確定トランザクションに実行者の有効な紐付け・Role・Status・招待権限の再確認を組み込み、最後の Active 管理者を変更する経路は集合のガードを共有する。対象、操作受付、業務変更、成功監査、同期予定を一括で書く。招待の受諾・承認・取消・再発行・本人確認では、同じ招待と候補 UID の状態を再評価し、期限・利用済み・失効、トークンと有効紐付けの一意性を確認する。初回登録のユーザー、紐付け、文書操作、Claims、監査、招待消費を同じ境界で確定する。
- **バージョンと冪等性**　Users・UserInvitations・ClaimsSyncStates の SQL rowversion は Cosmos の `_etag` に置き換える。`DesiredVersion` / `SyncedVersion` は業務上の数値のまま維持する。HTTP の強い ETag / `If-Match` は不透明値として維持し、SQL 由来の古い版は再取得を要求する 412 とする。内部だけの競合は期限内に再読込・再認可して再試行する。指定済み If-Match を新しい ETag へ差し替えて再試行しない。項目の一意 Create 競合と入力違いの冪等性キーは現行の競合応答に対応付ける。同一操作キーで入力が合う受付済みの再送は元の結果を返す。バッチの応答喪失時は操作受付を確認して重複確定を防ぐ。
- **フレンド**　コード再発行で逆引き予約を付け替え、登録時はそのコードと双方の Active 状態を同時に検証する。登録・解除は順序を正規化したペアのガードを使い、双方向行をまとめて更新する。本人側の登録が無い解除は現行どおり相手側の一方向行の有無を漏らさない。Catalog には相互かつ双方 Active のときだけ返し、未成立・停止直後・照会失敗では共有を許さない。
- **文書**　版登録・取消・同意/確認は両文書の関係するガードと本人の版を照合する。文書種別・版の単調増加、公開・施行・取消、Privacy の要対応差分を同じ UTC 基準時刻で判定する。DB 内の時刻を使う確定処理を Emulator と Azure で検証し、施行境界をまたいだ判定は取り直す。対応履歴・要約を一括確定し、認可と状態取得は同一時点の版情報・本人の対応を読む。初版免除の新規初期化は CLI が保守停止中に対象集合を固定し、両種別の免除を小バッチで配置する。正確な件数と対象集合を照合し、単一の実行記録を確定してから全体を可視化する。照会は確定した実行識別子に属する免除のみを使う。中断後は同じ実行に再開できる。移行時は既存免除を再計算せず、実行記録と一緒に取り込む。
- **Firebase Claims**　issuer/UID ごとの排他項目を条件付き取得し、所有者・試行 ID・対象世代・心拍を保持する。API と Job は同じ排他を使用し、所有後に User・有効な Identity・Claims の世代を再取得する。Firebase の更新前と DB 記録時に再照合し、結果・受付・必要な Active 遷移は条件付きバッチで確定する。期限は監視用であり、経過だけで所有権を奪わない。Firebase が fencing token を検証しないため、旧ワーカーや送信済み要求が遅れて完了し得る状態で新ワーカーは書けない。結果不明は Unknown とし、旧実行と外部要求が終端したことを確認できる復旧手順でのみ排他を解除し、最新世代を再照合・修復する。read-back の一致だけで古い要求の終端を推測しない。[#188](https://github.com/wix-diesel/MovieRegistry/issues/188) で、この保証と運用復旧を再現できることを切替条件にする。

## 容量・RU の初期見積もりと分割基準

実測との差を追跡できるよう、1,000 人登録時の件数と、JSON UTF-8 の代表サイズを仮置きする。索引・派生項目を含む課金容量は Azure で別に計測する。

| 型 | 件数の仮定 | 1 件 KiB | 小計 KiB |
| --- | ---: | ---: | ---: |
| Users | 1,000 | 2 | 2,000 |
| UserIdentities | 1,200 | 1 | 1,200 |
| UserInvitations | 2,000 | 2 | 4,000 |
| ClaimsSyncStates | 1,000 | 1 | 1,000 |
| UserAuditLogs | 365日 × 300/日 | 2 | 219,000 |
| FriendCodes | 1,000 | 0.5 | 500 |
| FriendRegistrations | 10,000 | 0.5 | 5,000 |
| DocumentVersions | 40 | 4 | 160 |
| DocumentActions | 10,000 | 0.75 | 7,500 |
| InitialDocumentExemptions | 2,000 | 0.5 | 1,000 |
| InitialDocumentExemptionRuns | 1 | 1 | 1 |
| 派生する永続受付 | 1年 × 10,000/年 | 0.5 | 5,000 |

初年度の例はデータ約 246,000 KiB。追加の予約・ガード・要約と索引のため総データ量と同量を仮置きすると約 0.47 GiB。監査は 600 KiB/日、TTL 前の滞留でその分が積み増しになる。受付も年間約 5,000 KiB ずつ増える前提で毎月見直す。旧監査の初期投入量は実測した件数で追加する。監査アーカイブは年約 214 MiB（圧縮前）で、Blob/通信/監視の費用は別に見積もる。サイズ計測では型別の p50/p95/最大と索引サイズを採取し、本文や履歴をまとめた大きな項目、索引の多重化を避ける。

以下は成功1回あたりの仮置き。1 KiB のポイントリードは通常 1 RU、Strong は約2倍。1〜4 KiB のポイントリードを 2〜4 RU、索引を絞った小項目の書き込みを 5〜12 RU と仮定する。クエリは結果件数・ページ数で変わる。Firebase・Blob・他サービスの費用を含めず、Job と再試行の分は別に足す。[RU の公式説明](https://learn.microsoft.com/ja-jp/azure/cosmos-db/request-units)

| API / 処理 | RU/回の仮定 | 主な内訳 |
| --- | ---: | --- |
| 内部 `check` / `check-task` | 8〜16 | 予約・有効紐付け・ユーザー・Claims の4点読み |
| `GET /api/v1/users/me/registration` | 10〜24 | 紐付けと状態の点読み、必要時に本人の申請を絞り込む1ページ |
| `GET /api/v1/users/me/documents` / 内部 `check-documents` | 14〜45 | 紐付け、両種別の版管理と対応要約、必要な版・変更点の読取り。内部権限照会を伴う場合はその分を加算 |
| `GET /api/v1/users/me` | 9〜24 | 本人情報を点読みし、ログイン時刻を条件付き更新する場合の書込みを含む |
| 文書本文 / 文書対応の記録 | 2〜4 / 30〜85 | 版メタデータ1点。対応記録は見えている版・本人の照合、履歴・要約・ガードの更新 |
| 招待の preview / accept・approve | 16〜45 / 70〜190 | トークンと招待、本人と現行文書。確定は 10 前後の新規/更新書込みと再検証。後続同期は別 |
| 管理ユーザー・招待の一覧 / 更新 | 8〜35/ページ / 35〜110 | 索引付きページ / 実行者と対象を点読み、ユーザー・監査・同期・受付等を書込み |
| フレンドの一覧 / 登録・解除・コード更新 | 基本 5〜15 ＋相手1人あたり約4〜8 / 25〜75 | 本人の方向行のページと逆方向・相手照合 / 両方向・ペア・コードの条件付き操作 |
| Claims Job の対象照会 / 同期1件 | 8〜30/ページ / 25〜85 | 期限の索引、所有権取得、最新版読取り、結果確定 |

例として毎秒 `check` 40件×8、登録確認5件×24、文書状態3件×45、管理更新1件×70、同期1件×50 なら 695 RU/s。これはピーク目標 600 RU/s を超える。50 件すべてが 30 RU の操作なら、それだけで 1,500 RU の集中になる。同時操作50人で各パスの `RequestCharge`、ページ/バッチ合計、429、競合再試行、p95/p99、正規化 RU 使用率を記録する。Job のページサイズ・並列度を調整し、通常300・ピーク600 RU/s の目標と [#187 の警告](https://github.com/wix-diesel/MovieRegistry/issues/187) に照合する。性能改善は点読み・索引・ガードの粒度・バックグラウンド負荷から検討する。許可キャッシュや整合性の緩和は使わない。

単一論理パーティションの上限は **20 GB / 10,000 RU/s**。Free Tier は適用アカウント全体で **25 GB / 1,000 RU/s** を先に意識する。バッチは **100 操作・2 MB・5秒**、項目は **2 MB** が上限。通常バッチは目安として80操作・1 MiB以下に設計し、上限を超える全件操作は初版免除のようなステージング＋切替で扱う。[パーティション](https://learn.microsoft.com/ja-jp/azure/cosmos-db/partitioning) / [サービス上限](https://learn.microsoft.com/ja-jp/azure/cosmos-db/concepts-limits) / [Transactional Batch](https://learn.microsoft.com/ja-jp/azure/cosmos-db/transactional-batch) / [Free Tier](https://learn.microsoft.com/ja-jp/azure/cosmos-db/free-tier)

`global` が 10 GB に達するか、実測の伸びで12か月以内に15 GBへ到達する見通しなら分割の再設計を開始する。割当の80%を継続使用、ピーク600 RU/sの連続超過、または通常負荷で 429/ガード競合が繰り返される場合も、容量に関係なく見直す。まず監査退避・索引・派生項目を見直し、分離可能な履歴は確定済みの転送と照合を条件に別領域へ移せる。ユーザー ID で分割すると管理者と対象、招待の一意性、フレンドの双方向更新が別パーティションに分かれる。これらの確定境界を維持できる設計を承認し、新コンテナへのコピー・照合・停止切替を計画するまでは業務項目を分割しない。Free Tier を確保できない場合は切替を保留する。

## 切替と旧版復旧

1. **切替前**　承認済みの旧イメージ・構成と SQL のバックアップを保管し、書込み再開後も含めて復旧を演習する。新 DB は移行専用 ID だけが書ける状態で用意する。新 API・Job・通常 CLI の配布物には UserManager 用 SQL 接続設定・EF SQL Provider・二重書き込み・SQL 代替経路を置かない。
2. **停止範囲**　UserManager の書き込みをメンテナンス応答で止め、旧 revision・Job・実行中の Firebase 更新を drain する。プロフィール（`GET /me` のログイン時刻更新を含む）、画像更新、招待と管理更新、登録、Claims 同期・再同期、フレンド、文書・免除の全 CLI、Identity 保守、SQL の手作業と旧移行 CLI を含む。Firebase の対象 UID への直接保守更新も止める。未確定の外部要求がある場合は照合してから進む。Catalog・Import の DB は維持し、UserManager の最新認可やフレンド照会を確認できない依存操作は現行の契約に従って拒否または保留する。
3. **移行と照合**　[#194](https://github.com/wix-diesel/MovieRegistry/issues/194) の独立 CLI が読み取り専用の SQL スナップショットから全11型を変換する。ドライラン、決定的 ID、チェックポイント、429 制御、件数・キー集合・内容・参照・一意性の照合を担当し、ログは集計に限定する。Firebase・Catalog/Import の書き換えを担当させない。旧 SQL の方式や資格情報は移行 CLI と旧版の復旧保管に限定する。
4. **検証して再開**　書き込みを止めた状態で照合、読取りスモーク、権限・文書・共有の契約と設定を確認し、Cosmos 専用版へトラフィックを切り替える。書き込み可否と Job の起動は順に解放する。未済 Claims の状態と世代を記録して再開する。トラフィック解放を境にした書込みの有無を監査で追跡する。
5. **切り戻し**　新側の API・Job・保守操作を停止して drain する。新側に業務書込みが無ければ、照合済み SQL と旧イメージ・旧設定で復帰する。書込みがあれば Cosmos のデータ・監査・Firebase の現況を保全し、独立した保守工程で移行後の変更・削除・受付・Claims 世代を SQL に戻して全件と外部状態を照合する。旧 rowversion は SQL が再発行する。逆変換や外部状態の照合に失敗したら古い正本で再開せず、保守停止を維持する。[#196](https://github.com/wix-diesel/MovieRegistry/issues/196) で書込み再開後の復旧が成功することを本番切替条件にする。

## 環境別の検証

ローカル・CI の Emulator 起動と Azure の事前確認・構築手順は [Cosmos DB 基盤手順](UserManagerCosmosFoundation.md) を参照。

- **ローカル・GitHub Actions**　Cosmos DB Emulator を固定したバージョンで使い、SQL 無しの起動・通常 CLI・Job、11 型と派生項目、点読み、条件付き書込み、同一パーティションの多項目処理、移行再実行、HTTP 契約を合成データで検証する。競合は剥奪と管理更新、最後の管理者、同一 UID と招待の二重受諾、片方向フレンド解除、文書施行前後、免除の中断・再開、旧ワーカーの遅延を含める。選んだ Emulator で未対応の機能は明示し、動作を模擬した結果で Azure の合格を代用しない。
- **隔離 Azure**　Free Tier の有効状態、既存アカウントとの合計容量と RU、単一リージョンの Strong 整合性、マネージド ID/RBAC、API・Job 複数インスタンスの認可と再試行、実 Firebase の遅延・失敗と照合を確認する。登録1,000人・同時操作50人、アプリ cold start、実 RU・429・索引・サイズ・バックアップ・監査保持・費用通知、SQL 復元コピーからの移行と切り戻しを実測する。無料枠の確認と実測を [#195](https://github.com/wix-diesel/MovieRegistry/issues/195)・[#196](https://github.com/wix-diesel/MovieRegistry/issues/196)・[#197](https://github.com/wix-diesel/MovieRegistry/issues/197) の切替判断に残す。[Emulator の機能差](https://learn.microsoft.com/ja-jp/azure/cosmos-db/emulator)
