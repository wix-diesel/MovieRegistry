# 切替後の人間用 Entra・Graph の撤去

Issue #601 の手順。切替と監視の終了記録、対象の revision、担当者の承認を作業票で確認する。依存する PR #641 の検証レポートはリハーサル時点の記録。

## 配置前の照合

| 対象 | 照合する設定と権限 |
| --- | --- |
| 人間用 UI と公開 API | UI に Firebase Web の公開設定を渡す。三 API の `Firebase__ProjectId` と一致させ、同一 HTTPS オリジンの OAuth helper を確認する。旧 `VITE_AZURE_*`、`VITE_AUTH_MODE`、`UI_BUILD_MODE`、`Authentication__Mode`、旧人間受信用の `AzureAd__*` は配置構成から除く |
| CLI／Register と内部 API | `EntraM2M__*`、`M2MClients__*`、CLI の `MOVIEREGISTER_M2MClients__Catalog__*` と各 CCF 資格情報を既存配置から引き継ぐ。Register の `MovieRegisterApi__UseInternalCatalog`、Collector の `InternalCatalog__Enabled`、UserManager の `InternalAuthorization__Enabled` が承認済みの値であることを確認する。各 resource の Application permission と専用 caller の割当を照合する |
| Firebase の管理・ログイン | Firebase 管理用 SA JSON とその読み取り専用マウント、Microsoft provider 専用 Web 登録の Client ID・Secret・redirect URI、Google provider の構成を引き継ぐ |
| 既存データ | 内部 GUID、旧 OID と所有者対応表、プロファイル画像キー、旧タスクの所有者情報、監査を引き継ぐ。旧ゲストアカウントの一括削除は本手順に含めない |

## 旧 Graph 資格情報の失効

1. 管理面で旧 `Graph__ClientId` に対応する service principal、Graph への Application permission の同意、Secret の key ID と参照 revision を照合する。起点は旧 UserManager の `Graph__ClientSecret`、ACA の `usermanager-graph`、その Key Vault 参照。共有登録なら利用先をすべて確認し、旧 Graph 用と特定した割当と資格情報を個別に扱う。
2. 新 revision への配置後、三 API で旧人間 token の拒否、Google／Microsoft ログイン、招待と Claims 同期、Register と CLI の実 CCF 呼出しを確認する。失敗時は maintenance に移る。旧 revision とジョブが Graph に依存していないことを確認し、旧設定の参照を削除する。
3. 旧 Graph principal から、招待の `User.Invite.All`、アプリロール割当の `AppRoleAssignment.ReadWrite.All`、割当確認の `Application.Read.All`、旧ゲスト操作の `User.ReadWrite.All` など、実際に付与され撤去対象と確認した Graph Application permission の同意と割当を取り消す。より広い権限があれば、利用目的を照合して旧 Graph 用の権限を除く。
4. 旧 Graph 専用の Secret を Entra で失効させ、参照のない ACA secret と Key Vault の対象 version を運用手順に従って廃止する。旧 SPA の redirect URI、委任スコープと人間ロール割当は専用と確認したものだけを除く。Microsoft provider 用の Web 登録や、M2M と共有する API 登録は保持する。
5. 撤去後に新規セッションでの両 provider ログインと CCF の再取得を確認する。作業票には時刻・設定版・状態・証跡参照を残し、Secret 値、生 token、個人データは転記しない。

障害時は [maintenance と差分保全](CutoverRunbook.md#5-障害時の-maintenance-と差分の保全) を実施する。修正した Firebase／M2M 構成で再開を判断する。無条件の旧認証再開や廃止済み権限の復元は行わない。
