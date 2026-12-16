# DB マイグレーション

各サービスの EF Core ツールは設計時専用の DbContext を使用するため、Firebase などの API 起動設定は不要です。接続先は環境変数で明示します。設計時には appsettings や User Secrets の接続文字列は読み込まれません。SQL スクリプトの生成には接続文字列は不要です。

| サービス | 接続文字列の環境変数 | プロジェクト |
| --- | --- | --- |
| Collector | `ConnectionStrings__DefaultConnection` | `src/CatalogService/CatalogServce.API` |
| Register | `ConnectionStrings__ImportTasks`、未設定なら `ConnectionStrings__DefaultConnection` | `src/ImportService/MovieRegistry.Import.API` |
| UserManager | `ConnectionStrings__DefaultConnection` | `src/UserManager/UserManager.API` |

ローカル環境で Collector に適用する例です。対象 DB と認証情報を指定してから実行します。

```powershell
$env:ConnectionStrings__DefaultConnection = 'Server=localhost,1433;Database=<DB名>;Integrated Security=True;TrustServerCertificate=True'
dotnet ef dbcontext info --project src/CatalogService/CatalogServce.API
dotnet ef database update --project src/CatalogService/CatalogServce.API
```

`dbcontext info` のサーバーと DB 名を確認してください。Register や UserManager に適用するときは、上表の環境変数とプロジェクトを使います。`dotnet ef database update --connection` でも接続先を指定できますが、パスワードを含む値をコマンド引数やシェル履歴に残さないようにしてください。

本番環境では DB のバックアップと適用 SQL の確認を行い、[切替手順](authentication/CutoverRunbook.md)および [UserManager の明示適用手順](authentication/UserManagerACAOperations.md#migrationの明示工程)に従います。
