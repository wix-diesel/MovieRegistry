# Firebase・Entra の設定契約

公開 API と UI は Firebase を使う。内部 API と登録 CLI は専用の Entra CCF を使う。旧人間用設定の撤去は [切替後の手順](PostCutoverCleanup.md) を参照する。

## 設定サンプル

`samples/`は自動読取されない参照用ファイル。現行appsettingsや`.env`へそのままコピーして起動しない。
サンプルは認証関連の抜粋であり、DB/Blob/CORS等の既存設定は各配置構成で別途用意する。
`<...>`は運用者が確認する実値の位置、`ClientSecret`の空文字は秘密注入前の状態を示す。
配布環境では切替・監視後に承認された設定を使用する。CLI は `MOVIEREGISTER_` を付けた環境変数で設定を上書きできる。

| コンポーネント | サンプル | 用途 |
|---|---|---|
| Collector API | [collector-api.firebase.contract.json](samples/collector-api.firebase.contract.json) | #571/#572/#575/#581。Firebase受信、カタログM2M受信、UserManager向けCCF |
| Register API | [register-api.firebase.contract.json](samples/register-api.firebase.contract.json) | #571/#575/#581/#595。Firebase受信と二種類の送信CCF。受信M2Mの共用APIを追加しない |
| UserManager API | [usermanager-api.firebase.contract.json](samples/usermanager-api.firebase.contract.json) | #571/#572/#576/#581/#597。Firebase受信、内部照会/任意の保守HTTP、専用SA |
| 登録CLI | [register-cli.m2m.contract.json](samples/register-cli.m2m.contract.json) | #575。既存CCFを維持し、内部カタログへ送信 |
| UI | [ui.firebase.env.example](samples/ui.firebase.env.example) | #589/#594。Viteの公開設定と同一オリジンhelper |
| Entraのresource側定義断片 | [entra-roles.contract.json](samples/entra-roles.contract.json) | #572。Application限定rolesと`idtyp`の要件。直接適用するmanifestではない |

## Firebase / UI / Microsoft OAuth

Spark を維持する。開発検証用の Firebase メール・パスワード認証は明示的に有効にする。設定と運用は [開発環境のメール・パスワード認証](PasswordLoginDev.md) を参照する。
Firebase projectへのCloud Billing紐付けはBlazeへの移行を伴うため、この作業の前提にしない。[F1]

| 設定キー・管理項目 | 値・合格条件 | 設定する場所 |
|---|---|---|
| API共通`Firebase:ProjectId` / `VITE_FIREBASE_PROJECT_ID` | 同じproject ID。project number、Web App ID、Microsoft ClientIdと取り違えない | 三API、UIビルド |
| `Firebase:AllowedProviders` | `google.com`、`microsoft.com` から選択。Azure PROD と有効化した Azure DEV は `google.com` | 三 API |
| `Firebase:EnablePasswordLogin` / `Firebase:PasswordLoginProjectId` | フラグが厳密に `true` かつ許可するプロジェクト ID が `Firebase:ProjectId` と一致した場合に、確認済みメールの `password` を許可 | 三 API |
| `Firebase:ClockSkewSeconds` | 初期値30。Firebase issuer/audienceはProjectIdから固定し、未検証tokenから生成しない | 三API |
| `VITE_FIREBASE_API_KEY` / `VITE_FIREBASE_APP_ID` | FirebaseコンソールのWeb構成。API keyは公開ブラウザー構成であり、サーバーSecretではない | UIビルド |
| `VITE_FIREBASE_AUTH_DOMAIN` | UIのhelperホスト名。scheme/pathを付けない | UIビルド、Firebase Authorized domains |
| UIの三API URL / APIの`Cors:AllowedOrigins` | ステージング専用HTTPS origin。意図するUI originだけを許可 | UIビルド、API配置構成 |
| Google provider | Firebaseコンソールで有効。対象Web OAuth client、同意画面・テスト利用者制限・認可済みURIを確認 | Firebase/Google管理面 |
| Microsoft provider ID | `microsoft.com`。SDKのend-to-end OAuthを利用 | Firebase、UI。Microsoft access tokenを自APIへ送らない |
| Microsoft OAuth Web登録 | Firebase専用の別登録。組織＋個人Microsoftアカウント、`AzureADandPersonalMicrosoftAccount`、tenantは`common`相当 | Entra管理面。既存SPA/M2M登録を流用しない |
| Microsoft OAuth ClientId / Client Secret | FirebaseのMicrosoft providerへ登録。SecretはUI/APIの公開設定へ渡さない | Firebase管理面、運用者の安全な保管先 |
| callback | 最終的に`https://<UI_HOST>/__/auth/handler`をWeb redirect URIへ登録。コンソール表示URI・実際のOAuth要求と照合 | Microsoft Web登録、Google OAuth設定、Firebase |

既定の`https://<PROJECT_ID>.firebaseapp.com/__/auth/handler`と、同一オリジン化後のURIを混同しない。
必要な移行期間のURIを明示し、不要な旧URIの削除は動作確認後の別作業とする。
MicrosoftはGraphの追加データ権限を要求せず、signinの基本情報だけを利用する。[F2]

配布用 nginx イメージは、`/__/auth/`と`/__/firebase/init.json`のGET/POSTをビルド時に確定した`https://<PROJECT_ID>.firebaseapp.com`へ転送する。
同一オリジンの設定手順と実機確認は [OAuth helper の運用手順](FirebaseOAuthHelper.md) を参照。[F3]
組織の同意制限/Conditional AccessでMicrosoftログインできない場合は管理者確認を要し、認可の迂回で解消しない。
同じメールの別UIDを統合しない。Email/verifiedだけでは招待済み・Activeにしない。

### UI の開発時確認

1. `src/Web/MovieRegistry.Web/.env.development.local` に、検証用 Firebase プロジェクトの Web 構成をサンプルのキーで設定しを指定する。開発サーバーのホストを Firebase の Authorized domains に追加し、Google と Microsoft の両プロバイダーを有効にする。開発環境で Firebase の既定の helper を使う場合、`VITE_FIREBASE_AUTH_DOMAIN` は検証プロジェクトの `<PROJECT_ID>.firebaseapp.com` を指定する。
2. `src/Web/MovieRegistry.Web` で `pnpm install --frozen-lockfile` と `pnpm dev` を実行し、同じブラウザープロファイルの二つのタブで `/login` を開く。Google と Microsoft を順番に選び、リダイレクトから戻ったときにログイン状態が復元され、ログアウトが両タブに反映されることを確認する。招待前のテスト利用者には利用権限が未割当と表示される。
3. SDK をテスト用の応答に差し替えた確認は `pnpm exec vitest run tests/auth/FirebaseAuthProvider.test.tsx` で再現できる。

Firebase の初期化・ログインに失敗した場合は画面にエラーを表示する。配布ビルドの公開設定は起動時に同一 HTTPS オリジンと照合する。

## M2M: audience・version・callerの契約

| 送信元→受信先 | Scope（取得時） | 検証audience | Application permission / caller制約 |
|---|---|---|---|
| Register→Collector | `<COLLECTOR_APP_ID_URI>/.default` | `<COLLECTOR_AUDIENCE_FROM_TOKEN>` | `Catalog.Import`＋Register専用caller。Human task contextと最新照会を必須にする |
| CLI→Collector | 同上 | 同上 | `Catalog.Import`＋CLI caller。個人データを扱わないService task |
| Collector→Register | `<REGISTER_APP_ID_URI>/.default` | `<REGISTER_AUDIENCE_FROM_TOKEN>` | `ImportTask.Verify`＋Collector 専用 caller。処理中の人間タスクを照会 |
| Collector→UserManager | `<USERMANAGER_APP_ID_URI>/.default` | `<USERMANAGER_AUDIENCE_FROM_TOKEN>` | `UserAuthorization.Check`＋Collector caller |
| Register→UserManager | 同上 | 同上 | `UserAuthorization.Check`＋Register caller。`check-task`はRegister専用 |
| 保守caller→UserManager | 同上 | 同上 | HTTP再同期を公開する場合のみ`Claims.Reconcile`＋専用caller |

`Scope`と`aud`は同じ文字列とは限らない。`/.default`は対象resourceのApplication ID URIに付ける。[M1]
v2 access tokenの`aud`はAPIのClientId（GUID）、v1はClientIdまたはresource URIとなるため、**実tokenの値を一値に固定**する。
APIごとにmanifestの`api.requestedAccessTokenVersion`と実tokenの`ver`を照合し、現行versionを維持する。nullはv1相当。
v2 token endpointを呼ぶこと自体ではaccess tokenがv2になるとは限らない。[M2][M3]

| 設定 | 必須検証 |
|---|---|
| `EntraM2M:Instance/TenantId` | 固定の許可tenant。人間OAuthの`common`/organizationsを使わない |
| `EntraM2M:ResourceClientId/Audience/TokenVersion/ValidIssuer` | resourceのClientIdと実際の`aud/ver/iss`を別々に記入。v1 issuer例`https://sts.windows.net/<TENANT_ID>/`、v2例`https://login.microsoftonline.com/<TENANT_ID>/v2.0`。例から実値を推測しない |
| `EntraM2M:RequiredIdtyp` | `app`。resource側optional access-token claimに`idtyp`を要求。`scp`欠落だけでapp-onlyと判断しない |
| `EntraM2M:PermissionClientAllowlist` | permission値ごとのcaller ClientId配列。`roles`＋callerの両方を検査。空配列は拒否であり全許可ではない |
| `EntraM2M:HumanTaskCallerClientIds` | Collector側のRegister専用caller。Catalog.Importのallowlistの部分集合。タスクと実行権の参照を必須にする |
| `EntraM2M:ServiceTaskCallerClientIds` | Collector 側の CLI 等の caller。人間タスク用と重複せず、両方で Catalog.Import の allowlist を網羅する |
| `EntraM2M:TaskCallerClientIds` | UserManager側の`check-task`専用caller。UserAuthorization.Checkのallowlistの部分集合 |
| `M2MClients:{Catalog,UserAuthorization,ImportTaskAuthorization}` | `BaseUrl/Instance/TenantId/ClientId/ClientSecret/Scope`を対象resource別に保持。token cacheも対象scopeを区別 |

v1のcallerは`appid`、v2は`azp`とmanifestのcaller appIdを照合する。service principal object IDやAPI resourceのClientIdとは区別する。[M2]
全操作で署名・期限・issuer・audience・固定tenant・`idtyp=app`・`scp`なし・permission・callerを検査する契約。
M2Mの`oid`を個人UserIdにせず、人間のUser/Writer/AdminをM2M permissionとして使わない。
rolesは`allowedMemberTypes=["Application"]`で定義し、clientのApplication permissionsと管理者同意/実際のappRoleAssignmentを照合する。[M1][M4]
resource側の`idtyp`追加やrole割当は将来の担当者作業。既存appRoles配列をサンプルで上書きして旧定義・IDを消さない。

RegisterとCLIが同一ClientIdなら、Secretを分けてもtokenの`appid/azp`からバイナリを識別できない。
`check-task`/Human task経路を有効化する前にRegister専用のapp identityと割当・allowlistを用意し、CLI identityを保全する。
HTTPヘッダーのサービス名や自己申告actorは分離の証拠にならない。
サンプルの`Claims.Reconcile` allowlistは空で閉じている。Jobが同期UseCaseを直接呼ぶ初期構成では保守HTTPもcaller登録も不要。

### 内部の最新権限照会

UserManager は `FirebaseAdmin:Enabled=true` と `InternalAuthorization:Enabled=true` を明示した場合に照会ルートを登録する。
呼出し側は `AddUserAuthorizationClient` を明示登録し、`M2MClients:UserAuthorization:BaseUrl` に `https://<UserManager host>/internal/v1/authorization/` を指定する。

| 経路 | JSON の項目 | 固定 action と必要ロール |
|---|---|---|
| `POST /internal/v1/authorization/check` | `userToken`、`action` | `catalog.write` と `import.submit` は Writer 以上。 `personal.bulk` は User 以上 |
| `POST /internal/v1/authorization/check-task` | `taskId`、`actorId`、`version`、`action` | `import.execute` は Writer 以上。Register 専用 caller を要求 |

タスク照会では、Register が永続化した人間タスクから `taskId`、内部 `actorId`、受付時 `version` を読み出す。
UserManager はその actor の現在の DB 状態・有効 UID・Firebase アカウントの停止状態を照合する。タスクと actor の対応は、タスクを所有する Register が担保する。
UserManager のロール・停止・失効操作に伴う version 更新で既存タスクを拒否する。Firebase の refresh token だけを管理プレーンで失効した場合、保存済みタスクには元セッションの認証時刻がないため、その失効はタスクの取消にならない。

両経路の要求本文は UTF-8 JSON で最大 16 KiB。サーバーの本文読込・照会に 6 秒、クライアントの CCF 取得・HTTP 応答に 8 秒の上限を設ける。
`200` の応答は `allowed / reason / currentVersion / decisionId` で、許可時は `reason=allowed` と検証済み version、権限拒否時は `reason=denied` と null version を返す。
UserManager で `Documents:EnforcementEnabled=true` の場合、`check` は Firebase トークンと最新の権限の照合を通過した本人について、`check-documents` と同じ文書判定を行う。この設定の既定値は `false`。受付済みタスクの `check-task` は現在の実行権を照合する。
文書対応が必要な場合は `200` で `allowed=false / reason=document_action_required / currentVersion=null` を返す。文書判定ができない場合は `503` で問題コード `documents_unavailable` を返し、最新権限を確認できない場合は `503` で `authorization_unavailable` を返す。
クライアントは拒否を 403 相当、`401 invalid_user_token` を 401 相当、検証不能・サービス認証エラー・HTTP 障害を 503 相当として扱う。呼出し側は文書未対応を `Decision.Reason`、文書判定不能を `ProblemCode` で確認できる。
照会応答には `Cache-Control: no-store`、503 には `Retry-After: 60` を付ける。許可結果のキャッシュや自動再試行は行わない。

Register は `MovieRegisterApi:UseInternalCatalog=true` の場合に内部照会を登録する。
`POST /internal/v1/import-authorization/check` は Collector 専用 CCF と `ImportTask.Verify` を要求する。
`M2MClients:ImportTaskAuthorization:BaseUrl` は `https://<Register host>/internal/v1/import-authorization/` を指定する。
タスクと実行権は `X-MovieRegistry-Task-Context` で受け取り、本文なしで照会する。応答は 204/403/503 で、依頼者情報は返さない。

## SA・Secretの保存と更新

| 資格情報 | 後続契約・注入先 | 保存先・所有範囲 |
|---|---|---|
| Microsoft OAuth Web Secret | FirebaseのMicrosoft provider設定。VITEやAPIのM2M節には入れない | 運用者の保管先＋Firebase。key ID/期限/更新日だけを台帳へ |
| 各callerのEntra CCF Secret | APIは`M2MClients__Catalog__ClientSecret` / `M2MClients__UserAuthorization__ClientSecret` / `M2MClients__ImportTaskAuthorization__ClientSecret`。CLIは`MOVIEREGISTER_M2MClients__Catalog__ClientSecret` | 各サービスだけが読むACA secretまたは既存Key Vault参照。CLIはローカル秘密ストア/保護された環境変数 |
| Firebase Admin SAキー | UserManagerだけ。`FirebaseAdmin:Enabled=true` を明示する。`CredentialSource=ServiceAccountFile`、`CredentialFile`にread-only secret volumeの絶対パス | 既存Key VaultがあればACAの参照を利用、なければ限定ACA secret。アプリはvolumeのファイルだけを読む。新しい固定費を前提にしない |

SAはUserManager専用、対象Firebase projectへの`firebaseauth.users.get`と`firebaseauth.users.update`を基本とするcustom IAM role候補。
既存の広いAdmin SDK service-agent roleをそのまま実行主体へ付けない。get/Claims更新/disable/revoke/read-backをPoCで検証し、必要権限を操作別に確定する。
未確認の不足権限をOwner/Editor/Firebase Admin丸ごとの付与で解消しない。ユーザー作成/削除、config変更、custom token署名は範囲外。[G1][G2]
キーの`project_id`とFirebase:ProjectId、SA identity、対象projectのIAM bindingを運用者が照合する。private_keyは表示・記録しない。
キーの実値はGit、通常appsettings、VITE、build args、Docker layer、Issue/PR/CIログへ入れない。

更新手順は[ステージング確認手順](StagingChecklist.md)のR1/R2。OAuth Secretは期限30日前/7日前、SAキーは90日を初期の運用目安とし、製品の強制期限とは区別する。
WIFはACA→Google→Firebaseの実動作と課金分離が未検証。Spark維持の別project PoCが成立するまで初期のSAキー方式を置き換えない。

## 一次資料

以下は仕様の根拠であり、実プロジェクトを確認した証拠ではない。参照日: 2026-11-17（日本時間）。

- [F1 Firebase pricing plans](https://firebase.google.com/docs/projects/billing/firebase-pricing-plans)
- [F2 Microsoft provider](https://firebase.google.com/docs/auth/web/microsoft-oauth)
- [F3 redirectの同一オリジンproxy](https://firebase.google.com/docs/auth/web/redirect-best-practices)
- [M1 Entra client credentials](https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-client-creds-grant-flow)
- [M2 access token claims](https://learn.microsoft.com/en-us/entra/identity-platform/access-token-claims-reference)
- [M3 resourceのrequestedAccessTokenVersion](https://learn.microsoft.com/en-us/graph/api/resources/apiapplication?view=graph-rest-1.0)
- [M4 appRoleのallowedMemberTypes](https://learn.microsoft.com/en-us/graph/api/resources/approle?view=graph-rest-1.0)
- [G1 Firebase Authentication IAM permissions](https://docs.cloud.google.com/iam/docs/roles-permissions/firebaseauth)
- [G2 Admin SDKのserver credential](https://firebase.google.com/docs/admin/setup)

## Register / CLI の送信 CCF（作業11）

Register は `MovieRegisterApi:UseInternalCatalog=true` のときに `M2MClients:Catalog` を使用する。登録 CLI は常に同じ節から専用 CCF の設定を読む。
`Catalog` / 将来の `UserAuthorization` ごとに named HTTP client と keyed singleton の MSAL provider を作る。
送信設定の詳細と再現は [RegisterM2MClient.md](RegisterM2MClient.md) を参照。
既定の `UseInternalCatalog=false` は本番切替前の従来経路を維持するための明示設定であり、
HTTP エラーや token 取得失敗による自動切替ではない。
