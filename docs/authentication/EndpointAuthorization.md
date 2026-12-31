# API認可の固定対応表

各 API の既定構成でのルートと認可ポリシーを `EndpointAuthorizationTests` が照合する。内部 API と明示有効化された管理・招待ルートは対応する結合テストで確認する。

| API | Method | Route | Policies | Anonymous |
|---|---|---|---|---|---|
| Collector | GET | `/api/v1/countries` | HumanReader | no  |
| Collector | GET | `/api/v1/countries/iso/{isoCode}` | HumanReader | no  |
| Collector | GET | `/api/v1/genres/search` | HumanReader | no  |
| Collector | GET | `/api/v1/images/{id:long}/processing` | HumanReader | no  |
| Collector | POST | `/api/v1/genres` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/genres/bulk` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/genres/{id}` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/genres/{id}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/movies/{movieId:long}/broadcasts` | HumanReader | no  |
| Collector | GET | `/api/v1/movies/{movieId:long}/broadcasts/management` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/movie-broadcasts/import` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/movies/{movieId:long}/broadcasts` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/movies/{movieId:long}/broadcasts/{id:long}` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/movies/{movieId:long}/broadcasts/{id:long}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/movies/{id:long}` | HumanReader | no  |
| Collector | GET | `/api/v1/movies/{id:long}/core` | HumanReader | no  |
| Collector | GET | `/api/v1/movies/{id:long}/review-scores` | HumanReader | no  |
| Collector | GET | `/api/v1/movies/{id:long}/watch-providers` | HumanReader | no  |
| Collector | GET | `/api/v1/movies/search` | HumanReader | no  |
| Collector | POST | `/api/v1/movies` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/movies/{id:long}` | HumanWriterCurrent | no  |
| Collector | PATCH | `/api/v1/movies/{id:long}` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/movies/{id:long}/credits` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/movies/{id:long}/credits/{personId:long}/{role}` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/movies/{id:long}/external-ids` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/movies/{id:long}/external-ids/{externalServiceIdId:long}` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/movies/{id:long}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/movies/external/{provider}/{externalId}` | HumanReader | no  |
| Collector | POST | `/api/v1/movies/{id:long}/images` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/movies/{id:long}/images/external` | HumanWriterCurrent | no  |
| Collector | PATCH | `/api/v1/movies/{id:long}/images/{imageId:long}` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/movies/{id:long}/images/{imageId:long}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/persons/count` | HumanReader | no  |
| Collector | GET | `/api/v1/persons/search` | HumanReader | no  |
| Collector | GET | `/api/v1/persons/{id:long}` | HumanReader | no  |
| Collector | POST | `/api/v1/persons` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/persons/bulk` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/persons/{id:long}` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/persons/{id:long}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/persons/{id:long}/movies` | HumanReader | no  |
| Collector | GET | `/api/v1/persons/external/{provider}/{externalId}` | HumanReader | no  |
| Collector | POST | `/api/v1/persons/{id:long}/images` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/persons/{id:long}/images/external` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/production-companies` | HumanReader | no  |
| Collector | POST | `/api/v1/production-companies` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/production-companies/bulk` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/production-companies/{id}` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/production-companies/{id}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/series` | HumanReader | no  |
| Collector | GET | `/api/v1/series/{id}` | HumanReader | no  |
| Collector | POST | `/api/v1/series` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/series/{id}` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/series/{id:int}/movie-order` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/series/{id}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/series/{id}/movies` | HumanReader | no  |
| Collector | POST | `/api/v1/series/{id}/image` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/tags` | HumanReader | no  |
| Collector | GET | `/api/v1/tags/{id:long}` | HumanReader | no  |
| Collector | POST | `/api/v1/tags` | HumanWriterCurrent | no  |
| Collector | POST | `/api/v1/tags/bulk` | HumanWriterCurrent | no  |
| Collector | PUT | `/api/v1/tags/{id}` | HumanWriterCurrent | no  |
| Collector | DELETE | `/api/v1/tags/{id}` | HumanWriterCurrent | no  |
| Collector | GET | `/api/v1/users/me/dashboard/stats` | HumanReader | no  |
| Collector | GET | `/api/v1/users/me/movie-sharing` | HumanReader | no  |
| Collector | PUT | `/api/v1/users/me/movie-sharing` | HumanPersonalWrite | no  |
| Collector | GET | `/api/v1/users/me/movies/{movieId:long}/sharing` | HumanReader | no  |
| Collector | PUT | `/api/v1/users/me/movies/{movieId:long}/sharing` | HumanPersonalWrite | no  |
| Collector | GET | `/api/v1/users/me/movies/{movieId:long}/friend-owners` | HumanReader | no  |
| Collector | GET | `/api/v1/users/me/friends/{friendId:guid}/movies` | HumanReader | no  |
| Collector | POST | `/api/v1/users/me/movies/ownership/bulk/preview` | HumanReader | no  |
| Collector | POST | `/api/v1/users/me/movies/ownership/bulk/add` | HumanCurrent | no  |
| Collector | POST | `/api/v1/users/me/movies/ownership/bulk` | HumanCurrent | no  |
| Collector | POST | `/api/v1/users/me/movies/ownership/bulk/tmdb` | HumanCurrent | no  |
| Collector | GET | `/api/v1/users/me/movies/{movieId:long}/memo` | HumanReader | no  |
| Collector | PUT | `/api/v1/users/me/movies/{movieId:long}/memo` | HumanPersonalWrite | no  |
| Collector | DELETE | `/api/v1/users/me/movies/{movieId:long}/memo` | HumanPersonalWrite | no  |
| Collector | GET | `/api/v1/users/me/movies/{movieId:long}/ownership` | HumanReader | no  |
| Collector | PUT | `/api/v1/users/me/movies/{movieId:long}/ownership` | HumanPersonalWrite | no  |
| Collector | DELETE | `/api/v1/users/me/movies/{movieId:long}/ownership` | HumanPersonalWrite | no  |
| Collector | GET | `/api/v1/users/me/movies/reviews` | HumanReader | no  |
| Collector | GET | `/api/v1/users/me/movies/{movieId:long}/review` | HumanReader | no  |
| Collector | PUT | `/api/v1/users/me/movies/{movieId:long}/review` | HumanPersonalWrite | no  |
| Collector | DELETE | `/api/v1/users/me/movies/{movieId:long}/review` | HumanPersonalWrite | no  |
| Collector | GET | `/api/v1/users/me/movies/{movieId:long}/wishlist` | HumanReader | no  |
| Collector | PUT | `/api/v1/users/me/movies/{movieId:long}/wishlist` | HumanPersonalWrite | no  |
| Collector | DELETE | `/api/v1/users/me/movies/{movieId:long}/wishlist` | HumanPersonalWrite | no  |
| Collector | GET | `/api/v1/users/me/persons/reviews` | HumanReader | no  |
| Collector | GET | `/api/v1/users/me/persons/{personId:long}/review` | HumanReader | no  |
| Collector | PUT | `/api/v1/users/me/persons/{personId:long}/review` | HumanPersonalWrite | no  |
| Collector | DELETE | `/api/v1/users/me/persons/{personId:long}/review` | HumanPersonalWrite | no  |
| Register | GET | `/api/v1/tasks` | HumanWriterCurrent | no  |
| Register | GET | `/api/v1/tasks/{taskId:guid}` | HumanWriterCurrent | no  |
| Register | DELETE | `/api/v1/tasks/{taskId:guid}` | HumanWriterCurrent | no  |
| Register | POST | `/api/v1/tasks/{taskId:guid}/retry` | HumanWriterCurrent | no  |
| Register | GET | `/api/v1/admin/tasks` | HumanAdminCurrent | no  |
| Register | GET | `/api/v1/admin/tasks/{taskId:guid}` | HumanAdminCurrent | no  |
| Register | DELETE | `/api/v1/admin/tasks/{taskId:guid}` | HumanAdminCurrent | no  |
| UserManager | GET | `/api/v1/documents/{kind}/versions/{version:int}` | FirebaseSignedIn | no  |
| UserManager | GET | `/api/v1/users/me` | FirebaseSignedIn | no  |
| UserManager | GET | `/api/v1/users/me/documents` | FirebaseSignedIn | no  |
| UserManager | POST | `/api/v1/users/me/document-actions` | FirebaseSignedIn | no  |
| UserManager | POST | `/api/v1/users` | FirebaseSignedIn | no  |
| UserManager | PUT | `/api/v1/users/me` | HumanCurrent | no  |
| UserManager | POST | `/api/v1/users/me/thumbnail` | HumanCurrent | no  |
| UserManager | GET | `/api/v1/users/{userId:guid}/thumbnail` | - | yes  |
| UserManager | * | `/alive` | - | yes  |

表の照合対象は Collector 90、Register 7、UserManager 9、合計 106 経路。

### UserManager の文書要件

`Documents:EnforcementEnabled=true` のとき、UserManager は施行済みの利用規約とプライバシーポリシーへの対応状況をローカル DB で確認する。既定値は `false`。本番の有効化は初版導入の検証（#128）後に行う。

| 経路・ポリシー | 文書要件 |
|---|---|
| UserManager の `HumanReader`、`HumanPersonalWrite`、`HumanCurrent`、`HumanWriterCurrent`、`HumanAdminCurrent` | 適用。プロフィール更新、画像更新、フレンド操作、管理者のユーザー管理を含む。最新権限を要求するポリシーではロール、利用状態、失効の確認も行う。 |
| `GET /api/v1/users/me`、`POST /api/v1/users` | `FirebaseSignedIn` で本人を特定し、紐付けがある場合に適用。未登録者にはそれぞれ 404 `profile_not_found`、403 `invitation_required` を返す。 |
| 招待のプレビュー、受諾、メール確認、登録状況 | `FirebaseSignedIn`。招待自体の検証と新規登録時の文書操作を適用する。 |
| 管理者の招待一覧、発行、取消、再発行、承認、メール確認コード発行、招待権限設定 | `InvitationAdminCurrent`。最新の管理者権限を確認する。 |
| 本人の招待権限取得と招待発行 | `InvitationCurrent`。最新の本人権限を確認する。 |
| 文書本文、本人の文書対応状況、本人の同意・確認 | `FirebaseSignedIn`。文書未対応の間も取得と操作ができる。 |
| 公開サムネイル、ヘルスチェック、内部 M2M API | 表に記載した既存の認可を適用する。 |

施行済みの必須文書に未対応の場合は 403 `document_action_required`、現行版の欠落や DB 障害などで判定不能の場合は 503 `documents_unavailable` を返す。いずれも `Cache-Control: no-store` を設定し、503 には `Retry-After: 60` を付ける。初版免除は対象文書の初版をカバーする。新しい必須版は要求ごとに判定する。

`GET /api/v1/users/me/documents` は、検証済み Firebase トークンの発行者と UID に対応する有効な紐付けで本人を特定する。対象の指定は受け付けず、文書への対応が必要な間も参照できる。紐付けがなければ 404、DB 障害または現行版の欠落時は 503 を返す。応答は `Cache-Control: no-store` とする。

応答には DB の UTC 時刻 `serverTime`、両文書のうち最も早い次回施行日時 `nextEffectiveAt`、現行版への `requiredActions`、文書種別ごとの `documents` を含める。`lastAction` が null の場合は操作履歴がなく、`initialExemptionVersion` で初版免除を識別できる。対応が必要な文書の `changes` は、操作済みまたは免除済みの版より後の施行済み版を版番号順に返す。

`POST /api/v1/users/me/document-actions` は、検証済みの発行者と UID で登録済みの本人を特定し、有効なユーザーの `actions` を 1〜2 件受け付ける。各要素は `kind`、`version`、`action`、`confirmed: true` を含む。成功時は `actions` に種別・版・操作・初回の `actedAt`（UTC）を返す。全件が記録済みの再送も保存済みの値を返す。文書操作履歴を一括で保存し、ロール・利用状態・クレーム同期状態は維持する。

未認証または無効なセッションは 401、停止中など有効でないユーザーは 403、紐付けがなければ 404、不正な入力や必要操作の不足は 400、版の変更や送信内容の一部が別端末で確定済みの場合は 409、現行版の欠落や DB 障害は 503 を返す。応答は `Cache-Control: no-store` とする。

Register のインポート受付（/api/v1/Movies 配下の POST 7 操作）は内部カタログ有効時に HumanWriterCurrent で保護する。既存の同期受付は 409 を返す。

Register のインポート受付、放送予定の確認、通常・管理者のタスク一覧・詳細・取消では、要求ごとに `import.submit` の最新権限照会で文書対応状況を確認する。文書未対応は 403 `document_action_required`、文書判定不能は 503 `documents_unavailable` を返す。いずれも `Cache-Control: no-store` を設定し、503 には `Retry-After: 60` を付ける。

Register の内部照会 `POST /internal/v1/import-authorization/check` は 内部カタログを明示的に有効にした構成で登録する。Collector 専用の `M2MImportTaskVerify` を適用する。

受付済みの人間のタスクは、実行開始前およびカタログ書込み前に `check-task` で依頼者の最新権限を確認する。文書対応状況はインポートを受け付ける時点で確認する。

招待申請を明示的に有効化した環境では、次の認可を適用する。[招待申請の構成と検証](UserManagerInvitationRegistration.md)

| Method | Route | Policies | Anonymous |
|---|---|---|---|
| POST | `/api/v1/invitations/preview` | FirebaseSignedIn | no |
| POST | `/api/v1/invitations/accept` | FirebaseSignedIn | no |
| POST | `/api/v1/invitations/{id:guid}/verify` | FirebaseSignedIn | no |
| GET | `/api/v1/users/me/registration` | FirebaseSignedIn | no |
| POST | `/api/v1/admin/invitations/{id:guid}/mailbox-challenge` | InvitationAdminCurrent | no |
| POST | `/api/v1/admin/invitations/{id:guid}/approve` | InvitationAdminCurrent | no |

## Controller以外の公開経路

| 経路 | 現行の公開条件 | 認可・回帰検査 |
|---|---|---|
| `/health`（全 API）、`/alive`（Collector・Register） | Development のみ、全 HTTP メソッド | AllowAnonymous を明示し、開発用の例外として runtime 一覧と照合する |
| `/alive`（UserManager） | 全環境、全 HTTP メソッド | AllowAnonymous を明示する。外部依存を呼ばず、プロセスの応答だけを確認する |
| GET/HEAD `/` | DevelopmentでSwaggerへ302 | middleware。HTTPでGETの302/Productionの404を確認 |
| `/swagger`、`/swagger/v1/swagger.json` | Developmentのみ | middleware。HTTPでJSONの200/Productionの404を確認 |
| Collector静的ファイル | wwwrootに実在する画像等 | middleware。公開カタログ画像として扱い、個人情報を配置しない。APIポリシーの対象外 |
| 旧 `/api/TagDTO` | 未使用の Minimal API 定義を削除 | Firebase / Legacy の runtime 一覧に含まれないことを検査 |
| `/__test/**`等のテストAPI | 独立E2EHostのみ | 本番三APIの一覧には存在しないことを完全一致比較で確認 |

Collector/RegisterのSwaggerはDebugger.IsAttached時にも有効になる既存仕様がある。
Productionの検査はデバッガー未接続で実行する。このPRは公開条件を変更しない。

## Collector の最新権限確認

`Authentication:Mode=Firebase` は Development / Testing の明示構成で使用する。
`M2MClients:UserAuthorization` に [Collector 設定例](samples/collector-api.firebase.contract.json)の専用 CCF 接続を設定する。
共有更新と放送の管理用閲覧は `catalog.write`、所有映画の bulk 書込みは `personal.bulk` を毎回照会する。
通常閲覧と本人の bulk preview は `HumanReader`、単件の個人更新は `HumanPersonalWrite` で署名済み JWT を検証し、個人データは操作ごとに所有者を照合する。

Collector で `Documents:EnforcementEnabled=true` にすると、この二つのポリシーは要求ごとに UserManager の `check-documents` でも本人の文書対応状況を確認する。トークン発行後に必須版が施行された場合も判定する。未対応は 403 `document_action_required`、判定不能は 503 `documents_unavailable` とし、いずれも `Cache-Control: no-store` を付ける。503 には `Retry-After: 60` を付ける。既定値は `false`。本番の有効化は初版導入の検証（#128）後に行う。

共有更新・放送の管理用閲覧（`HumanWriterCurrent`）と個人 bulk 書込み（`HumanCurrent`）は、UserManager で文書の施行判定が有効な場合、既存の `check` の応答から文書判定を取得する。文書未対応と文書判定不能には同じ HTTP 応答を返す。受付済みのインポートは `check-task` で実行権を確認して継続する。

最新ロール・版・Active 状態の不一致は 403、無効または失効済みの Firebase トークンは 401、接続断やタイムアウトで確認できない場合は 503（`Retry-After: 60`）を返す。
UserManager で剥奪が確定した後の新しい認可判断は拒否される。剥奪前に認可が完了したリクエストは、Collector 側の書込みが完了する場合がある。
緊急時は対象の更新・管理用閲覧を経路で停止し、停止中は重要操作への旧認可への切替を行わない。

## 移行後の内部API契約

公開ルートと同じ操作にschemeを合成せず、別Controller/経路から既存Serviceを再利用する。
正確な最小操作集合とrequest/responseは[採用設計B10](AdoptedDesign-20261115.md#b10-api詳細設計)参照。

| API・経路 | 専用policy | 境界 |
|---|---|---|
| Collector `/internal/v1/catalog/**` | M2MCatalogImport / EntraM2M | 許可したカタログ参照・マスタ作成・映画登録・画像のみ。個人データ/人間Admin不可 |
| UserManager POST `/internal/v1/authorization/check` | M2MAccessCheck / EntraM2M | 許可サービスが元Firebase tokenを独立検証させる。UserIdだけでは許可しない |
| UserManager POST `/internal/v1/authorization/check-documents` | M2MAccessCheck / EntraM2M | 許可した Collector と Register が元の Firebase ID トークンで本人の文書対応状況を照会する |
| UserManager POST `/internal/v1/claims/reconcile` | M2MClaimsReconcile / EntraM2M | 専用保守caller、DB所望値の再同期のみ。任意ロール指定不可 |

Collector の二十一操作は [内部カタログ契約](InternalCatalog.md) に列挙し、runtime の全経路と単独 M2M policy を照合する。必要な設定を明示した環境で登録する。

### 文書対応状況の内部照会

`InternalAuthorization:Enabled=true` の UserManager で利用できる。
`EntraM2M:PermissionClientAllowlist:UserAuthorization.Check` には承認済みの Collector と Register の Client ID を指定する。
Entra のサービス用トークンは `Authorization: Bearer`、元の Firebase ID トークンは JSON の `userToken` で渡す。
本文のフィールドは `userToken` のみ。UserManager は転送トークンの署名と失効、本人の最新の紐付けと状態を確認し、文書判定をローカルの DB で行う。
照会本文のログ記録を無効化し、応答には `Cache-Control: no-store` を指定する。

| 結果 | HTTP | 応答 |
|---|---|---|
| 両文書とも対応不要 | 200 | `{"allowed":true,"reason":"allowed"}` |
| いずれかの文書に対応が必要 | 200 | `{"allowed":false,"reason":"document_action_required"}` |
| 転送トークンが無効または失効済み | 401 | `code: invalid_user_token` |
| 本人の停止、紐付けや最新権限の不一致 | 403 | `code: denied` |
| 現行版の欠落、依存先の障害、時間切れ | 503 | `code: documents_unavailable`、`Retry-After: 60` |

M2M 資格情報の不備は既存ポリシーにより 401 または 403、JSON の不備は 400 になる。
