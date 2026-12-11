# UserManagerのFirebase管理SDK

対象: #576（親 #564、採用設計 B12）。初期方式はUserManager専用SAのJSONキー。
#566 / PR #603（merge `9fb332f675285acc73fc39328e6eb754bc485041`）と
#567 / PR #604（merge `bc0498c50e19e5981db174e566c7cb9cdbc679e6`）はマージ済み。
着手時mainは `121839a98644483d46d9801f25c92f0b055caa31`。

## 範囲と有効化

`IFirebaseUserAdmin` はUserManager内の管理操作境界。招待承認、ユーザー管理と Claims 同期から利用する。
FirebaseAdminパッケージを直接参照するのはUserManager.APIだけ。既存M2Mや受信認証、DB schemaの変更はない。

| キー | 契約 |
|---|---|
| `FirebaseAdmin:Enabled` | 既定 false。運用構成で明示的に有効化する |
| `Firebase:ProjectId` | 有効化時必須。明示された6〜30文字のGoogle project ID。JSONのproject_idと一致が必要 |
| `FirebaseAdmin:CredentialSource` | 有効化時は `ServiceAccountFile` だけ。ADCやWIFへの自動fallbackなし |
| `FirebaseAdmin:CredentialFile` | 有効化時必須の絶対パス。リポジトリ外のread-only secret volumeへ注入したSA JSONを指定 |
| `FIREBASE_AUTH_EMULATOR_HOST` | プロセス環境変数と構成プロバイダーの両方で拒否。空以外は無効時を含め全環境で起動拒否 |
| `Firebase:EmulatorHost` / `FirebaseAdmin:EmulatorHost` | 同じく拒否。このPRはEmulatorモードを追加しない |

`FirebaseAdmin__Enabled=true`、`Firebase__ProjectId`、`FirebaseAdmin__CredentialSource=ServiceAccountFile`、
`FirebaseAdmin__CredentialFile=/run/secrets/firebase-admin.json` を開発用UserManagerだけに設定する。
配置先の DB、Blob、受信 CCF の設定も照合する。
有効化したホストは最初のリクエスト前にファイルをロードし、不正なら起動を停止する。初期化ではGoogleへ接続せず、IAMやキー失効の確認は最初の実API操作で行う。

ローダーは64 KiB以下のJSON、必須文字列、重複プロパティなし、type=service_account、project_id一致、
client_emailの対象projectドメイン、private_key_id、読込み可能な秘密鍵、token_uri=https://oauth2.googleapis.com/tokenを検証する。
汎用JSON credentialローダーを使わず、検証済み項目からServiceAccountCredentialを構築する。
JSON内の外部credential、任意token URL、quota project、impersonation先は採用しない。
明示projectの名前付きFirebaseApp・GoogleCredential・FirebaseAuth・adapterはホスト単位のsingleton。
ホスト終了時に所有するAppをDeleteし、キーを差し替える際はrevision切替または再起動する。

## 操作と失敗の契約

| 操作 | 動作 |
|---|---|
| `GetUserAsync` | UID、Email/verified、Disabled、Custom Claims、TokensValidAfterの最新状態を取得。Emailで自動統合しない |
| `SetCustomClaimsAsync` | 辞書全体を置換。空辞書で全削除。ロール・内部GUID・versionの作成や同期制御は #577 |
| `SetDisabledAsync` | trueで停止、falseで再開。SDKの更新後read-backを含む |
| `RevokeRefreshTokensAsync` | SDKで更新トークンを失効。単独で既存JWTの通常操作を即時停止できるとは保証しない |
| `VerifyIdTokenAsync` | SDKへ必ずcheckRevoked=trueを渡す。追加の最新ユーザー照会でDisabledを拒否し、auth_timeも失効境界と比較。生tokenは返さない |

.NET SDKの失効確認は利用停止の判定を代替しないため、停止確認を明示的に追加している。
署名・issuer・audience・期限はSDKで検証する（SDKの時計許容差に従う）。公開APIの30秒許容差やprovider/role/内部ID検証は既存のFirebaseHuman境界の責務。
SDKの失効照会と追加照会は二回の読取りになり得る。キャッシュしない。最新DBとの照合と認可判断は #578。

失敗は `Result<T>` と `FirebaseAdminOperationException.Failure` の固定種別で返す。
入力不正、ユーザー不在、token不正/期限切れ、失効、停止、権限不足、外部障害を区別する。
元のSDK例外・Message・InnerException・Data、HTTP本文、生token、秘密鍵、UID、Email、Claimsはログへ転送しない。
ローダー/初期化例外も固定メッセージのみ。呼出し元のキャンセルは元のSDK例外を保持しないOperationCanceledException。
書込みのtimeoutや未分類障害は成功扱いしない。外部変更の結果が不明な場合のread-back・version・再試行は #577 で扱う。
アダプターに独自のロール補償や無条件の再試行ループは追加しない（SDK内部の通信再試行はSDKに従う）。

## Secretの注入と最小権限

SA JSONはGit・通常appsettings・VITE・build args・Docker layer・Issue/PR/CIログへ入れない。
ファイル名の誤追加を抑えるためGitと二つのDocker build contextでfirebase-admin*.json / firebase-service-account*.json / secrets / .secretsを除外するが、任意名の秘密ファイルは検出できない。作業コピーやbuild contextの外に保存する。

1. UserManager専用SAを対象Firebase projectに作り、担当者がSA identityとproject_idを照合する。
2. custom IAM role候補は `firebaseauth.users.get` / `firebaseauth.users.update`。利用者作成/削除、config変更、custom token発行はadapterに公開しない。
3. 既存Key Vaultを使える場合はACAのManaged Identityによるsecret参照を優先し、secret volumeへ投影する。そうでなければUserManager専用のACA secretからread-only volumeへ投影する。アプリ自体のKey VaultクライアントやADCは追加しない。
4. volumeの読取り権限をUserManagerの実行主体に限定し、他サービス、ビルド、CIへ配布しない。ACAのlistSecrets、exec、dump、volume参照を行える運用主体も点検する。
5. ステージングでGetUser、Claims置換/削除/read-back、停止/再開、revoke/checkRevokedを個別に実施し、必要権限を確認する。追加権限が必要でもOwner/Editor/Firebase Admin全体の付与で解決しない。
6. 同じSAで利用者作成/削除・config変更が拒否されることを確認する。Spark維持と対象projectを管理面で照合する。

IAM候補の十分性、実SA identityとbinding、実キーによる接続は未検証。本番ではまだ有効化できず、#599/#600のgateで権限・運用を確認する。
WIF・新規Firestore/Hosting・独自JWTは対象外。

## Rotationと戻し方

初期の90日間隔は運用目安。ステージング確認表の[R2](StagingChecklist.md)と併せて実施する。

1. 同じ限定SAへ新キーを追加し、Git外の保護された場所で新secret/versionを作成する。private_keyを画面出力しない。
2. UserManagerの参照先だけを更新し、新revisionへ切り替えるか再起動する。既存processのsingletonはsecret変更だけでは更新されない。
3. 新revisionでGetUser・Claims更新/read-back・停止/再開・失効を試験し、key ID/更新日時/結果だけを記録する。
4. 新キーでの動作を確認してから旧キーを無効化し、旧revisionを停止して削除する。失敗時は旧キーが有効な間に旧参照へ戻して再起動する。
5. 漏洩時は旧キーを即無効化し、SA/IAMとFirebase更新履歴を点検する。DB正本からの再同期・セッション失効は実装済みの後続手順に従う。

本PRの戻し方は `FirebaseAdmin:Enabled=false` でadapter利用を停止し、UserManager専用のsecret/volume参照を外して再起動する。
既存 M2M／OAuth の Secretとは区別し、削除・変更しない。DBのDownや個人データの変更は不要。

## 再現と確認範囲

```sh
dotnet restore tests/UserManager.Tests/UserManager.Tests.csproj --disable-parallel -m:1 -nr:false
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false --filter 'FullyQualifiedName~UserManager.Tests.Firebase.'
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
git diff --check
```

新規テストは実FirebaseAdmin SDKのHTTP transportをfakeへ交換し、送信先project、UID、Claims/disable/revoke要求を検査する。
ID tokenはテスト中だけ生成する独立したRSA鍵と証明書で署名し、SDKの署名検証を省略せず、正常・別project・誤署名・期限切れ・unsigned・失効・停止を検証する。
資格情報テストの鍵はその場で生成し一時ファイルへ保存・削除する。実キーをfixtureへ格納しない。
公開IFirebaseUserAdminをfakeに置換したホストでも、外部接続や実資格情報なしで全操作を再現できる。

実Firebase/SA/IAM、Key Vault/ACA volume、キーrotation、実OAuth、実環境での失効伝播と無料枠は未実施。
SQL schemaは変更しない。全体テストでSQL Server専用試験がスキップされた場合、それを成功扱いしない。

一次資料（仕様確認。実環境検証の代替ではない）:

- [Firebase Admin .NET SDK](https://firebase.google.com/docs/reference/admin/dotnet/class/firebase-admin/auth/abstract-firebase-auth)
- [Admin SDK初期化](https://firebase.google.com/docs/admin/setup)
- [Emulator環境変数とunsigned token](https://firebase.google.com/docs/emulator-suite/connect_auth)
- [ServiceAccountCredential.Initializer](https://docs.cloud.google.com/dotnet/docs/reference/Google.Apis/latest/Google.Apis.Auth.OAuth2.ServiceAccountCredential.Initializer)
- [SDK 3.7.1の失効確認実装](https://github.com/firebase/firebase-admin-dotnet/blob/v3.7.1/FirebaseAdmin/FirebaseAdmin/Auth/AbstractFirebaseAuth.cs)
