# 初期 Admin・旧ユーザー移行・UID 復旧

`IdentityMigration.CLI` の保守コマンドを Development または Testing で使用する。隔離した Cosmos DB とテスト Firebase プロジェクトを対象にリハーサルする。API ホストは起動せず、実環境での切替は [Cosmos 移行設計](UserManager-CosmosMigrationDesign.md#切替と旧版復旧)のゲートに従う。

## 実行前の確認

1. 対象 DB、Firebase プロジェクト、実行者を別の運用者と照合する。バックアップと復元手順を確認し、対象環境で API の書き込み、招待承認、管理作業、Claims 同期ジョブを止める。
2. 既存ユーザーの場合は、[移行 CLI の照合手順](IdentityMigrationCli.md) で内部 UserId・旧 Entra OID・Collector の対応表を突き合わせる。UID 復旧では現在の UID を UserManager の identity 履歴から確認する。写真やサムネイルのストレージキーを含め、適用前後で内部 UserId と DataOwnerId が一致することを確認する。
3. 本人に対象プロジェクトで再認証してもらい、UID と Google または Microsoft の provider subject を、対面・既知の電話番号・既知のメッセージ経路のいずれかで照合する。本人確認の根拠をアクセス制限された運用台帳に残し、その記録 ID と実行者 ID を依頼に記す。メールアドレスだけで候補者を選定しない。
4. 確認後 5 分以内の Firebase ID token を権限を制限した一時ファイルに入れる。CLI は設定済みプロジェクトで署名・失効・停止・直近認証を確認し、UID、連携 provider subject、メール確認済み状態を照合する。コマンド引数、履歴、チャット、CI ログにトークンや資格情報を置かない。

## 設定と実行

- `DOTNET_ENVIRONMENT` に `Development` または `Testing` を設定する。
- `Cosmos__Endpoint` と、ユーザー割り当て ID を使う場合は `Cosmos__ManagedIdentityClientId` を設定する。ローカル Emulator は Development で `Cosmos__EmulatorCertificatePath` を使う。
- `Firebase__ProjectId`、`FirebaseAdmin__Enabled=true`、`FirebaseAdmin__CredentialSource=ServiceAccountFile`、`FirebaseAdmin__CredentialFile` を設定する。資格情報の制約は [Firebase 管理 SDK の手順](FirebaseAdmin.md) を参照する。
- 依頼ファイル、トークンファイル、報告ディレクトリは実行者だけがアクセスできるようにする。Linux のファイルは `0600` を使用する。Windows では ACL を設定する。

```bash
dotnet publish src/UserManager/IdentityMigration.CLI/IdentityMigration.CLI.csproj -c Release -o /tmp/identity-migration-cli
dotnet /tmp/identity-migration-cli/IdentityMigration.CLI.dll bootstrap-admin \
  --request "$private_request" --id-token-file "$private_token" --report "$new_private_report" --apply
```

依頼 JSON の共通項目は `ProjectId`、`Uid`（新しく使う UID）、`Provider`（`google.com` / `microsoft.com`）、`ProviderSubject`、`UserId`、`OperatorId`、`OperationId`、`VerificationMethod`（`InPerson` / `KnownPhone` / `KnownMessaging`）、`EvidenceId`、`Reason`。ID 項目のうち `UserId`、`OperatorId`、`OperationId`、`EvidenceId` は空でない GUID を指定する。

| コマンド | 追加項目と実行条件 |
|---|---|
| `bootstrap-admin` | `Reason=FirstAdmin`。既存ユーザーの場合は `LegacyOid` を指定する。新規ユーザーの場合は `CreateUser=true` と `UserName` を指定し、新しい GUID を `UserId` に入れる。Active または再開処理中の Admin がいる場合は拒否される。 |
| `bind-legacy-uid` | `Reason=LegacyCutover` と `LegacyOid` を指定する。既存のロールを引き継ぐ。既に Active の旧 Admin もこの経路で移行できる。 |
| `recover-uid` | 同じ `UserId` と現在の `OldUid` を指定する。理由は `LostAccess`、`ProviderChange`、`Compromised`、`DeletedUid` のいずれか。対象は Active ユーザー。 |

標準出力には実行 ID と結果だけを表示する。非公開の報告ファイルには対象 project／UID／UserId、操作 ID と状態が記録される。成功監査には実行者、本人確認方法、理由、台帳参照 ID、対象と版を記録する。報告と監査はアクセス制限された場所で保管し、一時トークンファイルは作業後に削除する。

## 再実行と復旧後の確認

- 終了コード `0` は DB の紐付け確定と Claims 同期完了。`2` は紐付け確定後の同期確認待ち。`3` は拒否・障害・結果未確認のいずれか。途中終了時は報告の操作 ID を使って DB の保守受付と identity 履歴を突き合わせる。
- `recover-uid` では旧 identity の DB 失効、セッション下限、Claims 版の更新を先に確定する。次に旧 UID の停止、全 Claims 削除、refresh token 失効を Firebase で確認し、新 UID の紐付けを確定する。すでに Firebase から削除された旧 UID も DB の失効履歴に残る。
- 途中障害後は作業を止めた状態で、**同じ依頼と OperationId**、新しい報告ファイルを指定して再実行する。紐付けが未確定のときは本人に再認証してもらい、新しいトークンファイルを使う。確定済みの依頼は現在の紐付けを照合して Claims 同期を再確認する。途中で UID や版が変わった場合は運用責任者が DB と Firebase を照合し、旧 UID の失効履歴を保持する。
- 最新権限を確認する API は旧 UID を DB 失効後に拒否する。署名 JWT のみを確認する読み取り・単件操作には発行済み旧トークンが残りうる。停止・Claims 削除・失効の読戻し完了（削除済みの場合は削除確認）までは残存期間を確定できない。完了後に、最後に発行され得た旧トークンの `exp` と API の許容時刻差が経過したことを確認してから新 UID の運用を開始する。発行時刻が不明なら読戻し時刻を起点に対象設定の最大トークン有効期間と許容時刻差を待つ。
- 新 UID で再認証し、新しい token の `app_user_id`、`role`、`claims_version` を対象 DB と照合する。旧 UID で重要操作が拒否されることと、同じ所有データ・画像へアクセスできることを確認する。
- 中止時は CLI を停止し、監査、失効済み identity、確定した紐付け、対応表を保全する。旧 UID を再有効化しない。確定済みの操作受付と監査を保持する。

## ローカル再現

旧版の回帰試験には使い捨て SQL Server の接続を `USERMANAGER_TEST_SQLSERVER` に設定して実行する。Firebase はテスト用 adapter に差し替えられる。

```bash
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj -c Release \
  --filter FullyQualifiedName~IdentityMaintenanceSqlServerTests
```

旧所有者 ID・個人データ・Blob キーの照合は、同じ使い捨て SQL Server を指定して [SQL Server の移行テスト](IdentityMigrationCli.md) を実行する。
