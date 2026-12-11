# EntraM2M 認証と Application 専用ポリシー

対象: #572。[採用設計](AdoptedDesign-20261115.md) B3 / B9 の共通認証・認可を実装する。
依存 #566 / PR #603（merge `9fb332f675285acc73fc39328e6eb754bc485041`）、
#571 / PR #608（merge `7cf6779db78b8e0cb4874b83bcf705db7b62c5e3`）はマージ済みと確認した。
実装基準 main: `7cf6779db78b8e0cb4874b83bcf705db7b62c5e3`。

## 登録と有効化範囲

`AddEntraM2MAuthentication(configuration)` は Microsoft.Identity.Web を名前付き `EntraM2M` として再利用する。
明示的に登録した host では、既定認可・FallbackPolicy を拒否へ設定する。既定の認証 scheme 自体は変更しない。
送信 CCF の資格情報・登録と MSAL キャッシュを維持する。
Collector の内部カタログと UserManager の内部照会は、それぞれ明示設定で受信認証を登録する。

```csharp
// 開発・テスト用 host でのみ明示登録する。
builder.Services.AddFirebaseHumanAuthentication(builder.Configuration);
builder.Services.AddEntraM2MAuthentication(builder.Configuration);
app.MapGet("/catalog-test", () => Results.Ok())
    .RequireAuthorization(EntraM2MDefaults.CatalogImportPolicy);
```

| 設定 | 登録時の条件 |
|---|---|
| Instance | `https://login.microsoftonline.com/`。現契約は Microsoft 公開クラウド限定 |
| TenantId / ResourceClientId | 非空の GUID。common / organizations / placeholder を拒否 |
| Audience | 実トークンで確認した単一文字列。空白・placeholder 不可。scope と混同しない |
| TokenVersion / ValidIssuer | `1.0` は `https://sts.windows.net/<tenant>/`、`2.0` は `https://login.microsoftonline.com/<tenant>/v2.0` に完全一致 |
| RequiredIdtyp | `app` のみ |
| PermissionClientAllowlist | 下表の permission ごとの caller ClientId 配列。未知 permission / 不正 GUID を拒否。欠落や空集合は拒否 |

[Collector](samples/collector-api.firebase.contract.json) / [UserManager](samples/usermanager-api.firebase.contract.json) サンプルの `EntraM2M` 節が契約。
`TaskCallerClientIds` は `UserAuthorization.Check` の allowlist の部分集合として検証し、空集合ならタスク照会を拒否する。
Collector の内部カタログでは `HumanTaskCallerClientIds` と `ServiceTaskCallerClientIds` で全 caller を分類する。接続先別の送信設定は [設定契約](Configuration.md) を参照。
API ごとの audience、manifest、Application 限定割当、Register 専用 identity の実確認は[ステージング確認表](StagingChecklist.md)の gate とする。

## 認証・認可境界

固定 tenant/version の Microsoft OIDC metadata/JWKS を使用し、RS256 の署名、固定 issuer/audience、exp/nbf を本番 JwtBearer で検証する。
ClockSkew は 30 秒。inbound mapping、token 保存、challenge の詳細は無効。
署名検証後の元 JSON で issuer/audience の単一文字列、tid、ver、`idtyp=app`、`scp` が存在しないこと、
v1 の `appid` / v2 の `azp` が非空 GUID であること、`roles` が非空文字列配列であることを検査する。トップレベルの重複キーも拒否する。

| ポリシー | ApplicationPermissions 定数 / token の roles | 追加条件 |
|---|---|---|
| M2MCatalogImport | CatalogImport / `Catalog.Import` | 同 permission の caller allowlist |
| M2MAccessCheck | UserAuthorizationCheck / `UserAuthorization.Check` | 同 permission の caller allowlist |
| M2MTaskAccessCheck | UserAuthorizationCheck / `UserAuthorization.Check` | 同 permission の allowlist と Register 専用 `TaskCallerClientIds` の両方 |
| M2MClaimsReconcile | ClaimsReconcile / `Claims.Reconcile` | 同 permission の保守 caller allowlist |

permission は専用 handler で検査し、人間用 `AppRoles` / `IsInRole` の権限には変換しない。旧 `Admin` / `Writer` だけでは許可しない。
M2M の oid を個人 UserId に解釈しない。
FirebaseHuman の基本ポリシーと M2M ポリシーは、単一の自身の identity だけを許可する。
両系統のポリシーを重ねた場合や複数 identity の合成も拒否する。正常な Entra token でも Firebase 限定経路へ fallback しない。

| 状態 | 結果 |
|---|---|
| 未認証、不正署名/issuer/audience/tenant/version/型、delegated token | 401 |
| 正常 app-only token だが permission / caller 不一致、allowlist が空 | 403 |
| 正常 token でも policy 未指定、既定 policy、Firebase/M2M policy の併記 | 拒否 |

人間用の最新 Admin 判定は後続タスク。テストの人間管理経路は FirebaseHuman の既存 Reader と Admin claim を組み合わせて境界だけを確認する。

## 再現手順・実環境の未確認事項

.NET SDK 10.0.400、Release:

```sh
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false --filter FullyQualifiedName~EntraM2MAuthenticationTests
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false
dotnet test tests/MovieRegister.Tests/MovieRegister.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false
```

独立生成する署名鍵と HTTP transport だけを差し替え、Microsoft.Identity.Web の登録、本番 JwtBearer、OIDC/JWKS 読込、署名・クレーム検証、permission handler、policy を通す。
実 Secret・生 token・個人データは使用しない。検証結果は PR 本文へ記載する。
実 Entra/Firebase token、manifest/権限割当、実 OAuth・実 ACA は未確認。SQL Server 必須テストのスキップも成功扱いしない。

API ルート・CLI 呼出先の切替（#573–#575）、委任・最新認可、クラウド登録変更、既存 M2M 登録の削除は対象外。
戻す場合は新 M2M policy の利用を止め、未有効の追加実装を revert する。既存 CCF の登録・資格情報・cache を削除しない。
