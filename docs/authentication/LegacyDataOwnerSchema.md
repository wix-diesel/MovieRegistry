# Collectorの旧所有者対応（作業05 / #569）

採用設計 A4 / B6 に従い、UserManager の内部 `AppUserId` と既存個人データの
`DataOwnerId`（旧Entra OID）をCollector内だけで解決する。
UserManager DBへの参照・FK、Firebase UIDの保存、公開更新APIは追加しない。

## スキーマと投入

`LegacyUserDataOwners` は `AppUserId uniqueidentifier PK`、
`DataOwnerId uniqueidentifier NOT NULL UNIQUE`、`CreatedAt datetimeoffset NOT NULL`。
空GUIDはDBのCHECK制約でも拒否する。既存の四個人テーブルの複合キー・UserId値・
Blobキーには変更を加えない。追加migrationのUpは対応表と一意indexの作成だけ。

`LegacyUserDataOwnerRepository.AddAsync` は、保守CLIが確認済みの**既存ユーザーのみ**を
投入するための契約。新規ユーザーは対応行を作らない。
同じ組の再投入は既存行とCreatedAtをそのまま返し、別の組への上書きは拒否する。
旧所有者の重複、二列間のGUID交差、内部IDで既に作られた個人データを別所有者へ
切り替える操作も拒否する。検査と追加はSerializable transaction内で実施する。
競合・DB障害時は成功扱いせず、CLI側で状態を再確認してから再実行する。

エンティティのID・作成日時に公開setterはなく、DbContextの同期/非同期保存でも
追跡された既存対応の変更と削除を拒否する。任意のSQLを発行できる保守権限まで
制限するものではない。SQL直接更新やExecuteUpdate/Deleteを通常運用に使わない。
監査付きの照合・投入CLIと復旧手順は [IdentityMigrationCli.md](IdentityMigrationCli.md) を参照する。

## resolverと移行済み判定

`ILegacyUserDataOwnerResolver` はDIに登録するが、既存Controller/UserContextHelperの
認証入口には接続しない。本PRの追加により実APIの所有者解決が切り替わることはない。

- `ResolveAsync(appUserId)`：対応行があれば旧OID、なければ内部IDを返す。
  内部IDが別人の旧所有者IDと衝突した場合、空ID、DB障害はResultの失敗となる。
- `IsMigratedAsync(appUserId, expectedDataOwnerId)`：期待どおりの対応が存在すればtrue、
  未投入ならfalse、不一致なら失敗。個別の投入済み確認用であり、本番切替許可ではない。
- `VerifyMigrationAsync(expectedLegacyOwners, newAppUserIds)`：信頼できる全ユーザーの
  オフライン棚卸しとCollectorの対応表・個人データ全件を照合する。

完全性確認では次のすべてを満たした場合だけtrueを返す。

1. 既存ユーザーの内部ID・旧OIDが一対一で、空GUID・重複・他ユーザーとのGUID交差がない。
2. 新規ユーザーの内部IDが既存ユーザーや旧所有者、新規一覧内で重複しない。
3. 対応表が期待する既存ユーザーの組と完全一致する（未投入・不一致・余分な行は失敗）。
4. 所有・wishlist・映画レビュー・人物レビューのすべてのUserIdが、確認済み旧OIDか
   確認済み新規内部IDに属する（孤立所有者は失敗）。

**対応表に行がないことだけでは新規ユーザーと判定できない。**
Collector単独では、個人データをまだ持たない未移行ユーザーも検出できない。
全既存ユーザーの内部ID→OID一覧はUserManager等の信頼できる情報から明示的に供給する。
新規一覧へ旧ユーザーを分類して欠落を隠したり、DB内にある対応行だけを期待一覧として
渡したりしない。メール一致による推測は禁止する。

完全性確認はユーザー作成・対応投入・個人データ更新を止めた保守期間に実施する。
永続的な「完了フラグ」は置かず、棚卸しが変化したら再確認する。
既存ユーザーのFirebase紐付け・Claims配布・resolverのAPI適用より先にこのgateを通す。
新規ユーザーの有効化時にも内部IDと既存旧所有者IDの衝突を確認する。
実際の棚卸し・投入・本番gate連携は #570 / #582 / #600 の範囲。

## 再現手順

```sh
dotnet restore tests/MovieCollector.Tests/MovieCollector.Tests.csproj
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --filter FullyQualifiedName~LegacyUserDataOwnerTests
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj
dotnet ef migrations script 20261031180105_AddMovieBroadcastSchedules --context MovieDbContext --project src/CatalogService/CatalogServce.API --startup-project src/CatalogService/CatalogServce.API
```

SQLite fixtureでは主キー・一意制約・変更拒否・同じ対応の再投入・四種類の孤立所有者を検証する。
既存個人データを作成したDBに最新migrationのDDLを適用し、旧UserIdと複合キーが変わらないことも確認する。
SQL Serverプロバイダーでは生成DDLが追加のみであることとsnapshotの整合性を確認する。
SQL Server実機での並行投入、本番コピーDBでの棚卸し・実データ照合は別途実施が必要。

## 戻し方

resolverの利用を停止し、対応表は保持する。既存個人データと認証入口は本PRで変更していない。
EFのDownは対応表の消失を防ぐため明示的に拒否する。
