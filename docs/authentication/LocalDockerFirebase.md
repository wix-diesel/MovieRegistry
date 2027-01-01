# ローカル Docker の Firebase 開発環境

Docker Desktop で [ローカル用 Compose 構成](../../src/compose.local-firebase.yml) を使用する。Catalog・Import 用の SQL Server と UserManager 用の Blob Storage は別途用意する。UserManager の業務 DB には同じ Compose プロジェクトの Cosmos DB Emulator を使う。公開ポートはループバックにバインドされ、UI は `http://localhost:8082` で開く。

Firebase Authentication で `localhost` を承認済みドメインに追加し、使う Google / Microsoft プロバイダーを有効にする。ローカル UI は既定の Firebase 認証ドメインとポップアップ認証を使う。`http://127.0.0.1:8082` で開くと、同じパスの `http://localhost:8082` に転送される。ステージングの同一オリジン構成は [OAuth helper の手順](FirebaseOAuthHelper.md) を参照する。

メール・パスワード認証を使う場合は、[開発環境の設定手順](PasswordLoginDev.md#環境別の設定)に沿って `compose.env` と3つの API の env ファイルで有効化する。

## 実行時の設定

リポジトリ直下の Git 管理対象外の `.env` ディレクトリを用意する。設定ファイルには Docker の env-file 形式で、各行に `名前=値` を記述する。資格情報は保護された実行時ファイルに置く。`.env/compose.env` に各設定ファイルのパスと Firebase コンソールの Web アプリ設定を記入する。相対パスの基準は `src/compose.local-firebase.yml` のあるディレクトリ。

```dotenv
MOVIEREGISTRY_COLLECTOR_ENV=../.env/collector.env
MOVIEREGISTRY_REGISTER_ENV=../.env/register.env
MOVIEREGISTRY_USERMANAGER_ENV=../.env/usermanager.env
MOVIEREGISTRY_FIREBASE_CREDENTIAL=../.env/firebase-admin.json
MOVIEREGISTRY_FIREBASE_PROJECT=<FIREBASE_PROJECT_ID>
MOVIEREGISTRY_FIREBASE_API_KEY=<FIREBASE_WEB_API_KEY>
MOVIEREGISTRY_FIREBASE_APP_ID=<FIREBASE_APP_ID>
MOVIEREGISTRY_FIREBASE_AUTH_DOMAIN=<FIREBASE_AUTH_DOMAIN>
```

`collector.env` には Collector 用 SQL Server 接続文字列、内部認可の呼び出し設定と内部カタログの受け入れ設定を記入する。

```dotenv
ConnectionStrings__DefaultConnection=<COLLECTOR_SQL_CONNECTION_STRING>
# Compose の Redis を使う場合のみ、次の行を有効にする。
# ConnectionStrings__Redis=redis:6379
M2MClients__UserAuthorization__TenantId=<TENANT_ID>
M2MClients__UserAuthorization__ClientId=<COLLECTOR_CALLER_ID>
M2MClients__UserAuthorization__ClientSecret=<COLLECTOR_CALLER_SECRET>
M2MClients__UserAuthorization__Scope=api://<USERMANAGER_RESOURCE_ID>/.default
EntraM2M__Instance=https://login.microsoftonline.com/
EntraM2M__TenantId=<TENANT_ID>
EntraM2M__ResourceClientId=<COLLECTOR_RESOURCE_ID>
EntraM2M__Audience=<COLLECTOR_TOKEN_AUDIENCE>
EntraM2M__TokenVersion=<TOKEN_VERSION>
EntraM2M__ValidIssuer=<COLLECTOR_TOKEN_ISSUER>
EntraM2M__RequiredIdtyp=app
EntraM2M__PermissionClientAllowlist__Catalog.Import__0=<REGISTER_CALLER_ID>
EntraM2M__HumanTaskCallerClientIds__0=<REGISTER_CALLER_ID>
M2MClients__ImportTaskAuthorization__TenantId=<TENANT_ID>
M2MClients__ImportTaskAuthorization__ClientId=<COLLECTOR_CALLER_ID>
M2MClients__ImportTaskAuthorization__ClientSecret=<COLLECTOR_CALLER_SECRET>
M2MClients__ImportTaskAuthorization__Scope=api://<REGISTER_RESOURCE_ID>/.default
```

CLI も使う場合は、専用 Client ID を Collector の `EntraM2M__PermissionClientAllowlist__Catalog.Import__1` と `EntraM2M__ServiceTaskCallerClientIds__0` に追加する。

`register.env` には Register 用 SQL Server、TMDB、内部 API の設定を記入する。

```dotenv
ConnectionStrings__DefaultConnection=<REGISTER_SQL_CONNECTION_STRING>
Tmdb__ApiKey=<TMDB_API_KEY>
M2MClients__UserAuthorization__TenantId=<TENANT_ID>
M2MClients__UserAuthorization__ClientId=<REGISTER_CALLER_ID>
M2MClients__UserAuthorization__ClientSecret=<REGISTER_CALLER_SECRET>
M2MClients__UserAuthorization__Scope=api://<USERMANAGER_RESOURCE_ID>/.default
M2MClients__Catalog__TenantId=<TENANT_ID>
M2MClients__Catalog__ClientId=<REGISTER_CALLER_ID>
M2MClients__Catalog__ClientSecret=<REGISTER_CALLER_SECRET>
M2MClients__Catalog__Scope=api://<COLLECTOR_RESOURCE_ID>/.default
EntraM2M__Instance=https://login.microsoftonline.com/
EntraM2M__TenantId=<TENANT_ID>
EntraM2M__ResourceClientId=<REGISTER_RESOURCE_ID>
EntraM2M__Audience=<REGISTER_TOKEN_AUDIENCE>
EntraM2M__TokenVersion=<REGISTER_TOKEN_VERSION>
EntraM2M__ValidIssuer=<REGISTER_TOKEN_ISSUER>
EntraM2M__RequiredIdtyp=app
EntraM2M__PermissionClientAllowlist__ImportTask.Verify__0=<COLLECTOR_CALLER_ID>
```

`usermanager.env` には UserManager 用 SQL Server、Blob Storage と内部認可の受け入れ設定を記入する。

```dotenv
BlobStorage__ConnectionString=<BLOB_CONNECTION_STRING>
EntraM2M__Instance=https://login.microsoftonline.com/
EntraM2M__TenantId=<TENANT_ID>
EntraM2M__ResourceClientId=<USERMANAGER_RESOURCE_ID>
EntraM2M__Audience=<USERMANAGER_TOKEN_AUDIENCE>
EntraM2M__TokenVersion=<TOKEN_VERSION>
EntraM2M__ValidIssuer=<USERMANAGER_TOKEN_ISSUER>
EntraM2M__RequiredIdtyp=app
EntraM2M__PermissionClientAllowlist__UserAuthorization.Check__0=<COLLECTOR_CALLER_ID>
EntraM2M__PermissionClientAllowlist__UserAuthorization.Check__1=<REGISTER_CALLER_ID>
EntraM2M__TaskCallerClientIds__0=<REGISTER_CALLER_ID>
```

Azurite を別のコンテナで起動する場合は、`BlobStorage__ConnectionString` に `DefaultEndpointsProtocol=http` と、アカウント名、キー、Docker ホストから公開した `BlobEndpoint` を含める。エンドポイントの例は `http://host.docker.internal:10000/devstoreaccount1`。

同じ Firebase プロジェクトのサービスアカウント JSON を `.env/firebase-admin.json` に配置する。Entra の application permission と設定値の意味は [設定契約](Configuration.md) を参照する。

内部 API の接続先と開発環境での HTTP 許可は Compose が設定する。各コンテナーの待受ポートは `compose.env` の `COLLECTOR_INTERNAL_PORT`、`REGISTER_INTERNAL_PORT`、`USERMANAGER_INTERNAL_PORT` で変更でき、省略時はいずれも 8080。公開ポートの `COLLECTOR_PORT` などとは独立している。各 API の CORS 許可リストには `UI_PORT` で指定した UI のオリジンも追加される。

Compose を使わず Docker の内部 API に HTTP 接続する場合は、接続先ごとに `M2MClients__<接続先>__BaseUrl` と `M2MClients__<接続先>__AllowLocalDockerHttp=true` を設定する。この許可は Development と Testing だけに適用される。

## 起動と確認

`src/dockerbuild_firebase.ps1` を使う場合は、環境ディレクトリの `compose.env` に `PROJECT_NAME` と必要なポート番号（`COLLECTOR_PORT`、`REGISTER_PORT`、`USERMANAGER_PORT`、`UI_PORT`、`REDIS_PORT`）を指定し、`ui.env` に `VITE_FIREBASE_PROJECT_ID`、`VITE_FIREBASE_API_KEY`、`VITE_FIREBASE_APP_ID`、`VITE_FIREBASE_AUTH_DOMAIN` を指定する。各 API の env ファイルと `firebase-admin.json` も同じディレクトリに置く。Emulator のホストポートは `USERMANAGER_COSMOS_PORT` で変更できる。スクリプトが証明書を取得し、初回は業務 DB とコンテナを作成する。手動起動でポートを変更した場合は OpenSSL にも同じポートを指定する。

```powershell
./src/dockerbuild_firebase.ps1
./src/dockerbuild_firebase.ps1 -EnvironmentDirectory ./.env/secondary -Action Validate
```

`-Action Validate` は起動せずに Compose の構成を検証し、`-Action Down` は対象プロジェクトを停止する。`-WithoutImport` はインポート連携を無効にする。環境を同時に起動する場合は、プロジェクト名、ポート、API の接続先を環境ごとに分ける。

手動で操作する場合は、
リポジトリ直下から次を実行する。

```sh
docker build -f src/CatalogService/CatalogServce.API/Dockerfile -t moviecollector:local-firebase .
docker build -f src/ImportService/MovieRegistry.Import.API/Dockerfile -t movieregister:local-firebase .
docker build -f src/UserManager/UserManager.API/Dockerfile -t usermanager:local-firebase .
docker build -f src/Web/MovieRegistry.Web/Dockerfile.dev -t moviecollector-ui:local-firebase src/Web/MovieRegistry.Web
docker compose --env-file .env/compose.env -f src/compose.local-firebase.yml up -d --wait usermanager-cosmos
openssl s_client -connect localhost:18081 -servername localhost </dev/null 2>/dev/null |
  openssl x509 -out .env/cosmos-emulator.pem
docker compose --env-file .env/compose.env -f src/compose.local-firebase.yml run --rm --no-deps usermanager initialize-cosmos-emulator
docker compose --env-file .env/compose.env -f src/compose.local-firebase.yml up -d
```

既存の `.env` を使う場合は、Collector の `EntraM2M__HumanTaskCallerClientIds__*` と `M2MClients__ImportTaskAuthorization__*`、Register の `EntraM2M__*` を上記の例に沿って追加する。Collector と Register にはそれぞれ専用の caller を設定し、Register 側で Collector 専用 caller に `ImportTask.Verify` を割り当てる。Entra のクライアントシークレットが期限切れの場合は、該当する `ClientSecret` を更新する。

Docker Desktop の `movieregistry-local` プロジェクトに `CatalogService`、`ImportService`、`UserManagerService`、`WebService` が表示される。

- Collector の開発 DB に `LegacyUserDataOwners` がなければ、対象 DB を確認して `collector.env` に `Migrations__RunOnStartup=true` を設定し、Collector を再作成する。追加マイグレーションの内容は [旧所有者対応のスキーマ](LegacyDataOwnerSchema.md) を参照する。
- `collector.env` で `ConnectionStrings__Redis` を省略するか空にすると、Collector は映画詳細などをプロセス内のメモリにキャッシュする。
- Compose の Redis を使う場合は `ConnectionStrings__Redis=redis:6379` を指定し、起動コマンドの `up` の前に `--profile redis` を追加する。起動後は `docker exec movieregistry-redis-local redis-cli ping` で `PONG` を確認できる。
- 既存の Redis を使う場合は、Collector コンテナから到達できる別の接続先を `ConnectionStrings__Redis` に指定する。
- 初期管理者の登録と招待は [移行・保守手順](UserManagerIdentityMaintenance.md) を参照する。
