# M2M 専用カタログ API（作業 09・10）

Issue #573。依存 #572 は PR #609、merge `5d362e92cda7fc174a0a32cfb9ce36c4d14c4481` でマージ済み。
作業 10（Issue #574）の依存 #572 / #573 は PR #609（merge `5d362e92cda7fc174a0a32cfb9ce36c4d14c4481`）/ #610（merge `630a5dcc715ff3b7a0ee06fdb3e09f8a5ffea722`）でマージ済みと確認した。
採用設計 B10 の共有マスタ・映画・画像アップロードに限定する。既存 Controller と公開 DTO を継承せず、既存 Service の Result を専用応答へ投影する。

## 有効化と本番切替

既定では内部 Controller を MVC の discovery から除外する。設定・資格情報を追加しない限り、現在の公開 API と既存 CCF を維持する。
`InternalCatalog:Enabled=true` を明示し、受信専用 resource と caller の設定を検証する。
有効時は `AddEntraM2MAuthentication` と各 action の `M2MCatalogImport` を使用する。
tenant・issuer・audience・token version・Application permission・caller allowlist は [EntraM2M.md](EntraM2M.md) の契約に従う。
設定例へ実資格情報を記載しない。

公開 Controller には従来どおり Reader を適用し、内部 Controller に Reader を合成しない。
開発用の `/health` と `/alive` は AllowAnonymous を明示し、内部 API 有効時も未認証・正常 M2M の両方で 200 を返す。一般経路の既定拒否は維持する。
旧 Admin / Writer ロールを M2M 権限の代わりに使わず、Firebase token を受け入れない。
公開 API の Firebase 化、Register / CLI の呼出先変更（#575、[実装・検証手順](RegisterM2MClient.md)）、依頼者の最新認可（#596）は後続作業。
全移行・実環境 gate 完了前に、この開発用 gate を外して本番有効化しない。

## HTTP 契約

全 URL の接頭辞は `/internal/v1/catalog`。すべて EntraM2M + M2MCatalogImport。

| URL | Method | 入力 | 正常応答 |
|---|---|---|---|
| /genres/search | GET | query（省略可） | 200、CatalogNameDto[] |
| /genres | POST | JSON 文字列 | 201、CatalogNameDto |
| /genres/bulk | POST | JSON 文字列[] | 200、CatalogNameDto[] |
| /series | GET | なし | 200、CatalogSeriesDto[] |
| /series | POST | CatalogSeriesDto（Id は省略 / 0） | 201、CatalogSeriesDto |
| /persons/search | GET | query、skip、take、sortBy、sortOrder（すべて省略可） | 200、CatalogPersonsListDto |
| /persons/tmdb-ids | GET | ids（カンマ区切りの正の TMDB 人物 ID、1〜100 件） | 200、TMDB 人物 ID から内部 ID への辞書 |
| /persons/legacy-tmdb-person | GET | name（最大 256 文字） | 200、内部 ID / 204、該当なし |
| /persons | POST | CatalogPersonRegisterDto | 201、CatalogPersonDto |
| /persons/bulk | POST | CatalogPersonRegisterDto[] | 200、CatalogPersonDto[] |
| /production-companies | GET | なし | 200、CatalogNameDto[] |
| /production-companies | POST | JSON 文字列 | 201、CatalogNameDto |
| /production-companies/bulk | POST | JSON 文字列[] | 200、CatalogNameDto[] |
| /tags | GET | kind（省略可） | 200、CatalogTagDto[] |
| /tags | POST | JSON 文字列、kind（省略可） | 201、CatalogTagDto |
| /tags/bulk | POST | JSON 文字列[]、kind（省略可） | 200、CatalogTagDto[] |
| /movies/search | GET | query、skip、take、sortBy、sortOrder（すべて省略可） | 200、CatalogMoviesListDto |
| /movies/{id:long} | GET | なし | 200、CatalogMovieDto / 404 |
| /movies/external/{provider}/{externalId} | GET | なし | 200、CatalogMovieDto / 404 |
| /movies | POST | CatalogMovieWriteDto | 201、CatalogMovieDto |
| /movies/{id:long} | PUT | CatalogMovieWriteDto | 200、CatalogMovieDto / 404 |
| /movies/{id:long}/images | POST | multipart の file、description（任意） | 200、ImageDto |
| /persons/{id:long}/images | POST | multipart の file | 200、ImageDto |

- bulk は 1〜100 件。名称は空白のみを拒否し、最大 256 文字。null 要素も登録前に拒否する。
- TMDB 人物 ID の照合は人物に紐づく ID だけを対象とする。名前での照合は TMDB ID 未登録の人物を対象とし、大文字小文字を区別せず完全一致を判定する。
- TMDB 人物照合を使用する Register と CLI を切り替える前に、Catalog API を更新する。
- 人物検索は skip >= 0、take = 1〜100（既定 50）。query は最大 256 文字。sortBy は name / createdAt、sortOrder は asc / desc のみ。
- query の未知キーと重複キーを 400 にする。UserId / ownedOnly / wishlistOnly / 個人評価ソートは受け付けない。Service への userId は常に null。
- タグの kind は Movie（既定）/ Person のみ。個人用 User、数値、不明な種別は GET / POST / bulk とも拒否する。
- 人物・シリーズのトップレベル JSON は未知フィールドを拒否する。シリーズの Movies / MovieCount や個人フィールドを入力しない。
- 専用応答は UserId、所有、Wishlist、個人評価を持たない。シリーズは映画一覧を返さず、人物検索は共有の名前・画像だけを返す。
- JSON リクエスト上限は 1 MiB。認証不正は 401、permission / caller 不足は 403、入力不正は 400、Service 障害は詳細を伏せた 503。
- 書込み結果は client / service subject / method / route template / route の resource ID / actor=Service / status を構造化ログへ記録する。token・本文・個人データ・query は記録しない。
- 既存 Service の登録・重複判定を再利用する。汎用 Idempotency-Key の新設や共有マスタ全体の一意制約変更は含まない。

## 映画・画像の契約（作業 10）

- 映画検索は skip >= 0、take = 1〜100（既定 50）、query は最大 256 文字。sortBy は title / releasedDate / id / createdAt、sortOrder は asc / desc。所有・Wishlist・個人評価ソート・未知/重複 query は拒否し、既存 Service の userId は常に null。
- 映画の参照・作成・更新の応答は専用 DTO へ投影する。IsOwned / Owned / UserId / 個人 ReviewScore は含めず、シリーズの Movies も転送しない。共有タグは Movie だけを扱う。
- 映画入力は既存の共有属性・関連 ID・credits・images・externalIds を明示して持つ。トップレベルと入れ子の未知 JSON フィールドを 400 で拒否する。保存元 Source は入力できない。PUT の body Id は省略または経路 ID と一致させ、long を縮小変換しない。
- POST は外部 ID を一つ以上必須とし、同じ provider / externalId の再送は 409。入力中の provider 重複、不明 provider、空 ID は 400。PUT は自分の外部 ID を再指定でき、他の映画との衝突は 409。人物の同じ外部 ID は映画とは別の名前空間として扱う。
- 重複検査と既存 Service の複数回の保存を一つの Serializable transaction に収める。失敗時は部分登録/更新を戻す。競合時の DB 障害は詳細を伏せた 503 とし、成功のように扱わない。commit 後にキャッシュを再無効化し、新規映画の配信情報取得を依頼する。
- PUT は既存の置換仕様を維持する。genre / series / tag / productionCompany の空配列は関連を解除し、credits / externalIds / images の空配列は既存値を保持する。ReleasedDate / Runtime の null は既存値を保持する。個人の所有・Wishlist・レビューには触れない。
- 外部 ID による重複拒否はこの内部書込み経路の境界であり、既存 DB に全経路共通の一意 index を追加するものではない。汎用 Idempotency-Key の保存・応答再生も実装しない。旧公開経路との並行書込みを含む DB 全体の一意性は本 PR の確認結果に含めず、本番切替 gate を維持する。
- 画像は既存 ImageService を通し、DB-first の ID 発番、生成キー、失敗時の DB rollback、画像参照と管理ストレージの区別を維持する。ファイルは一件、0 < size <= 10 MiB。multipart 全体にはメタデータ分を含め 11 MiB の上限を設定する。未知の form フィールド・追加ファイルを 400 で拒否する。
- 画像の Content-Type は既存の JPEG / PNG / BMP / WebP の許可リストを再利用する。画像デコード・実体形式検査や変換処理の再設計は行わない。映画の description だけは既存どおり任意で指定できる。
- クライアント由来の新しい画像参照は External のまま。PUT でパスが一致する既存画像だけが管理保存元を維持する。削除・画像 PATCH・外部画像 URL 専用 POST・個人用 API は内部経路に追加しない。
- 内部書込みを client / service subject / method / route template / route ID / actor / status で監査する。actor は Human、Service または Unverified とし、context・token・本文・query は監査に含めない。

### 人間タスクの実行時認可

- Collector は `Catalog.Import` の caller を `HumanTaskCallerClientIds` と `ServiceTaskCallerClientIds` のいずれかに分類する。両方への登録と分類漏れを起動時に拒否する。CLI は専用の Service caller で、context なしの書込みを継続する。
- Register 用 caller の書込みには `X-MovieRegistry-Task-Context` を一つ要求する。値は `<TaskId:D>.<ProcessingLeaseId:D>`。本文・query・ヘッダーのどこからも依頼者 ID や権限版を受け付けない。context 不足は 403、形式不正や Service caller からの指定は 400。
- Register は処理開始前と各書込みの送信前に、DB の処理中タスクから依頼者と受付時の権限版を読み、Register 専用 CCF で UserManager の `check-task` を呼ぶ。Collector も書込みのたびに、入力のバインドやサービス呼出しに先立って Register の内部照会を呼ぶ。Register は DB の実行権と依頼者を照合し、同じ `check-task` で新しく判定する。照会結果はキャッシュしない。
- 停止・降格・版の不一致や実行権失効は 403、確認不能は 503。Register はタスクを Error で停止してペイロードを保持する。権限の剥奪前に認可された書込みは完了する場合があり、既に確定した書込みは保持される。
- Register では `/api/v1/movies/import/*` で受付する。同期の `POST /api/v1/movies` と `POST /api/v1/movies/bulk` は 409 を返す。依頼者や版を照合できない旧タスクは Firebase モードで停止する。従来運用は明示的な Legacy 構成で継続する。

## 再現

```sh
dotnet restore tests/MovieCollector.Tests/MovieCollector.Tests.csproj --disable-parallel -m:1 -nr:false
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false --filter FullyQualifiedName~InternalCatalogTests
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj --configuration Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
```

`InternalCatalogTests` は本番 Program / Microsoft.Identity.Web / JwtBearer / permission handler / Controller / Service / repository を通す。
OIDC・JWKS の HTTP transport をテスト鍵へ置換し、DB を SQLite にする。署名検証と M2M 認証 handler を置換しない。
全操作の経路・policy、共有マスタと映画・画像の正常応答・永続化、全操作の拒否、空 / 101 件 / null の bulk、100 件の成功、個人フィールド拒否、
userId=null の Service 呼出し、障害応答、runtime route / policy、既定無効・本番 gate と公開 Wishlist のユーザー分離を検査する。
Development で内部 API を有効にした状態でもヘルスチェックが匿名許可されることと、未指定経路の既定拒否・内部/公開 API の認証要求が維持されることも検査する。
公開ユーザーの回帰だけは既存のテスト用認証を利用する。
映画の外部 ID 再送/付け替え/同時登録（独立した SQLite 接続）、共有関連の置換、途中保存失敗の rollback、
個人データ保全、画像サイズ境界/不正形式/保存障害/パス逸脱/参照偽装、POST / PUT 監査も同じ HTTP 経路で検査する。
実 SQL Server での競合も別の実環境 gate とし、SQLite / TestServer の成功で代替しない。

実 Entra / Firebase token、実 manifest / Application permission 割当、実 OAuth、Kestrel の body limit、
実 SQL Server・ACA の ingress 分離・本番設定の確認は未実施。成功扱いしない。

## 戻し方

Register の受付とワーカーを停止し、タスク DB とペイロードを保全する。内部カタログの人間タスク経路を閉じた状態で復旧し、最新権限を照会できる構成でのみ再受付する。
DB schema と本番の認証設定は変更していない。登録済みカタログ・画像・個人データ・CCF 資格情報を削除しない。
