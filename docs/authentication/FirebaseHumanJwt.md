# FirebaseHuman JWT 検証

対象: #571。採用設計の B3 / C3 を実装する。
依存 #565 は PR #602（merge commit `2fb4aee7f4380b8ae9672727f5b4fe2f43ad1d5c`）でマージ済み。
実装基準 main: `f18585db7292d56644fb440617aa7de2b41903e3`。

## 登録と有効化範囲

共通の `AddFirebaseHumanAuthentication(configuration)` を明示的に呼ぶと、名前付き `FirebaseHuman` と
基本ポリシー `FirebaseSignedIn` / `HumanReader` を追加する。既定 scheme、既存の Reader / Writer / Admin、Entra 登録は変更しない。
Collector の開発・テスト環境では `Authentication:Mode=Firebase` と `Firebase:ProjectId` を設定すると、閲覧と単件個人操作を検証できる。通常閲覧は `HumanReader`、単件個人更新は `HumanPersonalWrite` を使用する。移行済みデータを使う場合は [ID 対応の確認手順](IdentityMigrationCli.md) に従う。本番切替は #600 の gate 後に行う。

```csharp
// 開発・テスト用 host で明示的に登録する。
builder.Services.AddFirebaseHumanAuthentication(builder.Configuration);
app.MapGet("/signed-in", () => Results.Ok())
    .RequireAuthorization(FirebaseHumanDefaults.SignedInPolicy);
```

| 設定 | 登録時の条件 |
|---|---|
| `Firebase:ProjectId` | 必須。英数字とハイフンのみ。issuer と audience を固定し、トークンから取得先を作らない |
| `Firebase:AllowedProviders` | Google / Microsoft だけからなる非空配列。未指定時は両者、指定時は配列を置換 |
| `Firebase:EnablePasswordLogin` / `Firebase:PasswordLoginProjectId` | 開発検証用。フラグが `true` でプロジェクト ID が一致した場合に、`email_verified` が JSON の `true` である `password` トークンを許可 |
| `Firebase:ClockSkewSeconds` | 未指定時も 30。30 以外は拒否 |

設定例は既存の [Collector サンプル](samples/collector-api.firebase.contract.json)の Firebase 節を使う。
資格情報、Admin SDK、独自 JWT、エミュレーターの署名検証特例は不要。

## 署名とクレームの検査

本番 `JwtBearerHandler` から非同期 `JsonWebTokenHandler` を呼び、署名検証をライブラリへ委譲する。
RS256、非空 kid、固定 issuer、project audience 一値、署名、exp、任意の nbf を検証する。
要求ごとに検証パラメーターを clone し、共有 options の署名鍵を書き換えない。
署名検証後、元 JSON で次の型・値と重複プロパティを検査する。

- sub: 非空文字列、128 文字以内。
- exp / iat / auth_time: 非負の整数秒。exp は期限内、iat / auth_time は未来 30 秒以内。iat は exp より前、auth_time は iat + 30 秒以内。
- firebase.sign_in_provider: 設定で許可した Google / Microsoft。
- role: 存在すれば User / Writer / Admin の一値。
- app_user_id: 存在すれば空でない GUID。
- claims_version: 存在すれば JSON number の正整数、最大 9,007,199,254,740,991。
- nbf: 存在すれば非負の整数秒。exp との逆転や許容差を超える未来時刻を拒否する。

ヘッダー・payload 内の重複キー、role / aud の配列、alg=none、custom token を拒否する。
`MapInboundClaims=false`、`NameClaimType=sub`、`RoleClaimType=role`、トークン保存なし。
メールや Entra OID からの補完、別 scheme のクレームのコピーは行わない。

| ポリシー | 条件 |
|---|---|
| FirebaseSignedIn | FirebaseHuman の認証済み。未招待でアプリ用クレームが欠落していても可 |
| HumanReader | 上記に加え role / app_user_id / claims_version がすべて存在する |

Active / UID 紐付け / 最新 version / 失効確認、重要操作の最新認可、所有者検証は後続タスク。
本ポリシーだけで重要操作を公開しない。
#572 の [M2M 境界](EntraM2M.md)で、両ポリシーに単一 FirebaseHuman identity の条件を追加した。
M2M identity や人間/M2M ポリシーの併記から権限を合成しない。

## 公開鍵キャッシュと障害

取得先は次の固定 URL だけ。トークンの jku / x5u / issuer を取得先にせず、HTTP redirect も追わない。

`https://www.googleapis.com/robot/v1/metadata/x509/securetoken@system.gserviceaccount.com`

DI singleton のキャッシュと HttpClientFactory をプロセス内の要求間で共有する。
Cache-Control max-age から Age / Date による経過時間を差し引き、期限切れの鍵は使用しない。
未知 kid の更新は全 kid 共通で最短 60 秒、single-flight。失敗後の再試行も同じ間隔で抑制する。
正常な短い max-age の期限更新は未知 kid 用制限と分け、期限どおり再取得する。
有効な鍵集合と期限は、変更しない一つのスナップショットとして公開する。既知鍵は更新用セマフォを取得せず参照でき、HTTP 更新の完了を待たない。
更新中や更新失敗後も有効期限内の既知鍵は利用可能だが、更新中に期限が切れた鍵は利用しない。未知 kid ごとの無制限な状態は保持しない。

HTTP timeout は 5 秒、鍵応答は 128 KiB / 最大 16 鍵、JWT は 16 KiB に制限する。
max-age がない応答、no-store / no-cache、期限切れ応答、壊れた JSON / 証明書、非 RSA / 2048 bit 未満の鍵は取得障害として拒否する。

| 状態 | HTTP |
|---|---|
| トークン不正、正常な鍵取得後も未知 kid | 401、詳細なしの Bearer challenge |
| 認証済みだがアプリ用クレームが不足 | HumanReader は 403 |
| 起動直後・期限切れ・未知 kid の鍵取得障害 | 503、Retry-After: 60。別 scheme へ fallback しない |

元トークンや個人クレームを含み得るライブラリ例外を汎用の認証失敗へ置換し、challenge の詳細も無効化する。
実運用でも Authorization ヘッダーや userToken を追加でログ出力しない。

## 再現手順と確認範囲

.NET SDK 10.0.400:

```sh
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false --filter FullyQualifiedName~FirebaseHumanAuthenticationTests
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release -m:1 -nr:false -p:UseSharedCompilation=false
```

ローカル確認結果: Firebase 対象 92 件成功、MovieCollector 全体 899 件成功 / SQL Server 必須 1 件スキップ、UserManager は初回実装時に 106 件成功 / SQL Server 必須 22 件スキップ。
SQL 接続がないためのスキップを成功扱いしない。
レビュー対応では取得待機中の既知鍵認証（更新成功・失敗の両方）と、更新中に期限が切れたキャッシュの拒否を追加した。修正前は前者の 2 件がタイムアウトし、修正後は全体テストで成功することを確認した。

テスト鍵は実行中に独立生成し、秘密鍵や生トークンをファイル・ログへ出力しない。
HTTP transport と時計だけを差し替え、本番登録・JwtBearer・署名検証・クレーム処理・ポリシーをそのまま使用する。
正常系、改ざん、別 project / issuer / aud、期限切れ、未来時刻、無署名、custom token、型不正・重複、未招待、固定 URL、並列更新・制限、キャッシュ期限、取得障害・復旧、ログ秘匿を確認する。
実 Firebase の公開鍵取得・OAuth・実トークン・実 ACA・鍵交代の実環境検証は未実施。

## 戻し方

未有効な登録メソッドと追加実装・テスト・文書を revert する。
既存 API の認証、DB、クラウド設定は変更しない。切替後の旧 scheme 自動 fallback は追加しない。
