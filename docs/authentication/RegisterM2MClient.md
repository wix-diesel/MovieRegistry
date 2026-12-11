# Register / CLI の Entra CCF クライアント（作業 11）

Issue #575。依存 #566 は PR #603（merge `9fb332f675285acc73fc39328e6eb754bc485041`）、#573 は PR #610（merge `630a5dcc715ff3b7a0ee06fdb3e09f8a5ffea722`）、
#574 は PR #611（merge `121839a98644483d46d9801f25c92f0b055caa31`）でマージ済み。
実装時の main は `121839a98644483d46d9801f25c92f0b055caa31`。

## 設定と移行 gate

Register API と CLI は同じ `AddMovieRegisterCatalogClient` を使う。既存 orchestrator・共有応答 DTO・
映画入力 DTO を再利用し、内部経路に未知フィールドを送らないようシリーズ入力を共有属性に限定する。
人物の未指定 Gender / Biography は内部契約の Unknown / 空文字にそろえる。

| 設定 | 動作 |
|---|---|
| `MovieRegisterApi:UseInternalCatalog=true` | Register API の内部経路を有効にする。`M2MClients:Catalog` を必須として `/internal/v1/catalog/` を使用 |
| `M2MClients:Catalog:BaseUrl` | `https://<collector>/internal/v1/catalog/`。末尾 `/` は補完。開発・検証時の loopback に限り HTTP 可 |
| `M2MClients:Catalog:Instance/TenantId/ClientId/ClientSecret/Scope` | 固定 tenant、caller の ClientId と Secret、Collector resource 一つの `/.default`。TenantId / ClientId は GUID |
| `M2MClients:Catalog:Enabled` | 既定 true。false を全環境で起動時拒否 |

CLI と Register API はそれぞれ専用の送信資格情報を使う。CLI は起動時に `M2MClients:Catalog` を検証する。設定例は [Register API](samples/register-api.firebase.contract.json) と [Collector API](samples/collector-api.firebase.contract.json)、実行時の動作は [内部カタログ契約](InternalCatalog.md) を参照する。CLI は専用の Service caller で同じカタログを利用する。
本番への配備時は従来 CCF を明示的に有効にしておく。

送信先名ごとに named HTTP client と keyed singleton の `EntraIdTokenProvider` を登録する。
`Catalog`、`UserAuthorization`、`ImportTaskAuthorization` は authority・資格情報・scope と MSAL cache を送信先ごとに設定する。
`AcquireTokenForClient` と MSAL 内部キャッシュを継続し、手製の token キャッシュや UI への token 返却機能は追加しない。
caller が同一 ClientId なら Register / CLI 自体の識別はできないため、[Configuration.md](Configuration.md) の分離条件を維持する。

空の資格情報、複数 resource の scope、delegated scope、不正 URL を起動時に拒否する。
Bearer は登録した origin・path 配下にだけ付与する。HTTP 自動 redirect と Cookie を無効化し、
token の取得失敗・空 token・HTTP 401/403/503 で匿名送信や公開 URL への自動 fallback を行わない。
scope と実 token の audience の対応は実 Entra manifest / token で確認する。token の検証は受信 API の責務とし、
送信側が未検証の JWT をデコードした結果で認可しない。

## 開発・検証での再現

1. Collector 側を Development / Testing にし、[InternalCatalog.md](InternalCatalog.md) の `InternalCatalog:Enabled=true` と EntraM2M を設定する。
2. CLI は [register-cli.m2m.contract.json](samples/register-cli.m2m.contract.json)、Register API は [register-api.m2m.contract.json](samples/register-api.m2m.contract.json) を追加設定として使用する。
   プレースホルダーを確認済みの tenant / caller / resource に置き換え、Secret はサンプルに記入しない。
3. API は `M2MClients__Catalog__ClientSecret`、CLI は `MOVIEREGISTER_M2MClients__Catalog__ClientSecret` で Secret を注入する。
   CLI は `DOTNET_ENVIRONMENT=Development` とし、サンプルの他項目も `MOVIEREGISTER_` 付き環境変数等で渡す。
   API は従来の受信認証と接続文字列も維持する。
4. TMDB 設定を渡して CLI の単件登録・再登録時の更新と `ImageRegistration:Mode=Upload` を確認する。
   実行例は `dotnet run --project src/ImportService/MovieRegister.CLI -- --provider tmdb --id <FIXTURE_ID>`。
   実データではなく削除可能な検証カタログを使用する。M2M token / Secret をコンソールや UI に出力しない。
5. scope を UserManager 側へ変えると Collector が 401、permission / caller 不足は 403 を返すことを確認する。
   Secret 欠落・認証無効・本番の内部 gate は起動時拒否。期限切れ Secret は Entra の取得失敗として停止し、無認証へ切り替わらない。

自動検証:

```sh
dotnet test tests/MovieRegister.Tests/MovieRegister.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false --filter FullyQualifiedName~InternalCatalogTests
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
```

`RegisterClientCanUseInternalCatalogOverHttp` は Program と共通の送信 DI / HttpClient / Bearer handler から、
実 Collector Program / JWT 署名・audience 検証 / Controller / Service / SQLite / ローカル画像保存まで通す。
OIDC transport と token 取得だけを fixture に置換する。全クライアント操作、404、登録後の参照・更新・画像保存、
シリーズの余分なフィールド除外と人物の未指定値を検査する。別 audience の署名 token は 401 で拒否し、保存しない。
MSAL のテストは実 `AcquireTokenForClient` を使い、token endpoint の HTTP transport だけを置換し、
二つの resource の scope・CCF form・キャッシュ再利用を検査する。
実 loopback Kestrel では既定 HTTP transport の Bearer 付与と redirect 非追従も確認する。

今回の Release 検証結果は MovieRegister **218 件成功**、MovieCollector **1083 件成功・SQL Server 必須 1 件スキップ**、失敗 0。
CLI DLL の `--help` 成功と、本番無認証・本番内部モード・Secret 欠落の起動拒否も実行確認した。

実 Entra token / manifest / 同意 / Secret の失効、実 TMDB・SQL Server・ACA、CLI / Register の実クラウド通信は未検証。
本番切替、招待、人間ログイン、依頼者の最新認可 / Human task context（#595 / #596）、
クラウド設定変更と Secret のコミットは対象外。自動検証をこれらの成功扱いにしない。

## 戻し方

障害時は [maintenance と差分保全](CutoverRunbook.md#5-障害時の-maintenance-と差分の保全) を実施する。
内部 API の失敗を理由に自動で戻す実装はない。切替後は全体の移行復旧手順に従い、無認証 fallback を行わない。
必要なら本 PR を revert する。DB schema・登録済みカタログ・画像・個人データ・既存 CCF identity は削除しない。
