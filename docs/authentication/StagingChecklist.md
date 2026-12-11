# 認証設定のステージング確認手順・確認表

対象は#566。[設定契約](Configuration.md)と[移行方針](Migration.md)を前提にする。
前提#565/PR #602はmain `2fb4aee7f4380b8ae9672727f5b4fe2f43ad1d5c`へマージ済み。
このPRでは本番/ステージング管理面へ接続せず、リソース・Secret・権限・稼働モードを変更していない。

## 記録方法と進め方

環境運用者がこの表のコピーを保護された作業場所に用意する。実施日時（UTC）、実施者、対象環境、コードSHA、設定版、結果、再現手順を記録する。
公開可能な証跡は設定項目名、照合成否、非秘密のappId/role ID、Secretのkey ID/期限、秘匿済みエラーコードのみ。
Secret値、SA private_key、Bearer/refresh token、OAuth code、招待token、UID/OID/メール等の個人情報、未編集のHAR/画面キャプチャをGit/Issue/PR/CIログへ添付しない。
実ユーザーを使う場合の本人照合の証跡は保護した運用台帳に置き、本表には照合結果だけを残す。

状態は「確認済み（コード/文書）」「未確認（実環境）」「合格」「不合格」「未実施」を区別する。
担当者が設定を変更する予定があることと、確認が完了したことを同じ欄に書かない。
アクセス権不足・対象なし・未設定を区別し、管理面を読めない場合は未確認のままにする。

1. **入力棚卸し**: 今実行できる読取作業。Firebase/Entra/配置先の非秘密設定とSecretの期限・保存先を照合する。
2. **環境準備**: 不足する専用Web登録、caller分離、IAM、Secret/proxy等は担当者が別作業として準備する。このPRでの実施ではない。
3. **動作試験**: #571/#572/#575/#576/#589/#594等の必要実装をテストhost/隔離ステージングで揃えた後に実行する。未実装の現在のAPIへ新設定を渡すだけでは合格にしない。

空設定や期限切れの試験は隔離hostの設定コピーで行い、本番Secretを期限切れにしたり、既存M2Mアプリ登録を削除したりしない。
本表が埋まっても#600の実DB照合・失効・復元・ACA等の総合gateを代替しない。

## 入力・担当作業の確認表

| ID | 確認する入力・合格条件 | 現在の状態 | 担当者の次作業 |
|---|---|---|---|
| C1 | 現行読取キーとLegacy/Firebase契約を区別。既存CCFと内部GUID/旧OIDを維持 | 確認済み（コード/文書） | 実効設定を秘密抜きで照合 |
| F1 | Firebase project ID、Web App ID、API keyの対象projectが一致、Spark | 未確認（実環境） | Firebase管理面で確認、billingを追加しない |
| F2 | Google/Microsoftのみ有効。SMS/独自パスワード/匿名認証を使わない | 未確認（実環境） | provider・同一メール/別UIDの挙動を確認 |
| F3 | Microsoft専用Web登録、個人＋組織、tenant common、client ID、Secret期限、callback一致 | 未確認（実環境） | 専用登録の有無を確認、不足時の準備を別途計画 |
| F4 | UI origin/authDomain/Authorized domains/Google・Microsoft redirect URI/proxyが一致 | 未確認（実環境） | [OAuth helper の運用手順](FirebaseOAuthHelper.md) で実ブラウザーを確認 |
| E1 | 各resourceのtenant、appId、App ID URI、requestedAccessTokenVersion、idtyp | 未確認（実環境） | 以下のmanifest確認をCollector/UserManager別に実施 |
| E2 | resourceのApplication限定role、callerへの割当と同意、実tokenのroles | 未確認（実環境） | resourceのrole IDとappRoleAssignmentを照合 |
| E3 | Register/CLI callerのappId比較。Human task用Registerが専用identity | 未確認（実環境） | 同一なら有効化前にRegister専用identityを準備、CLIは保全 |
| E4 | Collector/UM別audienceと送信scope、v1 appid/v2 azp、固定issuer | 未確認（実環境） | caller×resourceの全組合せでtokenを照合 |
| S1 | CCF Secretの所有サービス・保存先・期限・更新責任者 | 未確認（実環境） | metadataとsecret参照だけを台帳へ記録 |
| S2 | UserManager専用SA、対象project、最小IAM、read-onlyファイル注入 | 未確認（実環境） | get/updateのPoC、キー更新演習 |
| W1 | WIFのACA接続・課金分離 | 未確認（将来案） | 初期切替の必須入力にせず、別projectでPoCを計画 |

## A. Firebase/OAuth入力の確認

1. Firebaseコンソールのproject ID、Web構成、料金プランを記録し、三APIとUIのProjectIdを突き合わせる。project numberを代入しない。
2. AuthenticationのSign-in methodでGoogle/Microsoftの有効状態と対象client IDを確認。Email/Password、Phone、Anonymousを初期構成へ含めない。
3. Microsoft側でFirebase専用アプリのWebプラットフォーム、組織＋個人のsignInAudienceを確認。既存のM2M resource/callerや旧SPA登録と別であることをappIdで照合する。
4. FirebaseのMicrosoft providerへ設定するClientId/Secretの対象と期限を、値を表示せず照合する。Secret IDとSecret値を取り違えない。OAuth用SecretをCCF用へ流用しない。
5. 実際に使うHTTPS UI originからauthDomainとcallbackを決め、Firebase Authorized domains、Microsoft Web redirect URI、Google OAuthの許可URIと照合する。既定firebaseapp.comのcallbackとUI側callbackを別行で台帳に記録する。
6. `/__/auth/handler`と`/__/auth/iframe`等のGET/POSTが固定projectへ透過proxyされることを確認する。helperの応答、`no-store`、アプリBearerが送信されないこと、`/__/firebase/init.json`のprojectを照合する。
7. iPhone Safari、Chrome、別タブでGoogle・Microsoft個人・Microsoft組織のredirect復帰とログアウトを確認する。組織側の同意/Conditional Accessで止まる場合は原因を管理者と確認し、不合格または未実施を残す。
8. 同じメールの別UID、未招待ユーザー、claims未配布ではアプリ利用/Active化を許可しない。実機ログイン成功と招待・認可の成功を分けて記録する。

## B. Entra manifest・割当の読取確認

Collector/UserManagerのresource、およびRegister/CLI/Collectorのcallerごとに実施する。
下記は環境運用者向けの**読取例**。Azure CLIのディレクトリ読取権限がない場合は、管理者に同じ項目の秘匿済み結果を依頼し、取得できるまで未確認とする。

```bash
resource_app_id='<RESOURCE_CLIENT_ID>'
az ad app show --id "$resource_app_id" --query '{appId:appId,signInAudience:signInAudience,identifierUris:identifierUris,tokenVersion:api.requestedAccessTokenVersion,accessTokenClaims:optionalClaims.accessToken,roles:appRoles[].{id:id,value:value,allowedMemberTypes:allowedMemberTypes,isEnabled:isEnabled},redirectUris:web.redirectUris,credentials:passwordCredentials[].{keyId:keyId,endDateTime:endDateTime}}' --output json
```

`requestedAccessTokenVersion`はresource側の値を確認する。M2Mは固定tenantで現行versionを維持し、OAuth Webのcommonとは分ける。
`idtyp`はresourceのaccessToken optional claimへ出力する。必要な`Catalog.Import`/`UserAuthorization.Check`/任意の`Claims.Reconcile`が有効かつApplication限定であることを確認する。
callerのrequested permissionsだけで管理者同意・実際の付与済みと判断しない。

```bash
caller_app_id='<CALLER_CLIENT_ID>'
az ad sp show --id "$caller_app_id" --query '{objectId:id,appId:appId}' --output json
az ad sp show --id "$resource_app_id" --query '{objectId:id,appId:appId,appRoleAssignmentRequired:appRoleAssignmentRequired}' --output json
```

取得した**service principal object ID**を次の変数へ入れ、対象resourceへの実割当だけを読む。

```bash
caller_sp_id='<CALLER_SERVICE_PRINCIPAL_OBJECT_ID>'
resource_sp_id='<RESOURCE_SERVICE_PRINCIPAL_OBJECT_ID>'
az rest --method GET --url "https://graph.microsoft.com/v1.0/servicePrincipals/$caller_sp_id/appRoleAssignments" --query "{assignments:value[?resourceId=='$resource_sp_id'].{resourceId:resourceId,appRoleId:appRoleId},nextLink:\"@odata.nextLink\"}" --output json
```

`nextLink`がnullでなければそのURLを読取り、残りのページも同じresourceで確認する。全ページを取得するまで照合完了にしない。
各appRoleIdをresourceのappRoles.id/valueへ結び付け、必要なcallerだけへ付いていることを照合する。
`appRoleAssignmentRequired`も記録し、roleなしtokenの発行条件とAPI側の拒否を確認する。発行を抑止する設定だけに認可を任せない。

| ID種別 | 比較先 | 混同しないもの |
|---|---|---|
| application appId（ClientId） | tokenのappid/azp、caller allowlist | application object ID、service principal object ID |
| resourceのApplication ID URI | CCFのscope＋`/.default` | v2 tokenのaud（GUID） |
| service principal object ID | appRoleAssignmentのresourceId/principalId | 個人データの所有者OID |
| appRoles.id | appRoleAssignmentのappRoleId | token.rolesのpermission文字列 |

RegisterとCLIは別々に実効ClientIdを取得して比較する。同じならE3を不合格とし、#572/#575/#595/#596でRegister専用callerへ分離するまでHuman task経路を有効化しない。
サンプルをGraphへ直接PATCHしない。既存roles/optionalClaims/ID/CCFを保全した追加・切替は担当者の別作業とする。

## C. 実tokenの非秘密情報の照合

各callerが実際に使うscopeでCCF tokenを取得する。既存MSAL providerの戻り値を保護されたローカル診断器/デバッガーで確認し、ログ出力を追加しない。
新しいprocess/空cacheで取得を試し、別audienceのcache済みtokenで置き換えない。
共有のオンラインJWTデコーダーへ生tokenを送らない。以下をローカルスクリプトとして保存し、端末から実行する。
端末入力のないCI/pipeでは入力前に終了し、エコーを無効にできない場合も拒否する。許可したclaimだけを表示する診断例。

```python
import base64
import getpass
import json
import sys
import time
import warnings

try:
    if not sys.stdin.isatty():
        raise ValueError()
    warnings.simplefilter("error", getpass.GetPassWarning)
    token = getpass.getpass("ステージングのM2M token（非表示）: ")
    parts = token.split(".")
    if len(parts) != 3:
        raise ValueError()
    payload = json.loads(base64.urlsafe_b64decode(parts[1] + "=" * (-len(parts[1]) % 4)))
    result = {key: payload.get(key) for key in ("tid", "iss", "aud", "ver", "idtyp", "appid", "azp", "roles")}
    result["scp_present"] = "scp" in payload
    result["not_expired"] = isinstance(payload.get("exp"), (int, float)) and payload["exp"] > time.time()
    print(json.dumps(result, ensure_ascii=False, indent=2))
except Exception:
    print("解析失敗。tokenや例外本文をログへ出さず、入力をローカルで確認してください。")
    raise SystemExit(1)
```

出力は`tid/iss/aud/ver`がresourceの確認値と完全一致、`idtyp=app`、`scp_present=false`、期待permissionとcallerが一致、`not_expired=true`であることを照合する。
v1は`appid`、v2は`azp`を使う。両方の存在やどちらかへのfallbackを前提にしない。
**payloadのdecodeは署名検証ではない**。#572の実handlerを通し、署名・期限・issuer/audienceとpermission/callerの両方を検証して初めて動作合格とする。
生tokenを証跡に保存せず、固定値との一致結果を台帳へ転記して入力を破棄する。

## D. 正常系・拒否/障害系の合格条件

この表の実行状態はすべて**未実施（実装/隔離ステージング待ち）**。担当者は各行に日時・SHA・設定版・結果を追記する。
失敗ケースは設定コピー/専用test user/専用staging credentialで行い、通常構成へ戻して正常系を再確認する。

| ID | 操作・不一致の作り方 | 合格条件 |
|---|---|---|
| V1 | 正しい三API/UI/CCF設定で起動・呼出し | Google/Microsoft復帰、正しいcaller×audience×permissionの内部操作が成功。個人DTOや人間Admin権限はM2Mへ露出しない |
| V2 | Mode/ProjectId/tenant/audience/scope/caller配列/credential pathを一つずつ空・placeholder・未知値にする | 必須なら起動拒否。値や秘密を出さず項目名だけを示す。任意の未公開Claims.Reconcileの空配列は閉じたまま |
| V3 | UIだけ別projectへ向ける、または三APIのProjectIdを不一致にする | 誤project tokenで401。UI/三APIの事前照合で不一致を検出。Legacyへfallbackしない |
| V4 | authDomainの別ホスト、callback違い、proxyなし/302/SPA fallbackを設定コピーで再現 | redirect不一致・helper異常を検出しログイン合格にしない。token/認可codeを保存せず元設定へ復帰 |
| V5 | 別tenant/別audience/別ver/別issuerの有効tokenを隔離handlerへ渡す | 設定と異なるtokenを401。受信APIが別resource向けtokenを受け入れない |
| V6 | delegated user token、idtypなし、scpあり、roleなし/Writerのみを渡す | M2Mで401または403。scp欠落だけでapp-onlyを許可しない |
| V7 | permissionあり・非許可caller、許可caller・permissionなしをそれぞれ呼ぶ | 両方403。rolesとallowlistの片方だけで許可しない |
| V8 | CLI callerからcheck-task、Human task contextなしでRegister起点書込み、M2Mからusers/me/Adminを呼ぶ | 401/403。専用Register actor検証を迂回できない。後半は#595/#596後に確認 |
| V9 | 隔離設定でCCF Secretを空/無効値にし、新しいprocessでtoken取得 | 取得失敗または必須設定の起動拒否。匿名送信・他credentialへのfallbackなし。生値をログへ出さない |
| V10 | passwordCredentials.endDateTimeをUTC現在時刻と比較。既存の期限切れstaging Secretがあれば隔離hostで新規token取得 | 期限切れを事前検出。実取得も失敗。期限切れ検体がなければ取得試験は未実施と残し、本番Secretの期限を変更しない |
| V11 | Microsoft OAuth用の無効/期限切れstaging Secretで再ログイン | Microsoftログインが失敗し識別可能なエラーを表示。Google/旧Entraへの自動fallbackで成功扱いしない。期限切れ検体がなければ未実施 |
| V12 | SAファイルなし、読取不能、project違い、権限不足、無効化した専用test keyで実SDK呼出し | 起動拒否または同期/照会の明示失敗。DBの降格/停止を戻さず、重要操作は503。JSONの読取だけで成功扱いしない |
| V13 | 正しいSAの最小権限でGetUser、Claims更新、disable/revoke、read-back | 全操作成功、config変更/ユーザー作成削除/custom token署名の追加権限を不要と確認。対象は専用test userだけ |
| V14 | 更新したOAuth/CCF/SAで新しいprocess/認証セッションを開始 | R1/R2が成功。古いaccess tokenが動くことを旧Secretの有効性の証拠にしない |

V9/V10は送信CCF、V11はFirebase→MicrosoftのWeb OAuth、V12/V13はFirebase Adminの別経路。
Secret失効後も発行済みJWTが有効な場合があるため、期限切れ/更新試験は必ず新しいtoken取得で確認する。
後続の起動時検証・HTTP試験で判明した差分は本表と設定契約へ反映する。

## R1. Microsoft OAuth / CCF Secretの更新演習

1. 対象appId、用途、保存/注入先、key ID、UTC期限、担当者を台帳で確認する。OAuthとCCFを別の行で管理する。
2. 対象staging登録に新Secretを追加し、安全な保管先へ渡す。値をコマンド引数・Issue・ログへ入れない。
3. OAuthはFirebase Microsoft provider、CCFは対象callerのsecret参照を更新する。必要なrevision切替/再起動を行う。
4. OAuthはGoogle・Microsoft個人/組織の新規セッションで復帰、CCFは新しいprocessでresource別token取得と内部呼出しを確認する。MSAL cacheの成功で代替しない。
5. 新credentialの反映を確認してから旧Secretを無効化/削除し、再度新規取得を確認する。失敗時は本番へ進まず既知の有効設定を維持する。
6. key ID/期限/設定版/試験結果だけを台帳へ追記する。WIFへ移行してもMicrosoft OAuth Secretは別途更新が必要。

## R2. Firebase Admin SAキーの更新演習

1. 専用SAと対象project・最小IAMを確認し、新keyを安全なsecret保管先へ格納する。
2. read-only secret volume/参照を更新し、新revisionまたはprocessでロードする。secret更新だけで稼働processが再読取すると仮定しない。
3. 専用test userへのget/Claims更新/disable/revoke/read-backを行い、DB正本との一致を確認する。
4. 新keyの利用確認後に旧keyを無効化し、再起動後の呼出しも成功することを確認してから削除する。
5. key ID/更新日時/確認結果を記録。漏洩時は無効化を優先し、SA権限・Claims・監査を点検してDB所望値へ再同期する。

## このPRのローカル検証と未解消項目

サンプルのJSON構文、API間のProjectId/caller/scope整合、Application限定role、空Secret、リンク先、差分に秘密値がないことを確認する。
JSON構文は次の手順で再確認できる。キーと相互対応は設定契約の表とサンプルを照合する。

```bash
for sample in docs/authentication/samples/*.json; do
  python3 -m json.tool "$sample" > /dev/null || exit 1
done
git diff --check
```

これは本番handlerの起動時検証や実OAuthの成功を意味しない。
確認表のF1〜S2、動作試験V1〜V14、更新演習R1/R2は実環境で未実施。
WIFは将来PoCとして未検証。未解消項目を#600の切替gateへ引き継ぐ。

戻し方は追加文書/サンプルとリンクのrevertのみ。既存M2Mアプリ登録・Secret・DBを変更/削除しない。
