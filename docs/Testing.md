# Entra に接続しないテスト

本番 UI は `EntraAuthProvider` を使用し、API は引き続き Entra の JWT を検証します。
テストではユーザー情報の生成だけを差し替え、ロールの判定は本番と同じ処理を通します。

## UI

Node.js 24.15.0 以降の 24 系と pnpm 10.22.0 を使用します。
古い Node.js では jsdom / undici の初期化に失敗してテストを開始できません。

```bash
cd src/Web/MovieRegistry.Web
pnpm install --frozen-lockfile
pnpm exec vitest run
pnpm run lint
pnpm run build
```

Entra のクライアント ID・テナント ID や、起動済みの API は不要です。
`AuthProvider` は MSAL を読み込まず、`AuthContextValue` を受け取ります。
テストするコンポーネントを次のように包むと、認証済みユーザーを再現できます。

```tsx
<AuthProvider value={{
  isAuthenticated: true,
  isLoading: false,
  accessToken: 'test-token',
  accountName: 'テストユーザー',
  userId: '00000000-0000-0000-0000-000000000001',
  roles: ['User'],
  login: async () => {},
  logout: async () => {},
  getAccessToken: async () => 'test-token',
}}>
  <ComponentUnderTest />
</AuthProvider>
```

`isAuthenticated: false` で未ログイン、`isLoading: true` で認証の初期化中を再現します。
`roles` には `User`・`Writer`・`Admin` または空配列を指定できます。
同じトークン取得関数が MovieCollector / MovieRegister 向けと UserManager 向けの
両クライアントに登録され、アンマウント時に解除されます。
API のレスポンスや登録済みプロフィールは、各テストで別途用意してください。

## .NET テスト

リポジトリの `global.json` に対応する .NET SDK で、リポジトリ直下から実行します。

```bash
dotnet test MovieCollector.slnx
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

- 認証のみをテスト専用ハンドラーに差し替え、既存の Reader / Writer ポリシーを使用します。
- DB はホストごとに独立したメモリ上の SQLite に差し替えます。
- Redis・Blob Storage の接続設定を空にし、外部 API に接続するバックグラウンド処理を起動しません。
- SQL Server 用の起動時マイグレーションは実行せず、テスト側でスキーマを作成します。
- HTTP クライアントは HTTPS のベース URL を使用し、認証エラーのリダイレクトを追跡しません。

未認証の 401、権限不足の 403、各ロールでの参照、Writer / Admin による登録、
異なる `oid` 間の Wishlist の分離を検証します。
ハンドラーはテストプロジェクト内にあり、通常起動する API では利用できません。
テスト用の文字列を本番のアクセストークンとして受け入れる設定も追加していません。

SQLite の結合テストは SQL Server 固有の動作やマイグレーションを保証しません。
Entra のログイン・JWT 検証自体も、実環境のスモークテストで別途確認します。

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
- UI のテスト用エントリーポイントは `e2e/vite.config.ts` からだけ選択し、本番の MSAL エントリーポイントは変更しません。
- `MovieRegistry.E2EHost` が各 API を WebApplicationFactory で起動し、ブラウザ向け HTTP リクエストを中継します。テスト用認証や制御エンドポイントはこの専用プロジェクトだけに含めます。
- テストごとに 3 API と独立した SQLite DB・キャッシュ・画像ストレージ・インポートキューを生成し、終了時に破棄します。認可ポリシーとユーザー ID の解決は通常の API を通します。
- Entra / Microsoft Graph・TMDB・画像ストレージの外部境界を差し替えます。定期的な外部情報取り込みは停止し、評価・配信情報は DB に固定データを用意します。
- 通常ケースでは自アプリの API 応答をモックしません。障害ケースだけ、該当リクエストに失敗応答を注入します。外部画像など、テストに不要なインターネットアクセスは遮断します。
- 失敗時は HTML レポート・スクリーンショット・トレースを保存します。CI は `.github/workflows/e2e.yml` で実行し、結果を成果物として保存します。

UC と実装の対応、個別実行方法は [E2E の README](../src/Web/MovieRegistry.Web/e2e/README.md) を参照してください。
この構成は SQL Server 固有の動作・マイグレーション、実際の Entra ログイン・JWT 検証、外部サービスの契約を保証しません。
これらは API 結合テストと別の実環境スモークテストで確認します。

