# DB マイグレーション

各サービスの EF Core ツールは設計時専用の DbContext を使用するため、Firebase などの API 起動設定は不要です。接続先は環境変数で明示します。設計時には appsettings や User Secrets の接続文字列は読み込まれません。SQL スクリプトの生成には接続文字列は不要です。

| サービス | 接続文字列の環境変数 | プロジェクト |
| --- | --- | --- |
| Collector | `ConnectionStrings__DefaultConnection` | `src/CatalogService/CatalogServce.API` |
| Register | `ConnectionStrings__ImportTasks`、未設定なら `ConnectionStrings__DefaultConnection` | `src/ImportService/MovieRegistry.Import.API` |
| UserManager | `ConnectionStrings__DefaultConnection` | `src/UserManager/UserManager.API` |
## .NET 11 への移行時の確認

[EF Core 11 の変更点](https://learn.microsoft.com/ef/core/what-is-new/ef-core-11.0/breaking-changes)により、SQL Server 向けの既定の互換性レベルは 160 です。既存 DB では展開前に `SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME();` で確認してください。160 未満の場合は、DB の互換性レベルを上げるか、実行時と設計時の両方で `UseCompatibilityLevel` を設定して検証してください。

SqlClient 7 で Entra ID 認証が分離されたため、各 API は `Microsoft.Data.SqlClient.Extensions.Azure` を参照します。マイグレーションには CI と同じ `dotnet-ef` 11.0.1 を使用してください。


## ローカル SQL Server

ローカル環境で Collector に適用する例です。対象 DB と認証情報を指定してから実行します。

```powershell
$env:ConnectionStrings__DefaultConnection = 'Server=localhost,1433;Database=<DB名>;Integrated Security=True;TrustServerCertificate=True'
dotnet ef dbcontext info --project src/CatalogService/CatalogServce.API
dotnet ef database update --project src/CatalogService/CatalogServce.API
```

`dbcontext info` のサーバーと DB 名を確認してください。Register や UserManager に適用するときは、上表の環境変数とプロジェクトを使います。`dotnet ef database update --connection` でも接続先を指定できますが、パスワードを含む値をコマンド引数やシェル履歴に残さないようにしてください。

## Azure SQL Database の開発環境

ローカル PC から Microsoft Entra ID の対話認証を使って、開発用 Collector DB に適用する例です。

1. Azure SQL に到達できる実行環境を用意する。パブリック接続では実行元 IP をファイアウォールで許可し、プライベート接続では対象ネットワークと DNS に到達できる場所から実行する。
2. サインインする Microsoft Entra アカウントを対象 DB のユーザーとして登録し、マイグレーションに必要なスキーマ変更権限を付与する。
3. リポジトリのルートで次を実行し、認証画面が表示されたら対象アカウントでサインインする。サーバー名と DB 名は対象の開発環境に置き換える。

```powershell
$env:ConnectionStrings__DefaultConnection = 'Server=tcp:<サーバー名>.database.windows.net,1433;Database=<CollectorのDB名>;Authentication=Active Directory Interactive;Encrypt=True;TrustServerCertificate=False'

dotnet ef dbcontext info --project src/CatalogService/CatalogServce.API
dotnet ef database update --project src/CatalogService/CatalogServce.API
```

`dbcontext info` のサーバーと DB 名を確認してから更新する。このコマンド自体は接続や権限の確認ではない。Register と UserManager は、上表の環境変数とプロジェクトを使い、それぞれの DB を指定する。

`ManagedIdentityCredential authentication failed` と表示される場合、ローカル PC ではマネージド ID を利用できない可能性がある。接続文字列の認証方式を `Active Directory Interactive` に変更して再試行する。`Login failed` の場合は、サインインしたアカウントと対象 DB のユーザー登録・権限を確認する。

Azure 上の実行環境では、対象 DB に権限を付与したマネージド ID を使う場合に `Authentication=Active Directory Managed Identity` を指定できる。接続方法の詳細は [Microsoft の SqlClient 認証ドキュメント](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql/azure-active-directory-authentication?view=azuresqldb-current)を参照する。

## 本番環境

DB のバックアップと適用 SQL の確認を行い、[切替手順](authentication/CutoverRunbook.md)および [UserManager の明示適用手順](authentication/UserManagerACAOperations.md#migrationの明示工程)に従う。
