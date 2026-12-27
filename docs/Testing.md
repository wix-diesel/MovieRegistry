# 認証と権限のテスト

公開 UI は `ApplicationAuthProvider` から `FirebaseAuthProvider` を読み込み、公開 API は `FirebaseHuman` で Firebase ID トークンを検証します。
内部 API と登録 CLI のサービス間通信には Entra のクライアント資格情報を使います。
[認可仕様](Authorization.md) と [配置設定](authentication/Configuration.md) も参照してください。

## UI

Node.js 26 系と pnpm 10.22.0 を使用します。

```bash
cd src/Web/MovieRegistry.Web
pnpm install --frozen-lockfile
pnpm exec vitest run
pnpm run lint
pnpm run build
```

Vitest では外部の認証情報や起動済み API は不要です。
[AuthProvider のテスト](../src/Web/MovieRegistry.Web/tests/auth/AuthProvider.test.tsx) のように
`signedOutAuthFields` を展開してユーザー情報と `getIdToken` を設定し、`AuthProvider` の `value` に渡します。
Firebase のセッション復元と切替は [FirebaseAuthProvider のテスト](../src/Web/MovieRegistry.Web/tests/auth/FirebaseAuthProvider.test.tsx) で確認できます。

## .NET テスト

リポジトリの `global.json` に対応する .NET SDK で、リポジトリ直下から実行します。

```bash
dotnet test MovieCollector.slnx
```

### 公開 API と内部 API の認証境界

署名検証とポリシーの対応を確認するには、ローカルのテスト用鍵とテストホストを使う認可スイートを実行します。
`FirebaseHumanAuthenticationTests` と `EntraM2MAuthenticationTests` が両スキームを検証し、
`EndpointAuthorizationTests` が既定構成の経路を[認可対応表](authentication/EndpointAuthorization.md)と照合します。

```bash
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --filter FullyQualifiedName~MovieCollector.Tests.Authorization
```

### CatalogServce.API の HTTP 結合テスト

```bash
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj
```

結合テストだけを実行する場合:

```bash
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --filter FullyQualifiedName~MovieCollector.Tests.Integration
```

`Integration/MovieCollectorApiFactory.cs` が実際の API を TestServer で起動します。

- テスト用の認証情報を専用ハンドラーに転送し、最新権限の照会先とサービス用トークンの取得処理を差し替えます。
- DB はホストごとに独立したメモリ上の SQLite に差し替えます。
- Redis・Blob Storage の接続設定を空にし、外部 API に接続するバックグラウンド処理を起動しません。
- SQL Server 用の起動時マイグレーションは実行せず、テスト側でスキーマを作成します。
- HTTP クライアントは HTTPS のベース URL を使用し、認証エラーのリダイレクトを追跡しません。

未認証の 401、権限不足の 403、各ロールでの参照、Writer / Admin による登録、
異なるユーザー間の Wishlist の分離を検証します。
ハンドラーはテストプロジェクト内にあり、通常起動する API では利用できません。
テスト用の文字列を本番のアクセストークンとして受け入れる設定も追加していません。

SQLite の結合テストは SQL Server 固有の動作やマイグレーションを保証しません。
実際の Firebase ログインと Entra のアプリ権限の割り当ては、別途検証環境で確認します。

## Playwright によるブラウザ E2E

```bash
cd src/Web/MovieRegistry.Web
pnpm install --frozen-lockfile
pnpm exec playwright install --with-deps chromium
pnpm run test:e2e:types
pnpm run test:e2e
```

Playwright が Vite（127.0.0.1:5175）と専用 API ホスト（127.0.0.1:5199）を起動・終了します。
両ポートはテスト実行時に空けてください。既存サーバーは再利用しません。
API ホストのビルドに、リポジトリの `global.json` に対応する .NET SDK が必要です。

- 通常の React 画面・ルーティング・HTTP クライアントと、3 API の実際のコントローラー・サービス・リポジトリを使用します。
- UI のテスト用エントリーポイントは `e2e/vite.config.ts` からだけ選択し、本番の Firebase エントリーポイントは変更しません。
- `MovieRegistry.E2EHost` が各 API を WebApplicationFactory で起動し、ブラウザ向け HTTP リクエストを中継します。テスト用認証や制御エンドポイントはこの専用プロジェクトだけに含めます。
- テストごとに 3 API と独立した SQLite DB・キャッシュ・画像ストレージ・インポートキューを生成し、終了時に破棄します。認可ポリシーとユーザー ID の解決は通常の API を通します。
- 認証サービス・TMDB・画像ストレージの外部境界を差し替えます。定期的な外部情報取り込みは停止し、評価・配信情報は DB に固定データを用意します。
- 通常ケースでは自アプリの API 応答をモックしません。障害ケースだけ、該当リクエストに失敗応答を注入します。外部画像など、テストに不要なインターネットアクセスは遮断します。
- 失敗時は HTML レポート・スクリーンショット・トレースを保存します。CI は `.github/workflows/e2e.yml` で実行し、結果を成果物として保存します。

UC と実装の対応、個別実行方法は [E2E の README](../src/Web/MovieRegistry.Web/e2e/README.md) を参照してください。
この構成は SQL Server 固有の動作・マイグレーション、実際の Firebase ログイン・サービス間通信、外部サービスの契約を保証しません。
これらは API 結合テストと別の実環境スモークテストで確認します。


Firebase SDK のセッション共有と個人データ分離を確認する場合は [Firebase Auth Emulator の手順](../src/Web/MovieRegistry.Web/e2e/README.md#firebase-auth-emulator) を使用します。
