# MovieRegistry 認証・ユーザー管理基盤 再設計書

> 更新後のユーザー認証では Microsoft ログインを廃止した。以下の Microsoft OAuth に関する記述は設計当時のものであり、現行の設定は [Configuration.md](Configuration.md) を参照する。

切替後の現行設定と Graph 廃止手順は [#601 の運用手順](PostCutoverCleanup.md) を参照する。以下の現況調査と段階移行の記載は採用時点の設計記録。

作成日：2026-11-15（日本時間）  
対象：設計採用時点の MovieRegistry の実装
作業区分：**設計のみ**。ソース閲覧と本Markdownの作成を実施。アプリコード変更、マイグレーション実行、クラウド設定変更、Issue・PR作成は実施していない。

## 読み方と結論

本書は A.現状調査、B.目標設計、C.セキュリティ、D.移行PR計画、E.判断・未決定事項、付録の順に構成する。「現行コード」は設計採用時点の実装、「公式仕様」は末尾の一次資料、「設計判断」は今回の提案、「未検証」は実環境での確認が必要な事項を示す。過去の設計書を現行実装の根拠にしていない。

推奨構成は、Firebase Authenticationによる人間認証、UserManager DBを正本とする権限管理、Firebase Custom Claimsによる通常API認可、Entra Client CredentialsによるM2Mである。UserManagerは独立したContainer Apps Consumption、Min 0 / Max 1を維持する。

重要な結論は次のとおり。

1. **Writer剥奪の意図的な遅延は許容しない。** 共有カタログ更新・インポート実行・Admin操作は毎回最新DB権限を確認する。通常閲覧と単件の個人データ操作だけはJWTで継続し、利用停止の反映に残存トークン有効期間を許容する。
2. **招待URLとメール一致だけでは登録しない。** 初期版は全員を管理者承認制とし、既知の連絡経路で本人と受諾セッションの確認コードを照合する。メール所有確認が必要な場合は管理者が招待先メールへ別の確認チャレンジを手動送信する。
3. **DB更新と同期予定を同一トランザクションで確定し、Firebase失敗でDB権限を戻さない。** 重要APIは最新DB・紐付け・バージョンを照合し、同期失敗でも剥奪が有効になる。
4. **Sparkを厳守する初期採用はサービスアカウントJSONキー。** WIFは公式の構成要素は確認できるが、ACA上の接続と課金分離は未検証。同じFirebaseプロジェクトの課金有効化はSpark要件と衝突するため、検証済みとして採用しない。
5. **UserManagerが起動できない・DBに接続できない場合、重要操作は503で拒否する。** 既存JWTの通常映画閲覧・単件個人操作は可能。UIのプロフィール取得失敗でアプリ全体を登録画面へ飛ばさない。
6. **既存IDには二種類のGUIDがある。** UserManager PKと映画個人データのOIDを両方維持するには対応表が必要。単純なClaimの差し替えでは移行できない。
7. **外部の人間用APIと内部M2M用APIはURL・ポリシーを分ける。** 同じエンドポイントで二つのIdentityを合成する構成を避ける。M2Mに人間のAdminロールを付与しない。

### 設計成立の前提・実装開始前の解消事項

| 優先度 | 確認・解消事項 | 合格条件 |
|---|---|---|
| 必須 | 実DBのUserManager.UserIdとEntraObjectId、映画個人データUserIdを読み取り照合 | 一意な対応表、孤立OID一覧、重複・衝突ゼロ。メールから推定しない |
| 必須 | Entraの現行API audience、tenant、トークンversion、M2M appid/azp、実際のapplication permission | 秘密を除いた実トークンのクレーム構造とアプリ登録manifestで確認。コード中の値だけでは確定不可 |
| 必須 | Firebase Spark、Google/Microsoft provider、同一メールで別UIDを許す設定 | 自動メール統合を前提にせず、未招待UIDには権限が付かないことを実機確認 |
| 必須 | 本番UIドメイン、認証helperの同一オリジンproxy | iOS Safari/Chromeでredirect・復帰・複数タブが動く |
| 必須 | サービスアカウント最小権限、キー保存・更新手順 | 本番キーをGit・イメージ・CIログに残さず、更新と旧キー無効化を演習 |
| 必須 | 最新権限照会による可用性・失効境界の受容 | Writer/AdminはFail Closed、通常操作は停止後最大約1時間＋時刻許容の残存を明示して受容 |
| 必須 | 既存Azure構成と無料枠の使用状況 | 実リソース一覧・利用明細でCPU/メモリ、SQL、レジストリ、ログ、通信の追加費を確認 |
| 任意・後続 | WIFを別の課金済み管理プロジェクト経由で実現 | Sparkを変更せず、実ACA上で取得・更新・再起動後の自動更新が成功するPoC |

本書ではAzure/Firebase管理プレーンや本番DBにアクセスしていない。したがって実際の配置・課金残量・provider設定・資格情報の動作確認を「確認済み」とはしない。

# A. 現状調査報告

## A1. 現在の構成

| プロジェクト | 現行の役割・確認結果 |
|---|---|
| `src/moviecollector.ui` | React 19 / TypeScript 6 / Vite。MSAL Browser・Reactを利用。三つのAPIへブラウザから直接Bearer送信 |
| `src/MovieCollector.API` | ASP.NET Core / EF Core SQL Server。カタログと個人データ。全ControllerにReader、共有更新にWriter追加 |
| `src/MovieRegister.API` | 人間による登録・CSV/JSON/textインポート、タスク管理。全ControllerにWriter。下流MovieCollectorへEntra M2M |
| `src/ImportService/MovieRegister.Core` / `MovieRegister.CLI` | MSAL ConfidentialClientでAcquireTokenForClient、HTTP DelegatingHandlerでBearer付与。CLIはMovieCollectorを呼ぶ |
| `src/UserManager/UserManager.API` | SQL ServerのUsers・UserAuditLogs、プロフィール・Blobサムネイル、Admin管理、Graph招待・アプリロール同期 |
| `src/Shared/MovieCollector.ServiceDefaults` | Entra JWT・共通RBAC、CORS、OpenAPI、起動時マイグレーションなどの共通登録 |
| `src/CatalogService/MovieCollector.AppHost/AppHost.cs` | AspireでCollector/Register/UserManagerを起動。クラウド配置定義ではない |
| `src/Web/MovieRegistry.E2EHost` | Testing環境で認証handler・DB・外部サービスを差し替える独立ホスト。SQLiteと独自のテストBearer |
| `.github/workflows/ci.yml` | テスト・Dockerビルド、4イメージをGHCRへpush。Azureへのデプロイ設定は確認できない |

設計採用時点のアプリケーションリポジトリからは、Azure の配備構成、レジストリ、リソースの割り当て、DB SKU を確定できなかった。

## A2. 認証・認可の実装と変更要否

以下はリポジトリ相対パス。主要箇所は同一コミットのGitHubリンク、詳細なHTTP操作は付録1に列挙する。

| パス／クラス | 現行の処理 | 変更要否・方針 |
|---|---|---|
| `src/moviecollector.ui/src/auth/EntraAuthProvider.tsx` | PublicClientApplication、MsalProvider、loginRedirect、silent取得失敗でpopup。UIのuserIdはhomeAccountId | 置換：FirebaseAuthProvider。UIDとapp_user_idを区別 |
| `src/moviecollector.ui/src/auth/msalConfig.ts` | VITE_AZURE_*、localStorage共有、API scope未設定時User.Read | 削除・Firebase公開設定へ。Graph tokenを自APIへ送るfallbackは廃止 |
| `src/moviecollector.ui/src/auth/AuthProvider.tsx` / `src/moviecollector.ui/src/models/auth.ts` | TokenProviderをCollectorとUserManagerへ注入 | 再利用、provider引数・状態を拡張。accessTokenの実体はFirebase ID token |
| `src/moviecollector.ui/src/main.tsx` / `src/components/auth/AuthCallbackHandler.tsx` | Entra provider組み込み・ログイン後遷移 | Firebase初期化・redirect復帰へ変更 |
| `src/moviecollector.ui/src/auth/roles.ts` / `src/components/routing/RouteGuards.tsx` | Reader=User/Writer/Admin、Writer=Writer/Admin、Adminのみ | 階層維持。認証済みと招待済みを別状態にし、招待前画面を通す |
| `src/moviecollector.ui/src/contexts/UserProfileContext.tsx` | 取得エラーをuser=nullへ変換。アカウント変更時の状態リセットが不十分 | 必須変更：404・403・503を区別、UID切替時にキャッシュ破棄 |
| `src/moviecollector.ui/src/services/httpClient.ts` / `userManagerClient.ts` / `userService.ts` / `importTaskService.ts` | API別URLへBearerを付与。プロフィール自己登録もある | token取得・401限定再取得、URL allowlist、招待導線に変更 |
| `src/moviecollector.ui/src/services/adminUserService.ts` / `src/pages/UserManagementPage.tsx` / `src/components/usermanagement/*` | Entra招待を伴う作成・ロール変更・削除 | 招待・承認・停止・同期状態UIへ。既存レイアウト活用 |
| `src/Shared/MovieCollector.ServiceDefaults/ApiStartupExtensions.cs` | AddMicrosoftIdentityWebApi、既定Bearer、MapInboundClaims=false、RoleClaimType=roles | 二つの名前付きスキームに分離。共通的なJWT登録は共有可 |
| `src/Shared/MovieCollector.ServiceDefaults/Authorization.cs` | RequireRoleだけのReader/Writer/Admin | 人間用スキーム明示、最新権限Requirement、独立M2M policyへ変更 |
| `src/MovieCollector.API/Program.cs` / `src/MovieRegister.API/Program.cs` / `src/UserManager/UserManager.API/Program.cs` | 共通Entra登録、MapControllers全体Reader/Writer | 全体への旧ポリシー強制を除去し、各操作を明示。招待はReader不要 |
| `src/MovieCollector.API/Controllers/*Controller.cs` | 詳細は付録1。裸の[Authorize]は確認範囲でなし。属性なし操作もProgramで保護 | 全操作のeffective policyを更新。デフォルトは拒否 |
| `src/MovieCollector.API/Controllers/UserContextHelper.cs` | oid/objectidentifierをGUIDとして所有者IDへ | Firebase app_user_id→Collector内の旧データ所有者IDへ変換。oid fallback禁止 |
| `src/MovieRegister.API/Controllers/MoviesController.cs` | oid、なければメール/sub等から決定論的GUID | 削除：本人とM2M実行主体を明示する。メール由来GUIDは禁止 |
| `src/MovieRegister.API/Controllers/ImportTasksController.cs` | Writer全員へ一覧/詳細/キャンセル。依頼者一致検証なし | 依頼者・権限を明示。過去タスクのID移行も必要 |
| `src/ImportService/MovieRegister.Core/Services/EntraIdTokenProvider.cs` | Client SecretのCCF、MSAL cache | 維持。サービス別audienceのtoken providerを分ける |
| `src/ImportService/MovieRegister.Core/MovieRegisterApi/EntraIdAuthorizationHandler.cs` | Enabled時Bearer付与 | 維持。本番でEnabled=falseなら起動を拒否 |
| `src/ImportService/MovieRegister.Core/MovieRegisterApi/MovieRegisterApiClient.cs` | genres/series/persons/movies/production-companies/tagsと画像の下流操作 | 内部M2M URLへ変更。ドメイン処理は再利用 |
| `src/ImportService/MovieRegister.CLI/Program.cs` / `src/MovieRegister.API/Program.cs` | 上記M2M clientをDI登録 | 維持・設定分離。Firebaseへ移行しない |
| `Directory.Packages.props` / 各csproj / UI package・lock | Microsoft.Identity.Client/Web、Graphなど | .NET側MSAL/WebはM2M用維持。Graphは人間管理切替後除去。Firebase Admin追加 |
| `src/moviecollector.ui/Dockerfile` / `nginx.conf` / `.github/workflows/ci.yml` | Viteビルド時Azure公開変数、nginx SPA fallback | Firebase公開変数と同一オリジン認証helper proxy。Secretをbuild argsへ渡さない |
| `src/Web/MovieRegistry.E2EHost/*` / UI e2e | oid/rolesを持つ独自Bearer、外部Entraスタブ | 人間/M2Mの両モードへ更新。production assemblyに含めない |

主要コード：共通認証登録、ポリシー、OID直接利用、MSAL。

`src/MovieCollector.API/Application/Services/TagService.cs`には`MapTagDTOEndpoints`というMinimal API定義が残るが、確認した起動コードに呼び出しはない。移行時に未使用定義を公開対象へ紛れ込ませない。開発用health/Swagger、匿名サムネイルも認可棚卸し対象に含む。

## A3. UserManagerの実態

基点パスは`src/UserManager/UserManager.API/`。

| パス | 調査結果 | 設計での扱い |
|---|---|---|
| `Domain/Entities/User.cs` | UserIdは独自GUID、EntraObjectId別保持、Email/UserName/ThumbnailUrl/Role/Status/LastLoginAt/CreatedAt/UpdatedAt | 既存PK維持。OIDは移行履歴としてnullable化 |
| `Infrastructures/Repository/UserDbContext.cs` / `UserRepository.cs` | NEWSEQUENTIALID、EntraObjectIdとEmail一意、UsersとUserAuditLogsのみ | 再利用。Identity・Invitation・ClaimsSync追加、rowversion追加 |
| `Application/Services/UserService.cs` / `Controllers/UsersController.cs` | oidでプロフィール照合、POST自己登録、PUT連絡先更新、thumbnail入出力 | 招待なし自己登録を閉じる。app_user_id/UID紐付け照合へ変更 |
| `Application/Services/AdminUserService.cs` / `Controllers/AdminUsersController.cs` | Graph招待、DBユーザー作成、ロール変更、削除。自己降格/最後のAdmin保護あり | 業務枠を再利用。最後のActive Adminを同時更新でも保護。物理削除より停止を優先 |
| `Infrastructure/Entra/GraphEntraSyncService.cs` / `GraphOptions.cs` / `Application/Interfaces/IEntraSyncService.cs` | Graph Invitations（メール自動送信=true）、roles割当、補償削除。User→User、Writer→User+Writer、Admin→3種 | 人間管理から除去。M2M用アプリ登録・権限は削除対象外 |
| `Application/Services/AdminUserService.cs` | ロールDB更新後Graph失敗ならDBを戻す。削除はGraph→DB、監査記録失敗はログのみ | Firebase移行では採用しない。DB正本と同期予定・成功監査を原子的に保存 |
| `Infrastructure/Storage/AzureThumbnailStorageService.cs` / `Application/Mappers/UserMapper.cs` | Blob名`thumbnails/{UserManager.UserId}`。DTOの画像URLも内部GUID。GETはAllowAnonymous、public 1年cache | Blobパス維持。プロフィール画像は意図的に公開扱いとし機密を置かない。短期cacheへ変更推奨 |
| `Program.cs` / `Dockerfile` | 独立コンテナ、SQL Server、Blob、Graph Secret。起動時Migrationは設定既定true | 独立維持。本番の起動時Migrationをfalseにして別工程へ |

現在はサービス間でUserManager DBを直接共有する実装やMovieCollector→UserManagerの同期問い合わせを確認しなかった。新たな重要権限確認は一方向の依存として導入する。

## A4. UserId/OIDの全体影響

**UserManager内部GUIDと、MovieCollector側の「UserId=OID」は同じ値ではない。** 実DBで偶然一致するとは仮定しない。

| データ・箇所 | 現行ID | 影響と変更 |
|---|---|---|
| UserManager Users.UserId | 内部GUID | 不変。Custom Claimsのapp_user_idに採用 |
| UserManager Users.EntraObjectId | Entra OID | 移行対象の本人照合と旧所有者対応にのみ残す |
| `Domain/Entities/UserMovieOwnership.cs` | OID。MovieIdとの複合PK | 値を変更しない。内部GUID→旧OID対応でアクセス |
| `Domain/Entities/UserMovieWishlist.cs` | OID。MovieIdとの複合PK | 同上 |
| `Domain/Entities/UserMovieReview.cs` | OID。評価・レビュー | 同上 |
| `Domain/Entities/UserPersonReview.cs` | OID。人物評価・内部メモ | 同上 |
| `MovieCollector.API/Controllers/UserDashboardController.cs` / `MoviesController.cs` / `User*Controller.cs` | helperでOID取得、検索の所有・Wishlist・評価sortにも使用 | 対応後のDataOwnerIdでクエリ。M2Mでは個人装飾も返さない |
| `MovieCollector.API/Application/Services/User*Service*.cs`、`Infrastructures/Repository/User*Repository.cs`、`Application/Mappers/User*Mapper.cs` | GUIDパラメータと複合キー | クエリの所有者条件を維持。入口のID変換・DTO露出の意味を整備。詳細参照ファイルは付録2 |
| `MovieCollector.API/Infrastructures/Repository/MovieContext.cs` | 上記4テーブルの複合キー、映画/人物FK。UserManagerへのFKなし | キー変更不要。ローカル対応表だけ追加 |
| `MovieRegister.API/Domain/Entities/ImportTask.cs` | RequestedByUserIdはOID、なければ別claim由来GUID | 旧列保存。新たにActorKind、RequestedByAppUserId、RequestedByClientId、RequestedClaimsVersion。過去分を一括対応、推定不可はAdmin限定 |
| UserManager thumbnail | 内部GUID | パス・既存画像維持 |
| UserManager UserAuditLogs.ActorUserId / TargetUserId | コメント・処理上OID。対象作成失敗はGuid.Empty | 過去行を改変しない。ID種別をLegacyEntraOidと記録し、新行をInternalUserIdへ明示 |
| UI AuthContext.userId | MSAL homeAccountId | Firebase UIDと内部GUIDの別fieldへ。GUIDとして利用しない |
| UI一覧条件等の個人設定 | `useListCondition.ts`等は画面状態。サーバーの独立UserSettings/Favoritesテーブルは確認できず | 未実装のFavorites等を移行済みと書かない。プロフィールEmailは連絡先でありログイン本人証明には使わない |

既存の映画所有・評価・レビュー・Wishlist・人物レビューは残す。未知のOID、欠落プロフィール、ID衝突を移行時に検出し、別人のデータへ自動割当しない。

# B. 目標アーキテクチャ設計書

## B1. 境界と依存関係

```mermaid
flowchart TD
  UI["React UI"] --> FA["Firebase Authentication"]
  UI -->|Firebase ID token| MC["MovieCollector.API"]
  UI -->|Firebase ID token| UM["UserManager.API"]
  UI -->|Firebase ID token| MR["MovieRegister.API"]
  UM -->|Admin SDK| FA
  UM --> UDB["UserManager DB"]
  MC --> MDB["Movie DBと旧所有者対応表"]
  MC -->|重要操作の権限照会| UM
  MR -->|重要操作の権限照会| UM
  MR -->|Entra M2M| MC
  CLI["登録CLI"] -->|Entra M2M| MC
  EN["Microsoft Entra ID"] -->|CCF token| MR
  EN -->|CCF token| CLI
```

人間認証のissuerはFirebase、M2Mのissuerは既存Entra tenant。FirebaseのGoogle/Microsoft provider設定とM2M用Entra登録は別物である。UserManagerはMovieCollectorを呼ばず循環依存を作らない。UserManager DBを他サービスから直接参照しない。

Collectorの旧所有者対応は移行時の不変なprojectionであり、ロール・Status等の正本を複製しない。通常APIはUserManagerにもFirebase管理APIにも問い合わせず署名済みJWTで認可する。重要APIだけがUserManagerに依存する。

共有してよいものはスキーム名・ロール名・policy名、JWT構文検証、通信DTO・HTTP client、メトリクス仕様。招待・本人確認・ロール変更・同期・最後のAdmin保護といったドメインロジック、UserDbContext、Entity、RepositoryはUserManagerの内部に保つ。

## B2. Firebaseフロントエンド

### 方式の比較と採用

| 方式 | 長所 | 課題 | 結論 |
|---|---|---|---|
| popup | 実装が簡単、画面状態を保ちやすい。Firebase公式がredirectの代替として提示 | モバイルの操作感、popup blocker、ユーザー操作後のawaitでブロックされることがある | デスクトップの補助ボタンとして可 |
| redirect＋既定の別authDomain | モバイルで自然 | third-party storage制限でSafari/現行Chrome等の本番動作に条件あり | そのままは採用しない |
| redirect＋UIと同一オリジンの認証helper proxy | モバイルで自然、third-party storage依存を避ける | nginx proxy、TLS/DNS、provider redirectの設定確認が必要 | **本番の標準として採用** |

既存nginxで`/__/auth/`のGET/POSTを固定の`https://<project-id>.firebaseapp.com/__/auth/`へ透過proxyする。302転送では代替できない。Firebase `authDomain`をUIドメインに設定し、必要な認証helper/config取得先は公式手順に従う。ホスト名をユーザー入力から組み立てない。OAuth callbackにはSPA fallback、アプリのBearer付与、長期cacheを適用しない。Firebase Hostingサービスの追加利用は不要。[F4]

設定未完了時の暫定popupは選択肢だが、redirectが全ブラウザで動作確認済みと誤記しない。実装PR完了条件にiPhone Safari実機確認を含める。

### 状態とtokenの扱い

- modular Firebase JavaScript SDKを追加。initializeApp/getAuthは一度だけ実行。GoogleAuthProvider、OAuthProvider('microsoft.com')を使用。独自パスワード・SMS・匿名認証は有効にしない。
- 永続化は同一オリジンの`browserLocalPersistence`を明示し、`onIdTokenChanged`で認証復元・更新・ログアウトを購読。初期復元終了まで未ログイン扱いでredirectしない。別タブへのログイン・ログアウト反映も確認する。[F5]
- AuthContextは`firebaseUid`、`appUserId`、`role`、`claimsVersion`、`isLoading`を分ける。roleの一値を既存UIのroles配列へ変換し階層を維持。UIDをGUIDにparseしない。
- Firebaseログイン済みでもrole/app_user_idなしは「招待前」。`/invite/accept`・`/registration-pending`・ログアウトへアクセスできる。未招待者を自動作成・Active化しない。
- 通常HTTP呼び出し直前に`getIdToken()`。ID tokenはFirebase SDKの管理に任せ、アプリ独自localStorageへ複製しない。M2M tokenやGoogle/Microsoft access tokenはブラウザへ渡さない。
- 401のみforce refreshを最大1回。401再発は再ログイン。403は権限不足、`claims_stale`なら最大1回refresh、503は一時停止として再試行導線。書き込みの自動再送は安全な冪等キーがある場合だけ行う。
- 招待受諾・同期完了後はユーザー操作または短い上限付きpollで状態を取得し`getIdToken(true)`。常時pollや無制限refreshをしない。
- ProfileContextはUID切替時に旧データ・in-flight応答を無効化する。404未登録と503障害を分け、JWTの有効な利用者はUserManager一時障害時も映画画面へ入れる。
- signOut後に画面データを破棄する。アプリのログアウトは他タブへ共有するが、Google/Microsoft全体のSSOセッションを必ず消すものではない。盗まれたJWTの即時無効化にもならない。
- 招待tokenはURL fragmentで受け取り、最初にメモリへ移してhistory.replaceStateで消す。redirectを跨ぐ場合だけ短時間sessionStorageに保管し復帰後削除。第三者スクリプト・アクセス解析・Refererへの流出を防ぐ。戻り先は同一オリジンの許可pathのみ。
- ログイン画面にGoogle/Microsoftの選択、popup中止・組織管理者制限・secret期限切れ等の識別可能なメッセージを用意。内部例外やtokenを画面へ出さない。

### Microsoft provider

Firebase専用のWeb OAuthクライアントを新たに登録する設計とし、既存M2M登録を変更して多目的化しない。対応アカウントは「任意の組織ディレクトリ＋個人Microsoftアカウント」、tenant指定はcommon相当。特定tenantだけへの固定はしない。組織の同意制限・Conditional Access等で利用できない場合は管理者対応が必要。[F6]

Redirect URIはFirebaseコンソールで表示された値を正とする。既定では`https://<project-id>.firebaseapp.com/__/auth/handler`、同一オリジンproxy採用後は`https://<ui-host>/__/auth/handler`を登録し整合させる。SPAクライアントとしてSecretをUIへ入れず、MicrosoftのClient ID/Client SecretをFirebaseのMicrosoft provider設定へ登録する。

最小のsignin用途のみとし、Microsoft Graphの追加権限は要求しない。FirebaseはMicrosoft access token単体を本人証明にした手動signinを推奨しておらず、SDKのend-to-end OAuthを使う。Secretは期限30日前/7日前に手動運用台帳で確認、新Secret作成→Firebase設定更新→Google/個人Microsoft/組織Microsoft試験→旧Secret削除。WIFを採用しても、このOAuth Secretは別途必要である。[F6]

## B3. JWT・ClaimsPrincipal・ポリシー

### 二つのスキーム

| 項目 | FirebaseHuman | EntraM2M |
|---|---|---|
| 対象 | Firebase ID token | Entra access token（Client Credentials） |
| issuer | `https://securetoken.google.com/<project-id>`完全一致 | 固定tenantのv1/v2を現行実tokenで確定。commonや任意tenant禁止 |
| audience | Firebase project IDの一値 | 対象APIの既存audience。UserManager用は独立audienceが望ましい |
| 署名・鍵 | RS256、Firebaseの公開鍵、kid | Microsoftのtenant metadata/JWKS、許可algorithm |
| inbound mapping | false | false |
| role claim | `role`の一値 | 人間RoleClaimTypeとして参照せず、専用permission requirementが`roles`を読む |
| user識別 | sub=Firebase UID、app_user_id=内部GUID | tid＋appid(v1)/azp(v2)、service principal oidは実行主体 |
| 追加条件 | iat/auth_time、sub非空、claim型、許可provider | `idtyp=app`、scpなし、appid/azp allowlist、application permission |

Firebase通常検証はASP.NET Core JwtBearerを採用し、Admin SDKはUserManagerで管理操作・失効確認に使用する。Firebaseの仕様に従って署名、issuer、audience、exp、iat、auth_time、sub（非空・128文字以内）を検証する。`alg=none`、未知のkid、別プロジェクト、custom tokenをID tokenとして受け入れない。[F1]

公開鍵は固定URL`https://www.googleapis.com/robot/v1/metadata/x509/securetoken@system.gserviceaccount.com`から取得。HttpClientとprocess-wide cacheを再利用し、Cache-Control max-ageに従う。未知kidではsingle-flight更新と最短間隔を設ける。ヘッダーのjku/x5uや未検証issuerで任意URLへアクセスしない。期限切れcacheや起動直後に鍵取得できない場合は検証不能として拒否し、インフラ障害は503、token不正は401に区別する。ディスカバリURLを使う実装に変更する場合も鍵取得の同等性を検証する。デフォルトのClockSkew 5分を使わず30秒としUTC同期を監視する。

JwtBearerが署名等を検証した後でClaim構文を検査する。招待前の正常ID tokenではアプリ独自claimが欠落するため、認証handlerでは存在するclaimの型だけを検査し、role/app_user_id/claims_versionの必須条件はHumanReader以上のpolicyで適用する。FirebaseSignedInはそれらの欠落を許す。ClaimsPrincipalはこのスキームのClaimsIdentityだけから作り、別スキームのclaimをコピーしない。roleはUser/Writer/Adminの一値だけ、app_user_idは非空GUID、claims_versionは正の整数（JSON number、安全な整数範囲）とする。欠落したUID/claimをメール・OID・subのハッシュから補わない。

Entraでは現行のMicrosoft.Identity.Webを名前付きEntraM2Mとして再利用し、M2Mに必要なapplication permissionを明示する。`idtyp`はresource側optional claimとして追加する設計。既存tokenに未出力ならリリース前にアプリ登録設定・再発行を行い、scp欠落だけでapp-onlyと判定しない。[M1][M2]

### Custom Claims

```json
{
  "role": "Writer",
  "app_user_id": "b1c0d4d1-1111-4222-8333-112233445566",
  "claims_version": 12
}
```

roleは階層展開せず最上位の一値。app_user_idはUserManagerの既存PK。claims_versionはDBとの最新照合・同期観測に必要で、通常APIがDBを見ずに最新versionを判断できるという意味ではない。プロフィール、Email、招待token、M2M権限は入れない。おおむね150 bytes以下の小さなpayloadにする。

Custom Claimsは1000 bytes以内、予約名を避け、SetCustomUserClaimsはオブジェクト全体を上書きするためUserManagerを唯一のwriterとする。他サービスが一部claimだけを並行更新する設計は禁止。通常次のID token取得時に反映され、force refreshも利用できる。[F2]

Pending/停止/削除済みではroleを配布しない。app_user_idとclaims_versionのみ配布するかclaims全体を空にするが、初期案では診断のため前二者を残す。認可上はroleなしで必ず拒否する。

### Authorization Policy

| Policy名（提案） | スキーム | 条件 |
|---|---|---|
| FirebaseSignedIn | FirebaseHuman | 正常token＋Google/Microsoft signin、role未配布でも可。招待・自分の状態取得のみ |
| HumanReader | FirebaseHuman | role=User/Writer/Admin＋app_user_id・versionの構文 |
| HumanPersonalWrite | FirebaseHuman | HumanReader＋対象個人データの所有者検証 |
| HumanWriterCurrent | FirebaseHuman | tokenのWriter/Admin＋UserManagerで最新Role・Active・UID紐付け・version一致、失効確認 |
| HumanAdminCurrent | FirebaseHuman | tokenのAdmin＋UserManager DB最新Admin、Active、UID紐付け、version一致、失効確認 |
| HumanCurrent | FirebaseHuman | ロール階層はReader、最新Active・UID紐付け・version。bulk個人更新など |
| M2MCatalogImport | EntraM2M | app-only＋許可client＋`Catalog.Import`。列挙したカタログ入出力だけ |
| M2MAccessCheck | EntraM2M | UserManager audience＋許可サービス＋`UserAuthorization.Check`。状態照会専用 |
| M2MClaimsReconcile | EntraM2M | 専用保守caller＋`Claims.Reconcile`。DB所望値を同期するだけで権限指定不可 |

Reader=三Role、Writer=Writer/Admin、Admin=Adminを維持する。旧policy名は互換aliasを作る場合もFirebase限定とし、M2Mへ流用しない。

**全Controllerへの旧Reader/Writer強制と、個別の新policyを重ねない。** 招待がroleなしで到達できなくなり、複数schemeが合成される事故の原因になる。すべての操作に単一の明示policyを割り当てる。FallbackPolicy/DefaultPolicyは拒否。起動時またはテストでController actionのpolicy未指定・匿名例外の増加を検出する。scheme選択失敗後に他issuerへ順番にフォールバックしない。[M3]

### API境界の対応

| API群 | 認証・policy | 最新状態 | 所有者検証 |
|---|---|---|---|
| Collector `/api/v1`カタログGET | HumanReader | JWTのみ | 検索個人装飾のみ本人に限定 |
| Collector `/api/v1`共有更新・画像・放送 | HumanWriterCurrent | 毎操作 | カタログ資源ID整合も検証 |
| Collector `/api/v1/users/me/**` GET/単件PUT/DELETE | HumanReader / HumanPersonalWrite | JWTのみ | canonical→DataOwnerIdで必須 |
| Collector 個人bulk更新（previewを除く） | HumanCurrent | 毎操作 | 必須 |
| Register `/api/v1/movies/**`登録・インポート | HumanWriterCurrent | 受付・実行時 | 実行主体を保存 |
| Register `/api/v1/tasks/**` | HumanWriterCurrent | 毎操作 | 本人のtaskのみ。別人の管理は別Admin API |
| UserManager `/api/v1/users/me` | FirebaseSignedIn | 自身のDB状態を取得 | UIDから解決、未登録404 |
| UserManager プロフィールPUT/thumbnail POST | HumanCurrent | UserManager DB | 本人のみ |
| UserManager `/api/v1/admin/**` | HumanAdminCurrent | 毎操作、変更と同一DB transactionで再確認 | 内部UserId |
| UserManager 招待受諾/自分の申請状態 | FirebaseSignedIn | 招待DB・Firebase provider情報 | サーバー取得UID |
| Collector `/internal/v1/catalog/**` | M2MCatalogImport | サービスpermission、human taskは別途最新actor確認 | 個人データ機能を提供しない |
| UserManager `/internal/v1/authorization/check` | M2MAccessCheck | 毎回DB/Firebase | 入力userTokenを独立検証 |
| UserManager `/internal/v1/claims/reconcile` | M2MClaimsReconcile | DB所望値のみ | 一括件数制限 |

公開と内部のcatalog操作は別Controller/routeで同じServiceを利用し、二重の業務実装を避ける。現行M2M呼出しはURL prefixを更新し、アプリ登録、CCF、MSAL cache、登録orchestratorを再利用する。内部経路を人間のAdmin tokenで呼んでも401/403。Entra tokenで`users/me`やAdmin管理に到達しても401/403となる。

## B4. UserManagerによる最新権限の確認

Collector/RegisterはHTTP BearerにUserManager向けEntra token、JSON bodyの`userToken`に元のFirebase tokenと固定actionを入れて内部照会する。userTokenをログ・trace・例外に出さず、TLS、短いtimeout、body上限16KiBを設定する。UserManagerはFirebase署名・失効を検証し、UID→UserIdentities→Usersの一致を確認する。app_user_id、roleの許可集合、claims_version=DesiredVersion、Active、SessionValidAfterを比較する。重要操作の昇格を同期確定前に許可しないため、実行者本人のSyncedVersion=DesiredVersionかつ同期状態InSyncも要求する（対象ユーザーの同期エラーは管理者自身の権限確認とは区別する）。リクエストのUserIdだけを信用しない。応答は`allowed/reason/currentVersion/decisionId`だけで、権限を与える新JWTや再利用可能な許可券は発行しない。

Admin操作はUserManager自身が処理するため内部HTTPは不要。失効検証後、DB更新transactionの中で実行者のAdmin・Active・versionを再確認する。実行者行の共有/更新競合を制御し、剥奪commitより後に新たな管理変更が確定しないようにする。HumanCurrentにも重要操作として同じFirebase失効確認を適用する。最後のActive Adminの降格・停止・削除は全管理者変更共通のDBロックとserializable相当の保護で検査する。

最新権限の成功応答はキャッシュしない。サービスtokenと公開鍵のcacheは別途可能。UserManager scale-to-zeroはHTTPで起動されるが、timeout時は503 Retry-After、許可へfallbackしない。最初の起動待ちだけ最大10～15秒の予算を設け、以降の処理は短く制限する。時間値は実測後調整する。

遠隔の「許可照会→Collector DB更新」の間には分散トランザクションがない。**Writer剥奪の即時性は、DB剥奪commit後に開始された認可判断を拒否する意味**であり、すでに認可済みのin-flight書込みが完了する可能性は残る。これも絶対に禁止するなら中央ロック/協調commitが必要で小規模設計を越える。UserManager内のAdmin変更では同一DB transactionでより厳しく防ぐ。

## B5. 招待・本人確認・有効化

管理者が招待 URL を発行し、招待する本人に共有する。利用者がリンクを開き、招待先と一致する確認済みの Firebase アカウントでログインすると、Web が招待を受諾して登録する。従来の承認待ちの申請は、同じアカウントで有効なリンクを開き直すと自動登録できる。[招待登録](UserManagerInvitationRegistration.md) [従来の招待承認](UserManagerInvitationApproval.md)

- 受諾には有効な 256 bit の単回トークンが必要。招待は既定で 72 時間有効で、管理者が取り消せる。再発行は古いトークンを無効にする。DB にはトークンの SHA-256 ハッシュのみを保存する。
- 停止・失効を Firebase Admin SDK で確認し、署名済みのサインインプロバイダーの連携先メールと最新の確認済み Firebase メールが、どちらも招待先と一致することを要求する。ローカル部は保持し、前後の空白とドメイン表記を正規化する。
- 同じ Firebase UID を別の内部ユーザーに結び付けない。移行先の既存内部 ID は招待を発行する管理者が指定する。新規ユーザーの内部 ID は DB が採番する。
- 受諾・取消・再発行・管理者承認は、同じ招待 ID の操作を直列化する。申請者の操作受付は Firebase UID 単位で直列化する。ユーザー、UID の紐付け、招待の消費、同期予定と監査を同じ DB トランザクションで確定し、その後に Firebase の権限を同期する。同じ本人による再送でユーザーは重複しない。


## B6. データモデル・既存データ維持

### UserManager DB

| テーブル | フィールド・制約（既存を再利用するものは維持） |
|---|---|
| Users | **UserId GUID PK不変**、Email nvarchar(256)（連絡先）、NormalizedEmail、UserName(100)、ThumbnailUrl、Role(16)、Status(24)、LastLoginAt、CreatedAt/UpdatedAt UTC、RowVersion、SessionValidAfter UTC。EntraObjectIdはnullable化し移行履歴として保存 |
| UserIdentities（新規） | Id GUID PK、UserId FK、IdentityProvider=`Firebase`、Issuer=`https://securetoken.google.com/<project>`、ExternalUserId nvarchar(128)=UID、CreatedAt、RevokedAt。Issuer＋ExternalUserId一意。ActiveなUserId＋IdentityProviderは一意 |
| UserInvitations（新規） | Id GUID、Email、TokenHash binary(32)一意、InitialRole、TargetUserId nullable、ExpiresAt、AcceptedAt、RevokedAt、CreatedBy、CreatedAt、CandidateFirebaseUid、CandidateProvider、CandidateProviderSubject、ClaimedAt、VerificationMethod、VerificationChallengeHash、VerificationExpiresAt、VerifiedAt、ApprovedBy/At、RowVersion。Raw secretなし |
| ClaimsSyncState（新規） | UserId PK/FK、DesiredVersion bigint、SyncedVersion bigint nullable、Status、PendingActions（Claims/Disable/Enable/Revoke）、LastAttemptAt、NextAttemptAt、AttemptCount、LastErrorCode、UpdatedAt、RowVersion。過去payloadを保存せず現在のUsers/Identityから再構成 |
| UserAuditLogs（既存拡張） | 既存列維持、ActorIdKind/TargetIdKind、ActorFirebaseUid、CorrelationId、OperationId、DesiredVersion、確認方法・変更前後・結果を追加。Action/Result列の長さも新しいevent codeに合わせて整備する。成功監査は業務更新と同transaction。secret・token・生例外なし |

UsersのStatusはInvited/PendingApproval/PendingActivation/Active/Suspended/Deleted。syncのPending/Error/UnknownをUsers.Statusへ混ぜず、利用可否と外部配布状態を分ける。Roleは三値だけ。Email一意は現行互換を維持するが、未検証Emailによる既存ユーザーの更新・統合はしない。問い合わせ用のNormalizedEmail衝突を先に検査し、DB照合順序依存をなくす。

UserIdentitiesのIdentityProviderはGoogle/MicrosoftではなくFirebase。両OAuth providerを同じUIDへリンクしてもこの行は一つ。承認済みprovider情報は招待・監査に記録する。複数Firebase projectを受け付ける設計ではないが、Issuerを一意キーへ含め誤設定を検出する。

### Collectorの旧所有者対応

新規`LegacyUserDataOwners`：`AppUserId GUID PK`、`DataOwnerId GUID UNIQUE NOT NULL`、`CreatedAt`。UserManagerへのDB FKを張らない。**既存ユーザーだけ**、UserManager.UserId→EntraObjectIdの対応を移行CLIで投入する。DataOwnerIdはFirebaseと無関係な不変の旧データキーとして扱う。新規ユーザーは対応表に旧IDがなければAppUserId自身をDataOwnerIdとする。

作業05のスキーマ、解決契約、移行済み判定・完全性gate・再現手順は [LegacyDataOwnerSchema.md](LegacyDataOwnerSchema.md) を参照する。作業06の既定dry-run・指紋付きapply・監査・復旧手順は [IdentityMigrationCli.md](IdentityMigrationCli.md) を参照する。

このfallbackが既存ユーザーへ誤適用されるとデータが消えたように見えるため、対応表の完全性を移行の必須gateにする。既存ユーザーのFirebase紐付け・Claims配布より先に全件検査・投入を済ませる。新規UserIdが既存DataOwnerIdと衝突しないことも検査する。対応表の公開更新APIは作らない。変更はオフライン保守CLIと監査だけ、既存対応の上書きは拒否する。

この一表の追加により、MovieCollector個人テーブルのUserId値、UserManagerのPK、Blobパスの三つを維持できる。app_user_idにOIDを詰めたり、個人データごとにUserManagerへ問い合わせたりする方式は採用しない。

DTOの`UserId`は移行後のAPI契約ではcanonical AppUserIdを返す。DB内部DataOwnerIdをそのままUIのユーザーIDとして露出するMapperを見直す。所有権のWHERE句は常に認証コンテキストから求めたDataOwnerId、対象MovieId/PersonIdの両方。bodyのUserIdは受け取らず、他人のGUIDを指定する経路を作らない。

過去ImportTaskは既存OIDからRequestedByAppUserIdを追加記録する。メール由来決定論的GUID等で一意に照合できない旧taskは履歴を残してAdminのみ閲覧可とし、勝手に利用者へ割り当てない。過去AuditLogsもOIDをcanonical IDに黙って読み替えない。

## B7. 権限変更・停止・失効

### 認可の分類と失効境界

| 操作 | JWTだけでよいか | 最新照会 | 権限変更・停止後の挙動 |
|---|---|---|---|
| 通常カタログ閲覧・個人一覧/検索・単件レビュー/所有/Wishlistの編集 | はい、所有者検証は必須 | なし | 発行済JWTの残存期限まで継続し得る |
| 個人bulk更新 | いいえ | DBのActive・UID/Version | 停止後の新規判断を拒否 |
| Writer共有更新・画像操作・インポート | いいえ | DB Writer/Admin・Active・UID/Version＋Firebase失効 | 降格後の新規判断を拒否 |
| Adminユーザー管理・招待・同期指示・一覧 | いいえ | 同じUserManager DBの最新Admin、必要時再認証 | 剥奪後の管理操作を許容しない |
| プロフィール更新・UID復旧/リンク管理・停止解除 | いいえ | UserManager DB、リンク/復旧は直近再認証と管理者確認 | tokenロールだけで実行させない |
| M2Mカタログ登録 | 人間JWTを使用しない | application permissionとclient識別 | 人間Adminにならず個人データも不可 |

Firebase ID tokenは通常約1時間。Refresh Token失効・アカウント無効化だけで発行済JWTがオフライン検証時に即拒否されるわけではない。通常操作の停止反映は「その時点で既に発行済みのtokenのexp＋30秒」、同期障害中に新しいrole付きtokenが発行され続けるならその分延びる。したがって**Firebaseへの停止・Claims削除・Refresh Token失効が成功するまで、通常操作の残存を単純に1時間以内と保証できない**。[F3]

この制約を受容できない場合は通常操作にも最新Active照会を追加し、UserManager停止中の継続要件を弱める必要がある。本書は小規模・招待制で本人の低影響操作の残存を受容し、重要操作に失効を集中させる。緊急漏洩時はCollectorの人間API全体の一時停止を運用手段として持つ（deny-all構成、全JWTの安全な再ログイン確認まで解除しない）。

### 昇格と降格

昇格：DB role/DesiredVersionをcommit→Claims同期→利用者force refresh。新tokenのRole・VersionとDBが揃うまで新権限は使えない。旧User tokenでDBがWriterだからと昇格させない。

降格：DB role/DesiredVersionをcommitした瞬間から重要判断は旧Role/Versionを拒否。Claims同期失敗でも旧Admin/Writerを許可しない。Refresh Token失効は降格時も実施し再ログインを促す。ただし失効APIでDB剥奪をロールバックしない。新しい低権限の通常tokenを取得できるまで準備中となる可能性を許容する。

```mermaid
sequenceDiagram
  participant A as 管理者UI
  participant M as UserManager
  participant D as User DB
  participant F as Firebase
  participant C as Collector
  A->>M: ETag付きRole変更
  M->>D: 最新Admin検査とRole/Version/監査をcommit
  M->>F: 最新Claims設定と必要なセッション失効
  alt 同期成功
    M->>D: SyncedVersion更新
    M-->>A: 200 同期済み
  else 同期失敗または結果不明
    M->>D: ErrorまたはUnknown記録
    M-->>A: 202 DB変更済み・同期待ち
  end
  C->>M: 旧tokenによる重要操作の照会
  M->>D: 最新Role/Version照合
  M-->>C: 拒否
```

### 利用停止と再開

停止はDB Status=Suspended、Version増加、SessionValidAfter更新と必要外部操作を先にcommit。後続でClaimsからroleを除去、Firebase disabled=true、RevokeRefreshTokens。外部操作ごとに結果を記録し、どれか失敗してもSuspendedを戻さない。DBを先に確認するので重要APIはFirebase障害時も拒否できる。

```mermaid
sequenceDiagram
  participant A as 管理者UI
  participant M as UserManager
  participant D as User DB
  participant F as Firebase
  participant C as Collector
  A->>M: 利用停止
  M->>D: Suspended・Version・失効基準・監査をcommit
  M->>F: role削除・無効化・Refresh Token失効
  M->>D: 各同期結果を保存
  C->>M: 旧JWTで重要操作
  M->>D: 最新Status照合
  M-->>C: 403 停止中
  Note over C,F: 通常JWTのみ操作の残存は別途許容・監視
```

再開は現在のRoleと本人紐付けを管理者が再確認し、disabled解除・Session失効基準維持・Version更新・Claims配布を状態機械で行う。外部有効化が成功する前に利用可能表示をしない。削除済UIDを同メールだけで復旧しない。Firebaseコンソールから直接disabled/revokeされた場合、重要操作はAdmin SDK `VerifyIdTokenAsync(token, checkRevoked:true)`で検出する。Firebase障害で検証できない場合は503。通常APIは同じ即時保証を持たない。

## B8. 同期・競合・Scale to Zero

### DBを正本とする同期

1. Role/Status/Identity変更、DesiredVersion増加、PendingActions、成功監査、OperationIdを一つのDB transactionで保存する。DB失敗ならFirebase更新を始めない。
2. UIDごとにSQLのsession所有application lock等で同期実行を直列化する。Max1でも複数HTTP・rolling revision・Jobが並走し得るのでprocess lockだけに依存しない。DB row lockを長いネットワーク待ち中ずっと保持する方式は避ける。
3. lock取得後に必ず現在のUsers/Identity/DesiredVersionを読み直す。古いjobのrole payloadを再送しない。固定のclaim集合を生成しSetCustomUserClaims、disable/revoke等を実行する。
4. 明確な成功後、DB rowversionとDesiredVersionの一致を条件としてSyncedVersionを進める。途中で新しい変更があれば最新状態を再評価し、古い成功で最新同期完了にしない。
5. Refresh Token失効は呼出すたび失効基準が進み得る。固定したDBのSessionValidAfterを目標として保存し、Firebase側のTokensValidAfterTimestampが既に目標以上なら再度revokeしない。無効化/有効化も最新Statusとread-backで判断する。遅延した旧revoke/disableが可用性を落とす可能性は監査し、過去actionを盲目的に再実行しない。
6. 応答不明・timeoutはUnknown。単純な「失敗だから未反映」としない。GetUserで現在のclaim/statusを読み、現在のDB値へ再調整する。監査と管理画面で所望/確認済version・保留actionを見せる。

`SetCustomUserClaims`にはDBとの分散transactionや独自versionのcompare-and-set保証がない。timeoutした旧remote操作が遅れて完了し、後の成功結果を上書きする可能性を完全には消せない。直列化・最新値再読込・read-back・定期reconciliationで通常の巻き戻しを防ぐが、**結果不明時の外部表示の厳密な単調性は保証しない**。claims_versionと最新DB照合により、遅れて戻った高権限claimで重要操作が通ることは防ぐ。通常Readerの残存リスクはB7の通り。

| 障害ケース | 処理・安全性 |
|---|---|
| DB成功・Firebase成功 | 目標versionを確認して同期済みへ |
| DB成功・Firebase失敗 | DBの変更を維持、Pending/Error、再試行。降格・停止の重要認可は直ちにDB側で拒否 |
| DB失敗・Firebase成功 | 通常フローではFirebase前にDB commitするので開始しない。Firebase成功後の「同期完了記録DB失敗」はあり得るため、read-backして同versionを再送・確認 |
| Firebase timeout/結果不明 | Unknown、現状照会→最新DBへ収束。新たな昇格は同期確定まで保留 |
| 複数role変更 | DB rowversion＋ETagで409/412、version単調増加。UID lockで外部処理を直列化 |
| 古い同期job再実行 | userIdだけを持ち、現在version/roleを読み直す。古いroleを復元しない |
| UserManager停止 | 常駐workerへ依存せず、次回HTTP/保守Jobで再実行。重要操作は503 |
| Firebase障害 | 通常APIはcache内鍵と既存JWTで動作。重要操作の失効照会・同期は503/202で保留 |
| DB障害 | Role変更・招待承認は503、重要認可は503。CollectorのJWT通常操作はUserManager DBに依存しない |
| 同期完了DB書込みだけ失敗 | Firebaseに反映済みでもSyncedVersionを推定で進めず、再読込・再同期。重複更新は同じ目標で冪等 |

### 再試行方式比較と採用

| 方式 | 長所 | 限界・コスト | 採用 |
|---|---|---|---|
| API内の即時再試行 | 追加基盤なし | 長時間待ち、ユーザー終了後の保証なし | 明確な一時失敗だけ1回、jitter付き、合計時間予算内 |
| 管理者の再同期 | 単純、失敗原因を判断できる | 管理者不在時に自動収束しない | 必須UI。DB正本を変える入力なし |
| 外部schedulerからHTTP | 既存schedulerがあれば安価 | credential・監視、GitHub cronなら遅延・停止あり | 既存基盤が確実なら代替可 |
| ACA Scheduled Job | 同じimage/環境・SQLを利用、scale zero中も独立起動 | 小さな実行料金と追加Job定義、Min/Max1より強い排他が必要 | **6時間ごとの補助reconciliationを採用** |
| Queue＋event-driven worker | 耐久性・自動wake | queue・credential・運用が増える | 小規模初期版では不採用 |

API内同期＋管理者再同期を主経路、Scheduled Jobを取りこぼし回復とする。JobはHTTP listenerを立てず同じ同期UseCaseをCLI modeで起動し、DBのdue行を最大50件/実行、全体120秒等で処理して終了。初期cron=`0 */6 * * *`（UTC評価）。常駐HostedServiceで永久pollしない。[A3]

NextAttemptAtは1分、5分、30分、6時間の指数backoffとjitter。常駐processでその時間まで待たずDBへ記録する。Jobの6時間間隔は緊急失効の保証ではなく、重要操作はDBで先に拒否される。同期エラーは管理画面bannerと構造化ログに残し、侵害対応は管理者が即再同期する。キューや新しい常時課金リソースは作らない。

## B9. M2Mフローとインポートの委任

1. 既存CLI/Registerは既存Entra confidential clientから対象APIの`.default`を指定してCCF token取得。Firebaseは関与しない。
2. Collectorの`/internal/v1/catalog/**`がEntraM2Mだけで検証し、client allowlist＋Catalog.Import application permissionを要求する。
3. カタログCRUDは既存Serviceへ委譲。`oid`を個人UserIdへ変換しない。M2M DTOは所有・Wishlist・自分のレビュー等を含まない。
4. UserManager照会は別audienceのtokenを取得。同じtokenをaudienceの異なるAPIへ使い回さない。

現行でM2MにWriter等のapplication roleを割り当てているかは管理プレーン未確認。新設する`Catalog.Import`等はallowedMemberTypes=Applicationだけにする。既存app登録を再利用して必要なapp roleを追加し、Adminを付ける互換対応は禁止。旧Writer app roleは新policyで権限として解釈しない。現在の割当を調べたうえで切替後に不要分を整理する。RegisterとCLIが同じClientIdを共有している場合、tokenから二つの実行バイナリを区別できない。Human task委任用のRegister callerを分離する必要があれば専用Entra app identityを追加し、既存CLI用登録は維持する。登録が別かどうかはmanifest確認gateであり、コード中でサービス名を付けるだけでは解決しない。

人間が起点のインポートは受付時だけの確認では不十分。ActorKind=Human、内部UserId、受付時Version、TaskIdを保存し、実行前・各カタログ書込み前にも最新Active/Writerを確認する。保存したJWTを数時間後に再利用する設計ではなく、受付時に確認済みの主体情報を信頼されたRegisterサービスがM2Mで照会する。別の`/internal/v1/authorization/check-task`でcaller=Register、action固定、内部UserId/versionを検証する。一般ブラウザからこの主体情報を指定するAPIは提供しない。

Collector内部経路がHuman task由来の操作を受ける場合、Register専用callerとtask actor contextを要求し、最新照会不能・停止・降格・version変更なら書き込まない。CLI等のService taskは独立のM2M権限で実行し、人間のUserIdを付けない。worker側だけのチェックを省いて下流M2Mへ権限を載せ替える抜け道を防ぐ。旧taskのpayload永続化・再起動再開という既存課題は今回の認証設計で「解決済み」にせず、実行主体の永続化と復旧時認可のみ必須変更とする。

## B10. API詳細設計

### 共通契約

URLは原則`/api/v1`を維持。以下表のF=FirebaseHuman、E=EntraM2M。`Admin最新`はHumanAdminCurrent、`本人最新`はHumanCurrent、`認証のみ`はFirebaseSignedIn。

エラーはProblemDetailsの`code`と`traceId`。未認証401、認証済み権限不足403、対象なし404、入力400、状態競合409、期限/取消410、If-Match不一致412、サイズ超過413、rate超過429、最新照会不能503。tokenやEmail存在状況を不必要に返さない。書込みは`Idempotency-Key`（GUID等の最大64文字）と入力hashを既存監査のOperationId/Detailまたは対象行に保存し、同じキーで入力が違えば409。同じ結果を返せる状態操作を基本にし、token生値の再取得は保証しない。更新受付記録はActorId＋Action＋OperationIdの組に一意制約を設け（同期試行の明細ログは対象外）、処理開始と結果の二重確定を防ぐ。

| Method・URL | 認証・権限 | 入力 | 出力・成功status | 冪等性・監査・制約 |
|---|---|---|---|---|
| GET `/users/me` | F・認証のみ | なし | UserDto＋Role/Status/ClaimsSync/Version、200。未紐付け404 | 自分だけ。LastLoginAtは頻度を制限して更新。閲覧ログは集計 |
| GET `/users/me/registration` | F・認証のみ | なし | 自分の申請/有効化状態、200 | 他UIDや招待Emailを列挙不可。raw token/確認hashなし |
| PUT `/users/me` | F・本人最新 | UserName、連絡先Email、If-Match | 既存互換UserDto、200 | 同値200。連絡先変更でUIDや認証Emailを変更しない。変更を監査 |
| POST `/users/me/thumbnail` | F・本人最新 | 既存multipart、最大5MiB、画像制約 | UserDto、200 | 既存Blob名維持。各置換を監査、画像内容をログに残さない |
| GET `/users/{userId}/thumbnail` | 匿名例外 | 内部GUID、version query | 画像200/404 | 公開プロフィール画像として既存互換。短いcache、rate制限。機密画像は対象外 |
| POST `/users`（旧自己登録） | F・認証のみ | 旧UserName | 既存ユーザーなら200、それ以外403 invitation_required | 招待なしで新Usersを作成しない。移行期間後は廃止可能 |
| GET `/admin/users` | F・Admin最新 | page/pageSize（最大100） | 既存一覧/summary＋sync、200 | 全件無制限返却を禁止。閲覧監査 |
| POST `/admin/invitations` | F・Admin最新 | Email、InitialRole、TargetUserId任意、ExpiresIn、冪等キー | invitationId、URL（初回のみ）、expiresAt、201 | TargetUserIdは既存ユーザー移行時のみ、本人確認済み管理操作。発行監査 |
| GET `/admin/invitations` | F・Admin最新 | status、page | マスク可能な招待一覧200 | token hash・raw tokenなし。閲覧監査 |
| POST `/invitations/accept` | F・認証のみ | token、任意のUserName、冪等キー | invitationId、ActiveまたはPendingActivation、200 | 招待と確認済みメールをサーバーで照合。登録と拒否を監査。5回/分/UID |
| POST `/invitations/{id}/verify` | F・認証のみ | 手動メール確認code（使用時のみ） | verified/PendingApproval、200 | 本人申請のみ。30分・単回・5失敗で再確認。監査 |
| POST `/admin/invitations/{id}/approve` | F・Admin最新 | 申請確認code、verificationMethod、確認根拠、If-Match | userId/status/sync、200または202 | 現在のCandidateUIDに限定、role上書き不可。承認を必ず監査 |
| DELETE `/admin/invitations/{id}` | F・Admin最新 | If-Match、reason | 204 | 既取消204、受諾済409。取消監査 |
| POST `/admin/invitations/{id}/reissue` | F・Admin最新 | 冪等キー、If-Match | 新invitationIdと新URL、201 | 旧token無効化と同transaction。再試行で重複発行しない。監査 |
| PUT `/admin/users/{userId}` | F・Admin最新 | UserName/連絡先Email、If-Match | AdminUserListItemDto、200 | UID・Role・Statusを汎用DTOで更新させない。監査 |
| PUT `/admin/users/{userId}/role` | F・Admin最新 | Role一値、If-Match、reason | User＋desired/synced、200/202 | 同roleなら不要なversion増加なし。自己降格・最後のActive Admin禁止。監査 |
| PUT `/admin/users/{userId}/status` | F・Admin最新 | Suspended/Active、If-Match、reason | User＋sync、200/202 | 停止/再開の状態機械、自己停止と最後のActive Admin保護。監査 |
| DELETE `/admin/users/{userId}` | F・Admin最新 | If-Match、reason | 204または同期保留202 | soft delete、個人映画データ・監査を連鎖削除しない。監査 |
| GET `/admin/users/{userId}/claims-sync` | F・Admin最新 | なし | desired/synced/status/pendingActions/lastError、200 | raw Firebase例外・Email/tokenなし。閲覧監査 |
| POST `/admin/users/{userId}/claims-sync` | F・Admin最新 | 冪等キーのみ | sync state、200/202 | 任意Role/Claims入力を受けない。現在のDBに収束。実行監査 |
| POST `/admin/users`（旧作成） | F・Admin最新 | 旧Email/UserName/Role | 初期は409 invitation_flow_required＋新API案内 | Graph招待・即時Active作成へ戻さない。UIを同時更新する意図的な互換差分 |
| POST `/internal/v1/authorization/check` | E・M2MAccessCheck | userToken、固定action | allowed/currentVersion/decisionId、200 | 許可をcacheしない、M2M caller許可、本文secret非記録。判断監査 |
| POST `/internal/v1/authorization/check-task` | E・Register専用M2MAccessCheck | TaskId、内部actorId、version、固定action | 同上200 | 保存済みHuman task由来のみ。ブラウザ入力actorを使用不可 |
| POST `/internal/v1/claims/reconcile` | E・専用M2MClaimsReconcile | userId任意、最大件数50 | 集計＋保留件数、200/202 | 任意claims指定不可、rate制限、同期監査。Job直接実行ならHTTPは初期未公開可 |

既存`GET/PUT users/me`・画像・Admin一覧/ロール/削除のURLは極力維持する。一方、自己登録とAdminの直接作成は招待制を実現するため意味の互換性を切る。古いUIで招待制を迂回できる互換endpointを残さない。

認証用と認可用でHTTP statusを混同しない。内部checkのHTTP 200＋allowed=falseはCollectorで403へ変換、UserManager 503/timeoutはCollectorも503、Firebase token不正は401。権限が不足していることとインフラ障害で確認できないことを区別する。

### M2M専用カタログAPIの最小集合

作業09（#573）の共有マスタ十四操作は [InternalCatalog.md](InternalCatalog.md) に入力上限・専用DTO・開発用gate・再現手順を固定する。本番は未有効。映画・画像とクライアント切替は後続作業。

現在のMovieRegisterApiClientで確認した呼出しだけを公開する。下表はすべてE＋M2MCatalogImport。単数idの型は既存Controller契約に従う。公開`/api/v1`はFのみとなる。

| 内部URL（`/internal/v1/catalog`以下） | Method | 出力・制約 |
|---|---|---|
| `/genres/search` | GET | カタログ一覧200 |
| `/genres`、`/genres/bulk` | POST | 既存DTO、201/200、件数上限 |
| `/series` | GET/POST | 既存DTO、200/201 |
| `/persons/search` | GET | カタログ検索200、個人装飾なし |
| `/persons`、`/persons/bulk` | POST | 201/200、件数上限 |
| `/movies/external/{provider}/{externalId}`、`/movies/{id}`、`/movies/search` | GET | カタログのみ200/404。ownedOnly等は入力禁止 |
| `/movies` | POST | 201、共有映画登録 |
| `/movies/{id}` | PUT | 200、共有映画更新。個人データには触れない |
| `/production-companies` | GET/POST | 200/201 |
| `/production-companies/bulk` | POST | 200 |
| `/tags` | GET/POST | 200/201 |
| `/tags/bulk` | POST | 200 |
| `/movies/{id}/images`、`/persons/{id}/images` | POST | 既存multipart制約、201/200 |

入力・出力の詳細DTOは既存型を再利用し、個人UserIdフィールドのない内部専用responseを定義する。POST登録は外部ID等の一意制約と冪等キーで重複を防ぎ、PUTは置換の既存仕様を維持する。全M2M書込みはclient/subject、操作、resource、task actor種別、結果を監査。M2M向けにUserManagerのAdmin/User操作やCollectorの個人データのAPIを設けない。

## B11. 初期Admin・リンク・復旧

保守 CLI の設定・再実行・切替確認は [初期 Admin・旧ユーザー移行・UID 復旧](UserManagerIdentityMaintenance.md) を参照する。

### Bootstrap

公開登録APIは作らない。運用者がローカル保守CLIを実行し、DB接続とFirebase Admin権限をそれぞれ持つ状態で、事前確認したFirebase project/UID/provider subject/内部UserIdを明示して登録する。UIDは運用者本人が実際にログインして申請した情報と別の既知経路で照合し、Email検索結果だけでAdmin化しない。

CLIは対象project/UID/UserIdを表示して実行記録を残す。トランザクションで既存Active Admin数ゼロを確認し排他し、既存UserIdを利用するか新規採番するかを明示する。Users、Identity、同期予定、監査をcommit。Firebase反映後に直近ログインtokenの最新claimとDBを照合する。既存Adminがいる場合は通常モードを拒否し、障害復旧専用オフラインモードとして別の明示操作・理由・監査を要求する。最初にログインした人をAdminにしない。

### アカウントリンク

初期版は同一メールの異なるFirebase UIDを自動統合しない。Firebaseの「複数アカウントを同一メールで許可する」設定を候補とし、provider間の自動メールリンクを避ける。設定によりトップレベルEmailが取れないことがあるため、UIDとproviderDataで扱う。[F7][F8]

同じUIDにGoogle/Microsoftをリンクする場合は、すでに有効なアカウントで直近5分以内の再認証を行い、新providerへFirebase SDKのlinkWithRedirect/linkWithPopup等でログインし、両方の支配を確認する。別UIDへ紐付け済みのproviderは409として自動mergeしない。リンクの状態・新provider subjectを監査する。初期リリースでこのUIを省く場合も、別UIDでログインした人は未招待扱いにする。[F9]

Firebase内部の自動リンク・provider変更を独自アプリだけで完全に禁止できると仮定しない。採用SDK版とproject設定でGoogle/Microsoft組合せを実機検証する。危険な自動linkが残る場合は初期版のlink UIを無効にし、プロジェクト設定を解消するまで移行しない。

UID変更・削除後の復旧は管理者による本人確認、旧identityの失効、SessionValidAfter/version更新、旧UIDのdisabled/revoke、同一UserIdへの新UID紐付け・監査を行う。旧UIDが古いJWTで通常APIを使う残存はB7の制約があるため、新UIDの本格利用前に旧claim削除・失効完了と残存expの経過を確認する。UserManagerのPK・CollectorのDataOwnerId・Blobキーは変えない。最後のログイン手段のunlinkは禁止し、復旧目的以外のアカウント統合は初期実装外とする。

## B12. Firebase Admin SDKの資格情報

実装状況（#576）：[Firebase管理SDKの契約・検証・運用手順](FirebaseAdmin.md)。UserManager内のadapterと資格情報ローダーだけを追加し、既定無効・Development / Testing限定で保持する。ロール変更usecaseや本番認証へは接続しない。実SA/IAM・ACA・rotationは未検証。

| 比較 | A. サービスアカウントJSONキー | B. Azure MI＋WIF |
|---|---|---|
| 実装 | FirebaseAdmin＋GoogleCredentialから明確に構成可能 | Google.Apis.Authのexternal account credentialとMI subject token取得の接続が必要 |
| 長期秘密 | private keyが存在 | 長期GCP秘密鍵不要。Azure/OAuth Secretとは別問題 |
| 認証経路 | SA署名credential→Google access token→Auth API | ACA MI token→Google STS→SA impersonation→Auth API |
| .NET適合 | FirebaseApp AppOptions.CredentialへGoogleCredential | 同プロパティはGoogleCredentialを受理し、ProgrammaticExternalAccountCredential.ToGoogleCredentialも公式APIに存在 |
| ACA特有の注意 | Secret注入/volume管理 | VM IMDS向け`--azure`設定をそのまま使えない。ACAはIDENTITY_ENDPOINTとIDENTITY_HEADERを使う |
| 費用・Spark | AuthのみでSpark維持を目指せる | Google標準セットアップは課金有効化を要求。同じFirebase projectへの課金紐付けはBlaze化 |
| 運用 | 漏洩対策と定期rotationが必要 | pool/provider、audience、tenant/subject条件、API有効化、課金分離を運用 |
| 今回の状態 | 公式のSDK利用方法は確認。実サービスは未検証 | 構成部品は公式確認、ACA＋Firebase Authへのend-to-end実動作は未検証 |

**初期結論はA、BはPoC合格後の置換候補。** Spark要件を勝手に緩和しない。WIFを採用する場合は既存の課金済み管理projectにpoolを置き、対象Firebase projectをSparkのまま別project SA impersonationできるかを検証する。IAM API利用自体は公式に無料だが、課金有効化条件・ログ・通信・関連APIの利用条件まで0円と断定しない。[G1][G2][G3][G4][A4][F10]

Aの実装設計：UserManager専用SAに`firebaseauth.users.get`と`firebaseauth.users.update`を基本とするcustom IAM roleを付ける。ユーザー作成/削除・config変更・署名token生成をサービス機能に含めない。厳密なAPI別permissionは実装前PoCで確認し、不足時にOwner/Editorを丸ごと付与する解決をしない。[G5]

保存は既存Key Vaultが利用可能ならManaged Identityによる参照を優先。新規の固定費を避ける構成ではACA secretへ保存し、読み取り専用secret volumeまたはsecret参照envからロードする。秘密キーをイメージ、VITE変数、ソース、Docker layer、build args、通常appsettings、HTTP responseへ入れない。secret参照envの場合はプロセスdump・管理者のlistSecrets権限を脅威として扱う。ACAの運用ロールでもsecret読取り権限を含む場合がある。[A5]

rotation：90日を初期運用目安（製品の強制期限ではない）とし、新key追加→新secret/version→revision切替または再起動→実際のclaims更新/失効試験→旧key無効化→削除。secret更新だけで既存processへ反映されると仮定しない。漏洩時はkey即無効化、SA権限点検、Firebase account/claims監査、DB正本から再同期、セッション失効。サービスキー漏洩は全ユーザーのclaim改変等につながる最大級の残存リスクである。

WIF PoCでは専用resource audience、固定issuer/tenant、MIのoid/sub条件、最小SA impersonation bindingを設定し、任意tenantやtenant全体を信用しない。ACAのplatform headerをログに出さず、URL-sourced credentialへ固定した古いheaderを埋め込む方式は避ける。Google .NETのsubject token providerとAzure.Identity ManagedIdentityCredential等を使う案を比較し、tokenの期限更新・revision再起動・403時の処理を実検証する。独自JWTの発行機構は追加しない。

## B13. Azure構成・無料運用見積もり

UserManager：Consumption 0.25 vCPU / 0.5 GiB、Min0 / Max1、単一active revisionを初期値とする。Max1は各revisionの制限であり、revision切替・保守で一時的に増える可能性がある。排他・原子性をreplica数に依存させない。[A2]

同じContainer Apps環境、既存SQL Serverインスタンス/論理DB、Blob、既存registryを再利用する。DBのschemaとcredential所有権はUserManagerへ限定。新ACR・新Log Analytics・新Redis・新API Gateway・brokerは要求しない。現行CIはGHCRであり、ACR使用済みとは断定しない。

FirebaseApp/credential/key cacheはsingleton、SQL connection poolはMinPoolSize=0、MaxPoolSize=10程度を初期候補とし、起動時の全ユーザー列挙やFirebaseへの長い同期を起動probeに含めない。DB Migrationは起動経路から外し、別の明示工程。SQL serverlessが別途pauseしていれば二重のcold startになる。起動/health timeoutは.NET起動＋SQL＋credential取得を実測して決める。

0.5GiBで安定する保証はない。.NET、EF、Firebase Admin、画像処理を含むRSS/GC/同時uploadを測定し、OOMなら0.5vCPU/1GiBへ増やす。Graph依存を取り除けるが、メモリ削減を未測定の数値で断定しない。

Azure公式の月間free grantは**サブスクリプション単位**で180,000 vCPU秒、360,000 GiB秒、外部HTTP 200万リクエスト。アプリを増やして枠が増えるわけではない。replicaゼロの計算資源課金はないが、registry・SQL・Blob・ログ・転送等は別枠。[A1]

### 試算（料金予測ではなく容量試算）

想定：30人、月20利用日、1人1日10回のUserManager/重要権限照会＝6,000 requests/月。別途招待・管理は小数。1日20回相当、月600回の非重複した起動区間があり、1区間の実処理＋idle/cooldown tailを合計303秒と保守的に仮定する。

| ケース | 稼働秒 | 0.25vCPUの消費 | 0.5GiBの消費 | 無料枠との関係 |
|---|---:|---:|---:|---|
| 600起動区間×303秒 | 181,800秒（50.5時間） | 45,450 vCPU秒 | 90,900 GiB秒 | 各月間枠の約25.3% |
| 補助Job 4回/日×30日×30秒 | 3,600秒 | 900 vCPU秒 | 1,800 GiB秒 | 各月間枠の0.5% |
| 上記合計 | 185,400秒 | 46,350 vCPU秒 | 92,700 GiB秒 | 各枠の25.75%、他アプリと共有 |
| 同サイズで24時間×30日稼働 | 2,592,000秒 | 648,000 vCPU秒 | 1,296,000 GiB秒 | 各free grantを超過 |

実際のscale down tailや請求のactive/idle分類を保証する値ではない。厳密な単価計算にはregion・契約・通貨・メーター別実使用が必要で、本調査では未取得。0.25/0.5構成で他消費ゼロならfree grant相当は計算上200時間/月だが、API以外のJobも共有する前提で見る。

FirebaseのGoogle/Microsoft signinはSparkの範囲を利用し、Identity Platformへのupgradeは要求しない。3000 DAU等の制限を基礎Firebase Authの全ケースへ一律適用しない。upgrade済みSparkなら対応するDAU制限とprovider区分を確認する。数十人は小さいが、未招待者のFirebase account作成自体をSpark構成で完全に止めるとは保証せず、API利用をDB/claimで拒否する。[F11][F12]

追加費用の確認事項：SQLの既存課金・自動pause、GHCR/private image pullと保持、ACRがあれば固定費、Log Analytics ingestion/retention、Blob取引/容量、Azure→Google通信、DNS/カスタムドメイン、Key Vault取引、reconciliation Jobの実行時間。ログにtokenを出さず、成功ログ量・保持日数を抑える。既存Collector/Registerの常駐workerが無料枠をすでに消費している可能性も実メトリクスで確認する。

**結論：小規模・短時間稼働なら追加のACA計算資源は無料枠に収まる可能性が高いが、0円を保証できない。** 特にWriter照会でUserManagerが長く起動し続ける使用形態と、サブスクリプション内の他アプリ消費が判断を左右する。

Azure Functionsへ変更しない理由は、既存ASP.NET API・Controller/Service/EF・Docker・独立deployをそのまま使えるため。Functionsの無料枠だけで既存SQL/Storage/ログコストが消えるわけではなく、今回はruntime変更の複雑さが利益を上回る。Scheduled Jobは同じコンテナを短時間起動する補助として利用する。

# C. セキュリティ設計書

## C1. 脅威と対策

重要度は侵害時の影響と現行/新設境界の危険性で分類した設計評価であり、すべてを現行で悪用可能な脆弱性と断定するものではない。

| リスク・重要度 | 攻撃シナリオ | 対策 | 残存リスク |
|---|---|---|---|
| JWT検証不備：重大 | 改ざん、別Firebase project、alg=none、custom tokenをAPIで使用 | issuer/aud/RS256/kid/exp/sub/iat/auth_time検証、固定鍵取得、署名検証後のclaim検査 | 公開鍵取得障害時の可用性。identity platform自体の侵害は信頼境界外 |
| スキーム混同：重大 | Firebase Adminで内部M2M、Entra Adminという文字列でユーザー管理 | URL分離、各policy単一scheme、app-only+permission+client、default拒否 | 属性の追加漏れ。全EndpointDataSource検査で回帰防止 |
| ClaimsPrincipal合成：重大 | 複数identityのroleと別identityのUserIdを組合せ | 同一endpointで二schemeを列挙しない。scheme別principalだけを処理 | 開発用handlerや共通policyの誤登録 |
| 権限昇格：重大 | role/UserIdをprofile DTOへ混入、未招待者の自己登録 | 許可field限定、招待承認、DB正本、最新Admin検査 | Admin/クラウド管理者の権限悪用 |
| 古いAdmin JWT：重大 | 降格後もuser管理・招待・再昇格 | UserManagerで最新DB/UID/version確認、同じDB transactionで再確認 | 剥奪前に確定した操作、IdPセッション盗難 |
| 古いWriter JWT：高 | 降格後に共有映画削除、画像削除、import継続 | 全共有更新の最新照会、human taskの実行時再確認 | 認可済in-flight処理。意図的なTTL遅延なし |
| 利用停止・token失効：高 | 停止後に残存tokenで通常個人操作 | DB即停止、role削除/disabled/revoke、重要APIのcheckRevoked | 通常JWT APIは同期成功後も最大残存expまで、同期障害中はさらに延長し得る |
| 招待リンク漏洩：高 | URLを転送・履歴/Refererから取得 | 256bit乱数hash、72h、単回、取消、UID binding、確認済み招待先メールの照合、fragment・ログ抑制 | 本人のメール/既知経路も侵害された場合、管理者の照合ミス |
| メール所有確認の不備：重大 | 組織側で同じEmailを設定、可変UPN、古いverified値を利用 | 有効な招待トークンと確認済みFirebaseメール、連携先メールを照合 | 人的確認の品質とドメイン再割当。メールの永続本人ID化は禁止 |
| アカウント乗っ取り・自動merge：重大 | 同Email別UIDを既存UserIdへ結合、弱いproviderをリンク | UID一意、provider両方の再認証、メール自動mergeなし、復旧の独立確認 | Firebaseの自動link挙動・IdP乗っ取り。project設定・実機検証が必須 |
| 同期不整合：高 | DB降格後に古い同期が高roleを再配布 | DB先行、単調version、UID lock、最新所望値、read-back、Job、重要DB照合 | FirebaseにCASがないためUnknown時の外部claim単調性は保証不可 |
| 最後のAdmin保護：高 | 2人のAdminが同時に互いを降格しAdminゼロ | Admin集合変更共通のtransaction lock、Activeのみをcount、自己降格/停止不可 | オフラインDB変更・運用者による破壊。bootstrap復旧を監査 |
| サービスアカウントキー漏洩：重大 | 全Firebase claim改変、無効化、なりすまし | 専用SA最小権限、Key Vault/ACA secret、rotation、漏洩監視、WIF検証 | 長期鍵の存在。単一fieldのみ更新というIAM制限は通常できず、users.update自体が強い |
| Microsoft OAuth Secret漏洩/失効：高 | provider clientの不正利用、全Microsoftログイン停止 | Firebase側にのみ保存、別app登録、更新期限管理、旧Secret削除 | OAuth provider・運用アカウント侵害、組織側の同意ポリシー |
| サービス間通信の不正利用：高 | stolen M2M tokenで広いAPI、偽actorIdを付与 | audience固定、app-only、専用permission、client allowlist、内部APIに個人機能なし | 正規Register侵害はカタログ書込み権限を持つ。least privilegeと監査で限定 |
| IDOR・旧OID取り違え：重大 | 他人のUserIdを指定、移行対応表を誤割当 | user入力ID不使用、署名claim→local対応、複合WHERE、対応表一意・dry run、衝突で停止 | オフライン対応表改変、特権鍵侵害 |
| UI cache混線：高 | ログアウト/アカウント変更後に前のプロフィールや映画を表示 | UID依存cache key、変更時破棄、旧request応答無効化 | ブラウザ履歴・画面の肩越し覗き見 |
| XSSとBearer窃取：高 | same-origin scriptがFirebase token/招待を盗む | React escape、unsafe HTML回避、CSP、依存更新、URL allowlist、ログ非記録 | JS利用のBearerはHttpOnly cookieと違いXSS耐性に限界がある |
| DoS・API乱用：中～高 | 公開signin/accept、未知kid連打、Admin SDK照会、cold start連打 | IP＋UID rate limit、body上限、鍵更新single-flight、同時数制限、backoff、operation件数上限 | process内limiterはrestartを跨がない。公開Firebase signup濫用を完全には防げない |
| 画像公開・cache：中 | 推測GUIDから公開サムネイル取得、停止後もcache残存 | 公開画像という契約、機密を置かない、cache短縮、削除URL/version管理 | 既に第三者へ配布された画像は回収不能。匿名を維持する互換上の選択 |
| E2Eバイパス流出：重大 | テストBearer/unsigned emulator tokenを本番が受理 | separate test assembly/image、production起動時にemulator設定を拒否、負のテスト | 設定管理者がproduction環境を偽装するケース。環境名だけに依存しない |

## C2. 安全な実装の不変条件

1. 認証成功は招待・利用許可成功を意味しない。未招待UIDにはapp roleを配布しない。
2. メールはプロフィール・確認材料。認可の主キー、既存データ統合キーにしない。
3. UID→内部UserIdの紐付けはUserManagerだけが変更する。M2Mにはこの変更権限を与えない。
4. Admin/Writerの重要許可は最新DBに反するtokenから成立しない。照会不能は許可しない。
5. Firebase同期失敗でDBの降格・停止を取り消さない。同期はDBへ従う。
6. M2M主体のoidを個人UserIdに解釈しない。人間のAdmin roleをM2Mに付けない。
7. 既存GUIDの変換は明示した対応表のみ。登録者EmailやJWT subからGUIDを生成しない。
8. スケール数・process継続・バックグラウンドtask完了を原子性や再試行の根拠にしない。
9. success監査・権限変更・同期予定が同時に保存できない変更はcommitしない。拒否や異常の監査は安全な別ログにも残す。
10. 外部サービスの成功/失敗が不明な状態を明示し、整合済みと表示しない。

## C3. テスト設計

以下は**実装後に追加・実行する計画**。今回は設計だけのためアプリのbuild/test・実クラウド疎通を実施していない。

既存資産：`MovieCollector.Tests/Authorization/RoleAuthorizationTests.cs`、`Integration/AuthenticationTests.cs`とTestAuthenticationHandler、`UserManager/UserManager.Tests/*`、`MovieRegister.Tests/MovieRegisterApi/EntraIdAuthorizationHandlerTests.cs`、UI Vitest、`MovieRegistry.E2EHost`、Playwrightの`auth-navigation`・`personal-data`・`profile-admin-errors`等を拡張する。

| 層 | 必須ケース | 合格条件 |
|---|---|---|
| 本番JwtBearer pipeline | 改ざん、期限切れ、future iat/auth_time、issuer/aud不一致、別project、未知kid、alg=none、custom token、claim型不正/重複 | 本番構成のhandlerで401。外部metadata障害は503を区別。テストhandlerの偽claimだけで済ませない |
| スキーム分離 | Firebase Admin→内部M2M、Entra→users/me/Admin、Entra delegated token、wrong client/aud/permission、M2M role=Admin文字列 | すべて拒否。独立したテスト署名鍵/issuerでIdentity混合も検証 |
| RBAC | User/Writer/Admin階層、Readerの個人編集、Writerの共有更新、Admin限定 | 既存仕様維持、M2Mは独自permissionだけ |
| 最新権限 | 昇格前token、Writer降格、Admin剥奪、停止、復旧、旧version、旧UID、revoked session | 新規重要判断を拒否。同期障害・UserManager障害・Firebase失効照会障害でも許可しない |
| 同時Admin | 同時に2人を降格/停止、自己降格、最後のActive Admin削除、bootstrap同時実行 | Active Adminゼロへ遷移せず、競合は409/412。SQL Serverでlockの実挙動を検証 |
| 招待 | 正常、未招待、期限、取消、別UID、重複申請、再送、再発行、同時受諾、承認前取消 | 条件付き更新・一意制約が有効。同UIDは冪等、別UIDは権限付与なし |
| メール保証 | gmail、独自ドメイン、Microsoft個人/組織、emailなし/可変、同Email別provider、profile Email変更 | 有効な招待と確認済みFirebaseメール、連携先メールの一致を確認する |
| 所有者・データ移行 | 同じMovieIdの別人所有/レビュー/Wishlist、人物レビュー、検索装飾、DTO、旧OIDと内部GUIDが異なるfixture | 他人の参照・更新不可、旧データ全件が正しい本人へ見える、GUID/Blobキーを維持 |
| Register task | 受付後Writer剥奪、停止、worker再開、task cancel、他人のtask、M2M service task | 実行時に拒否/停止し、M2Mへ載せ替えてhuman権限チェックを回避できない |
| 同期 | 9障害ケース、DB記録失敗、API timeout成功/失敗不明、古いjob遅延、revocationだけ失敗、複数revision | DBが正本、古い成功でSyncedVersionを進めない。重要APIはDBとの差分で拒否 |
| UI/Vitest | 初期復元、claimなし、403/503別表示、UID切替、プロフィール障害、同期完了refresh、ログアウト | 誤って自己登録せず、別人cacheを残さず、refresh/retryループなし |
| Playwright | ログイン/復帰、招待・承認、403、所有編集、multiple tabs、logout、停止表示 | テストの認証providerを注入し動作を再現。Google/Microsoft実OAuthまで擬似テストだけで証明しない |
| OAuth実機 | Google、Microsoft個人/組織、Safari iPhone、desktop Chrome、redirect/popup中止、provider link、secret更新 | stagingの実providerで担当者が確認。認証情報はテスト成果物/traceに保存しない |
| Emulator/Docker | Auth Emulator、SQL Server container、Azurite、3 API＋UI | emulator project ID統一、unsigned tokenを隔離。本番の二issuer検証とは別スイート |
| 本番負テスト | FIREBASE_AUTH_EMULATOR_HOST設定、test handler、test token、E2E route存在 | production artifactでは起動拒否/401/404。環境名を書き換えるだけで無署名を許可しない |
| ACA障害/負荷 | scale zeroからHTTP起動、SQL pause/障害、Firebase障害、OOM、secret更新、Job並走 | 通常API継続範囲と重要APIの503を確認。0.5GiBのRSSとcold startを記録 |

Firebase Emulatorは署名なしID tokenを発行し、Admin SDKも専用環境変数でそれを許可する。通常JwtBearerはそのままでは受け入れない。E2E/test hostだけの検証adapterに隔離し、本番の署名検証を弱めない。ローカルでも本番Firebaseへテストデータを送らない。[F13]

CIでは実secretなしの署名JWTスイート、SQL Server競合スイート、Emulator、Vitest/Playwrightを分ける。現在のSQLite E2EではSQL Serverのrowversion/filtered unique/app lock/transaction分離までは検証できないため、当該部分のみSQL Server containerで補う。E2EHostを本番publish対象から除外していることも検査する。

# D. 移行計画・実装PR分割

## D1. PR計画

各PRは実装予定であり、今回は作成していない。前提関係のないテスト/設計整備は独立にレビューできるが、本番有効化は最後にまとめて行う。アプリコードのコメントは現行AGENTS.mdに従い日本語、既存Controller→Service→DbContext、Result型、TypeScript any禁止を維持する。

| PR | 目的・変更対象 | 前提 | 実装内容 | テスト・完了条件 | ロールバック |
|---|---|---|---|---|---|
| 01 認可棚卸し固定 | ServiceDefaults、全API integration tests | なし | 現行route/effective policy manifest、UserId差異fixture、production guard仕様 | 既存ルートと未保護ルートを漏れなく検出 | テストだけ戻す。動作変更なし |
| 02 ID対応と移行CLI | Collector schema/helper/Mapper、UserManager読取CLI、Register task schema | 01 | LegacyUserDataOwners、新actor列、dry run・件数照合。旧キー書換なし | GUID不一致fixture、孤立OID・衝突で停止、冪等投入 | 追加table/列を残し旧readerへ戻す。既存キー不変 |
| 03 UserManager DB拡張 | User/Identity/Invitation/ClaimsSync/Audit、repository | 01 | additive migration、rowversion/unique、nullable legacy OID、status | SQL Serverで一意/競合/既存行upgrade、メール正規化衝突検出 | migration downせず旧列を残す。書込み開始後は旧コード互換を点検 |
| 04 Firebase通常JWT | ServiceDefaults、Collector/Register/UserManager起動 | 01 | 名前付きFirebaseHuman、鍵cache、claim validation、deny default。feature未有効 | 本番handlerで署名・issuer/aud・無署名負テスト | 新schemeを無効化。旧Entra運用中のみ戻せる |
| 05 M2M境界分離 | Collector internal controllers、Core client、CLI、EntraM2M policy | 01・04 | 内部catalog subset、app-only/client/permission、個人DTO除去、URL変更 | 現行CCF相当・cross scheme・個人データ拒否。必要app role設定をstagingで確認 | client/routeを旧へ戻せる期間を限定。人間Admin互換は作らない |
| 06 Firebase同期・資格情報 | UserManager infrastructure/UseCase、dependencies、CLI mode | 03 | Admin SDK、最小SA credential、DB先行、UID lock/version、Unknown/read-back | 9障害・古いjob・DB完了記録失敗、Secret非露出 | 同期を停止してDB正本維持。旧Graph補償処理へ自動復帰しない |
| 07 最新認可と権限管理 | UserManager Admin/service、内部check、全APIpolicy | 03・04・06 | latest Admin/Writer、serializable guard、status/revoke、Fail Closed | 旧Admin拒否、並行最後Admin保護、障害503 | 重要操作を一時停止。古いJWTだけで許可する旧動作へ戻さない |
| 08 招待・Bootstrap | UserManager invite API・CLI | 03・04・06・07 | token hash、UID claim、確認チャレンジ、管理承認、再発行/取消 | 同時受諾・不十分Email・未招待拒否、Adminゼロの安全なbootstrap | 招待受付を止め、発行済URLを取消。紐付け済UserIdは保全 |
| 09 Firebase UIとOAuth | React auth/state/HTTP/guards、nginx、Docker/CI vars | 04・07・08 | Google/Microsoft、redirect proxy、persistent state、プロフィール障害分類 | Vitest＋Playwright＋Safari/実provider。未設定時に有効化しない | UI旧版を戻せるのは人間Entraを撤去する前まで。以後はログイン停止ページ |
| 10 管理UI・互換API整理 | UserManagement/UserSettings、UserManager controllers | 07・08・09 | 招待承認・停止/再開・同期表示、旧自己登録/直接作成を閉じる | URL互換・status・冪等・認可、未招待者が作成不可 | 管理UIを停止、保守CLIで対応。自己登録を再開しない |
| 11 インポート実行者認可 | Register task repository/worker、Collector internal actor/check | 02・05・07 | human/service区別、受付＋実行時検証、task所有者分離、旧task対応 | 受付後剥奪・停止・再起動・他人task・service task | worker停止でqueue/data維持。剥奪チェックを外して再開しない |
| 12 回復Job・運用構成 | 同期CLI mode、deploy設計、Secret手順、metrics | 06・07 | 6h Scheduled Job、bounded retry、同期可視化、0/1・resource試算 | scale zero・Job並走・cold start・キー更新、使用量測定 | Job無効化＋手動再同期。認可のDB正本は継続 |
| 13 E2E・切替リハーサル | E2EHost、xUnit、Vitest、CI、移行runbook | 02～12 | 両scheme、Emulator/SQL競合、本番バイパス負テスト、バックアップ復元演習 | C3合格、IDとデータの事前事後件数一致、M2M実呼出し | 切替せずstagingで修正。復元手順を検証 |
| 14 人間Entra/Graph撤去 | UI MSAL、Graph class/package/config、人間旧scheme、docs | 13・切替後の安定稼働 | 人間依存を除去、不要Graph権限/Secret廃止。M2M MSAL/Web維持 | Google/Microsoft・旧Entra人間token拒否・M2M継続 | 旧schemeへ安易に戻さずmaintenance。必要時は明示的な全体復元計画 |

「独立PR」は単独で本番機能を全て完成させる意味ではない。依存PRは表の通りで、未有効のadditive変更を先にマージできる。特に07～11の安全性が揃う前に新認証を本番公開しない。

## D2. 切替手順（将来実施する工程）

1. 本番DB・Blob・旧構成をバックアップし復元可能性を確認。署名token/Secretを通常のバックアップ文書へ載せない。
2. ステージングで既存UserManager PK、OID、4種の個人テーブル、ImportTaskを全件照合。孤立・衝突は一覧化して人が根拠を確認。自動メール統合なし。
3. additive schemaと旧所有者対応表を先に導入し、旧データのGUIDを変えずcanonical IDから参照できることを検証。
4. Firebase Spark・provider・Microsoft専用OAuth登録・proxy・Secretを別工程で準備。今回これらを変更していない。
5. 短い書込み停止期間を設け、初期Admin/既存ユーザーを確認済みUIDへ紐付け、Claims配布と最新checkを検証。既存個人データは削除しない。
6. 人間用UI/APIをFirebaseへ切替。M2M内部URL/専用permissionを同時に有効化。旧人間Entra tokenは新APIで拒否。
7. 既存ユーザーごとに所有・評価・レビュー・Wishlist・人物レビュー・画像の一致と、他人データ拒否を確認。
8. Role剥奪・停止・Firebase timeout・UserManager停止を演習し、Admin古いJWTが通らないことを確認。
9. 一定の監視期間後に旧人間Entra/Graph権限を除去。M2M app登録・CCF・既存service Secret/証明書を誤削除しない。

rollbackでは認証方式だけを無条件に旧へ戻すと、既に剥奪した利用者へ権限を戻す危険がある。セキュリティに関わる失敗はまず重要API/ログインを停止し、DB正本と監査を保全する。全体のバックアップ復元が必要なら、切替後に追加された所有/レビュー等の差分を失わない復元・再適用手順を用いる。down migrationで追加identity・監査・対応表を即削除しない。

# E. 設計判断・未決定事項と推奨案

## E1. 必須7項目の結論

| 項目 | 選択肢 | 利点・欠点／セキュリティ・費用 | 推奨・理由 |
|---|---|---|---|
| 1 Writer剥奪遅延 | JWTの1h待ち、短TTL cache、毎回DB照会 | JWTのみは速く無料に寄るが共有削除を継続可能。cacheでもTTL窓。照会はcold start/利用秒増 | **毎回最新照会**。意図的遅延なし、in-flight境界は明記 |
| 2 招待のメール保証 | verified＋一致、メールcode、本人確認＋承認 | 一致だけは可変Email/組織属性に弱い。mail codeは送信基盤または手作業。本人確認は人的負担 | **初期は全員手動本人承認**。厳密なメール所有が必要なら招待先への独立手動code。確認根拠なしは保留 |
| 3 Claims同期失敗 | DB rollback、DB正本＋再同期、broker | rollbackは剥奪を取り消す。brokerは追加運用。正本＋versionは小さなDB追加 | **DB正本＋version/排他/Unknown＋即時/手動/6h Job**。重要APIは同期成功に依存せず剥奪 |
| 4 Admin credential | JSON key、WIF同project、WIF別project | key漏洩大。WIFは安全だが標準手順のbillingとSparkが衝突、ACA glue未実証 | **Spark厳守の初期は限定SA key**。別project WIFはPoC後に置換。鍵なしを検証済み扱いしない |
| 5 UserManager停止 | 重要操作fail open、すべて停止、重要だけfail closed | fail openはAdmin剥奪を破る。全停止は継続要件に弱い | **重要操作503、JWT通常操作継続**。コストは必要な照会だけ |
| 6 OID個人データ | 全件GUID書換、OIDをcanonical化、対応表 | 全件更新は大量複合キー変更。OID canonical化は既存UserManager PK不変に反する。対応表は一表増 | **UserManager PK＋旧個人キー維持のlocal対応表**。ID衝突検査が前提 |
| 7 二つのscheme | 共通policyでOR、issuer dispatch、経路分離 | OR/Principal合成に混同リスク。dispatchも未検証issuerはrouting用途に限定必要 | **名前付きscheme＋URL/Controller分離**。人間roleとM2M permissionは別定数・別handler |

## E2. 環境に依存する残課題

| 残課題 | 選択肢・メリット/デメリット | セキュリティ・費用 | 推奨・判断gate |
|---|---|---|---|
| 資格情報の保存先 | 既存Key Vault：rotation容易、取引費。ACA secret：追加基盤少、運用roleが読める | どちらも管理プレーン侵害を考慮 | 既存Vaultがあれば参照、なければ限定ACA secret。新固定費を無条件追加しない |
| WIFの実現形 | billed管理projectでpool、Firebase project内、key継続 | 同project billingでBlaze化。別projectの適合は未検証 | Spark維持の実機PoC成功までkey。PoC計画はB12 |
| 本番UIのdomain/proxy | 既存nginx proxy、popupのみ | proxyはOAuth URI整合とCSP、popupはモバイル制約 | redirect＋同一オリジンproxy。Safari合格が公開gate |
| 通常操作の停止残存 | 全API最新Active照会、JWTのみ、ローカル失効projection | 最新照会は可用性/料金増、projectionは同期・別cacheの複雑さ | JWT通常のみを初期採用。リスクを受容できなければ全API照会に変更、保証だけ強めない |
| 0.5GiBの容量 | 0.25/0.5、0.5/1.0 | 小さいほどOOM。増量するとfree grant消費倍 | 初期値0.25/0.5、実測で判断。負荷・画像試験未測定を残す |
| 既存M2M tokenのversion/role | v1維持、v2統一 | 互換移行量とapp-only識別。actual audienceを誤ると全CCF失敗 | 現行versionを維持しidtyp/専用permission追加。actual manifest/tokenで確定 |
| 対応不能な旧OID/旧task | 管理者照合、破棄、自動Email照合 | 自動推定でIDOR。破棄はデータ喪失 | 読取隔離・手動調査。個人データは削除しない |
| アカウントlink UI | 初期から、後続PR、運用復旧のみ | 初期実装増、両credential保持の取り扱い | 後続。初期は一人一UID、別UID自動mergeなし |
| 公開thumbnail | 現状互換、認証必須 | 公開は一度配布後回収不能。認証化はimg取得経路の変更 | 初期は公開仕様を明示、短期cache。機密要件なら後続で保護 |
| 定期回復の実行基盤 | ACA Job、既存外部cron | Jobは小額従量、外部cronは遅延/credential運用 | 6h ACA Job。既存信頼できるschedulerがあれば代替可 |

これらは「設計を決めていない」というより、推奨値を持つ環境確認事項である。特にID対応、actual M2Mクレーム、OAuth復帰、SA権限・secret運用を解消する前に本番切替を始めない。


# 付録1. 現行HTTP操作と移行後の認証・認可対応表

全行の現行schemeはEntraの既定Bearer（匿名例外を除く）。移行後は本表の公開APIをFirebaseHuman専用とし、M2MはB10の内部経路へ移す。Readerとaction側Writer/Adminは現行のeffectiveな合成を記載。新規APIはB10参照。実装時はEndpointDataSourceによるruntime検査を追加し、この静的な属性棚卸しと照合する。

| API | Method・URL | 現行policy | 移行後policy | 根拠 |
|---|---|---|---|---|
| Collector | GET `/api/v1/countries` | Reader | HumanReader | CountriesController:27 |
| Collector | GET `/api/v1/countries/iso/{isoCode}` | Reader | HumanReader | CountriesController:47 |
| Collector | GET `/api/v1/genres/search` | Reader | HumanReader | GenresController:30 |
| Collector | POST `/api/v1/genres` | Reader + Writer | HumanWriterCurrent | GenresController:50 |
| Collector | POST `/api/v1/genres/bulk` | Reader + Writer | HumanWriterCurrent | GenresController:72 |
| Collector | PUT `/api/v1/genres/{id}` | Reader + Writer | HumanWriterCurrent | GenresController:100 |
| Collector | DELETE `/api/v1/genres/{id}` | Reader + Writer | HumanWriterCurrent | GenresController:127 |
| Collector | GET `/api/v1/movies/{movieId:long}/broadcasts` | Reader | HumanReader | MovieBroadcastsController:19 |
| Collector | GET `/api/v1/movies/{movieId:long}/broadcasts/management` | Reader + Writer | HumanWriterCurrent | MovieBroadcastsController:28 |
| Collector | POST `/api/v1/movie-broadcasts/import` | Reader + Writer | HumanWriterCurrent | MovieBroadcastsController:37 |
| Collector | POST `/api/v1/movies/{movieId:long}/broadcasts` | Reader + Writer | HumanWriterCurrent | MovieBroadcastsController:47 |
| Collector | PUT `/api/v1/movies/{movieId:long}/broadcasts/{id:long}` | Reader + Writer | HumanWriterCurrent | MovieBroadcastsController:56 |
| Collector | DELETE `/api/v1/movies/{movieId:long}/broadcasts/{id:long}` | Reader + Writer | HumanWriterCurrent | MovieBroadcastsController:65 |
| Collector | GET `/api/v1/movies/{id:long}` | Reader | HumanReader | MoviesController:36 |
| Collector | GET `/api/v1/movies/{id:long}/core` | Reader | HumanReader | MoviesController:55 |
| Collector | GET `/api/v1/movies/{id:long}/review-scores` | Reader | HumanReader | MoviesController:73 |
| Collector | GET `/api/v1/movies/{id:long}/watch-providers` | Reader | HumanReader | MoviesController:91 |
| Collector | GET `/api/v1/movies/search` | Reader | HumanReader | MoviesController:120 |
| Collector | POST `/api/v1/movies` | Reader + Writer | HumanWriterCurrent | MoviesController:207 |
| Collector | PUT `/api/v1/movies/{id:long}` | Reader + Writer | HumanWriterCurrent | MoviesController:224 |
| Collector | PATCH `/api/v1/movies/{id:long}` | Reader + Writer | HumanWriterCurrent | MoviesController:249 |
| Collector | POST `/api/v1/movies/{id:long}/credits` | Reader + Writer | HumanWriterCurrent | MoviesController:270 |
| Collector | DELETE `/api/v1/movies/{id:long}/credits/{personId:long}/{role}` | Reader + Writer | HumanWriterCurrent | MoviesController:295 |
| Collector | POST `/api/v1/movies/{id:long}/external-ids` | Reader + Writer | HumanWriterCurrent | MoviesController:321 |
| Collector | DELETE `/api/v1/movies/{id:long}/external-ids/{externalServiceIdId:long}` | Reader + Writer | HumanWriterCurrent | MoviesController:345 |
| Collector | DELETE `/api/v1/movies/{id:long}` | Reader + Writer | HumanWriterCurrent | MoviesController:365 |
| Collector | GET `/api/v1/movies/external/{provider}/{externalId}` | Reader | HumanReader | MoviesController:387 |
| Collector | POST `/api/v1/movies/{id:long}/images` | Reader + Writer | HumanWriterCurrent | MoviesController:412 |
| Collector | POST `/api/v1/movies/{id:long}/images/external` | Reader + Writer | HumanWriterCurrent | MoviesController:461 |
| Collector | PATCH `/api/v1/movies/{id:long}/images/{imageId:long}` | Reader + Writer | HumanWriterCurrent | MoviesController:502 |
| Collector | DELETE `/api/v1/movies/{id:long}/images/{imageId:long}` | Reader + Writer | HumanWriterCurrent | MoviesController:536 |
| Collector | GET `/api/v1/persons/count` | Reader | HumanReader | PersonsController:26 |
| Collector | GET `/api/v1/persons/search` | Reader | HumanReader | PersonsController:42 |
| Collector | GET `/api/v1/persons/{id:long}` | Reader | HumanReader | PersonsController:136 |
| Collector | POST `/api/v1/persons` | Reader + Writer | HumanWriterCurrent | PersonsController:156 |
| Collector | POST `/api/v1/persons/bulk` | Reader + Writer | HumanWriterCurrent | PersonsController:173 |
| Collector | PUT `/api/v1/persons/{id:long}` | Reader + Writer | HumanWriterCurrent | PersonsController:190 |
| Collector | DELETE `/api/v1/persons/{id:long}` | Reader + Writer | HumanWriterCurrent | PersonsController:225 |
| Collector | GET `/api/v1/persons/{id:long}/movies` | Reader | HumanReader | PersonsController:250 |
| Collector | GET `/api/v1/persons/external/{provider}/{externalId}` | Reader | HumanReader | PersonsController:278 |
| Collector | POST `/api/v1/persons/{id:long}/images` | Reader + Writer | HumanWriterCurrent | PersonsController:307 |
| Collector | POST `/api/v1/persons/{id:long}/images/external` | Reader + Writer | HumanWriterCurrent | PersonsController:356 |
| Collector | GET `/api/v1/production-companies` | Reader | HumanReader | ProductionCompaniesController:25 |
| Collector | POST `/api/v1/production-companies` | Reader + Writer | HumanWriterCurrent | ProductionCompaniesController:39 |
| Collector | POST `/api/v1/production-companies/bulk` | Reader + Writer | HumanWriterCurrent | ProductionCompaniesController:56 |
| Collector | PUT `/api/v1/production-companies/{id}` | Reader + Writer | HumanWriterCurrent | ProductionCompaniesController:77 |
| Collector | DELETE `/api/v1/production-companies/{id}` | Reader + Writer | HumanWriterCurrent | ProductionCompaniesController:97 |
| Collector | GET `/api/v1/series` | Reader | HumanReader | SeriesController:36 |
| Collector | GET `/api/v1/series/{id}` | Reader | HumanReader | SeriesController:52 |
| Collector | POST `/api/v1/series` | Reader + Writer | HumanWriterCurrent | SeriesController:85 |
| Collector | PUT `/api/v1/series/{id}` | Reader + Writer | HumanWriterCurrent | SeriesController:102 |
| Collector | DELETE `/api/v1/series/{id}` | Reader + Writer | HumanWriterCurrent | SeriesController:127 |
| Collector | GET `/api/v1/series/{id}/movies` | Reader | HumanReader | SeriesController:151 |
| Collector | POST `/api/v1/series/{id}/image` | Reader + Writer | HumanWriterCurrent | SeriesController:178 |
| Collector | GET `/api/v1/tags` | Reader | HumanReader | TagsController:35 |
| Collector | GET `/api/v1/tags/{id:long}` | Reader | HumanReader | TagsController:50 |
| Collector | POST `/api/v1/tags` | Reader + Writer | HumanWriterCurrent | TagsController:64 |
| Collector | POST `/api/v1/tags/bulk` | Reader + Writer | HumanWriterCurrent | TagsController:82 |
| Collector | PUT `/api/v1/tags/{id}` | Reader + Writer | HumanWriterCurrent | TagsController:104 |
| Collector | DELETE `/api/v1/tags/{id}` | Reader + Writer | HumanWriterCurrent | TagsController:119 |
| Collector | GET `/api/v1/users/me/dashboard/stats` | Reader | HumanReader＋所有者 | UserDashboardController:29 |
| Collector | POST `/api/v1/users/me/movies/ownership/bulk/preview` | Reader | HumanReader＋所有者 | UserMovieOwnershipBulkController:27 |
| Collector | POST `/api/v1/users/me/movies/ownership/bulk/add` | Reader | HumanCurrent＋所有者 | UserMovieOwnershipBulkController:42 |
| Collector | POST `/api/v1/users/me/movies/ownership/bulk` | Reader | HumanCurrent＋所有者 | UserMovieOwnershipBulkController:65 |
| Collector | POST `/api/v1/users/me/movies/ownership/bulk/tmdb` | Reader | HumanCurrent＋所有者 | UserMovieOwnershipBulkController:92 |
| Collector | GET `/api/v1/users/me/movies/{movieId:long}/ownership` | Reader | HumanReader＋所有者 | UserMovieOwnershipController:30 |
| Collector | PUT `/api/v1/users/me/movies/{movieId:long}/ownership` | Reader | HumanPersonalWrite＋所有者 | UserMovieOwnershipController:55 |
| Collector | DELETE `/api/v1/users/me/movies/{movieId:long}/ownership` | Reader | HumanPersonalWrite＋所有者 | UserMovieOwnershipController:80 |
| Collector | GET `/api/v1/users/me/movies/reviews` | Reader | HumanReader＋所有者 | UserMovieReviewController:30 |
| Collector | GET `/api/v1/users/me/movies/{movieId:long}/review` | Reader | HumanReader＋所有者 | UserMovieReviewController:56 |
| Collector | PUT `/api/v1/users/me/movies/{movieId:long}/review` | Reader | HumanPersonalWrite＋所有者 | UserMovieReviewController:81 |
| Collector | DELETE `/api/v1/users/me/movies/{movieId:long}/review` | Reader | HumanPersonalWrite＋所有者 | UserMovieReviewController:106 |
| Collector | GET `/api/v1/users/me/movies/{movieId:long}/wishlist` | Reader | HumanReader＋所有者 | UserMovieWishlistController:29 |
| Collector | PUT `/api/v1/users/me/movies/{movieId:long}/wishlist` | Reader | HumanPersonalWrite＋所有者 | UserMovieWishlistController:54 |
| Collector | DELETE `/api/v1/users/me/movies/{movieId:long}/wishlist` | Reader | HumanPersonalWrite＋所有者 | UserMovieWishlistController:79 |
| Collector | GET `/api/v1/users/me/persons/reviews` | Reader | HumanReader＋所有者 | UserPersonReviewController:30 |
| Collector | GET `/api/v1/users/me/persons/{personId:long}/review` | Reader | HumanReader＋所有者 | UserPersonReviewController:56 |
| Collector | PUT `/api/v1/users/me/persons/{personId:long}/review` | Reader | HumanPersonalWrite＋所有者 | UserPersonReviewController:81 |
| Collector | DELETE `/api/v1/users/me/persons/{personId:long}/review` | Reader | HumanPersonalWrite＋所有者 | UserPersonReviewController:113 |
| Register | GET `/api/v1/tasks` | Writer | HumanWriterCurrent（taskは依頼者限定） | ImportTasksController:51 |
| Register | GET `/api/v1/tasks/{taskId:guid}` | Writer | HumanWriterCurrent（taskは依頼者限定） | ImportTasksController:66 |
| Register | DELETE `/api/v1/tasks/{taskId:guid}` | Writer | HumanWriterCurrent（taskは依頼者限定） | ImportTasksController:108 |
| Register | POST `/api/v1/Movies` | Writer | HumanWriterCurrent | MoviesController:39 |
| Register | POST `/api/v1/Movies/bulk` | Writer | HumanWriterCurrent | MoviesController:57 |
| Register | POST `/api/v1/Movies/import/csv/file` | Writer | HumanWriterCurrent | MoviesController:82 |
| Register | POST `/api/v1/Movies/import/csv/text` | Writer | HumanWriterCurrent | MoviesController:126 |
| Register | POST `/api/v1/Movies/import/text` | Writer | HumanWriterCurrent | MoviesController:165 |
| Register | POST `/api/v1/Movies/import/json` | Writer | HumanWriterCurrent | MoviesController:196 |
| Register | POST `/api/v1/Movies/import/json/file` | Writer | HumanWriterCurrent | MoviesController:224 |
| UserManager | GET `/api/v1/admin/users` | Reader + Admin | HumanAdminCurrent | AdminUsersController:29 |
| UserManager | POST `/api/v1/admin/users` | Reader + Admin | HumanAdminCurrent | AdminUsersController:45 |
| UserManager | PUT `/api/v1/admin/users/{userId:guid}/role` | Reader + Admin | HumanAdminCurrent | AdminUsersController:65 |
| UserManager | DELETE `/api/v1/admin/users/{userId:guid}` | Reader + Admin | HumanAdminCurrent | AdminUsersController:85 |
| UserManager | GET `/api/v1/users/me` | Reader | FirebaseSignedIn（DBで自分の状態） | UsersController:33 |
| UserManager | POST `/api/v1/users` | Reader | FirebaseSignedIn（招待なし作成禁止） | UsersController:58 |
| UserManager | PUT `/api/v1/users/me` | Reader | HumanCurrent | UsersController:95 |
| UserManager | POST `/api/v1/users/me/thumbnail` | Reader | HumanCurrent | UsersController:133 |
| UserManager | GET `/api/v1/users/{userId:guid}/thumbnail` | 匿名例外 | 匿名例外（公開画像） | UsersController:174 |

確認したControllerのHTTP操作は98件。health/Swagger/未使用Minimal API/テスト専用routeは本表と分けて管理する。

# 付録2. ユーザーID参照ファイルと変更分類

A2/A3の主要ファイルに加え、下表は取得した現行ソースからUserId/OIDの参照を抽出した補助一覧。コメント・DTOの参照も含む。既存GUIDを維持するため、GUID列やUserId引数を一律置換するのではなく、認証入口・Mapper・移行対応を変更する。過去Migrationファイルは改変しない。

| パス | 変更分類 |
|---|---|
| `src/MovieCollector.API/Application/Interfaces/IMovieRepository.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IMovieService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IPersonsRepository.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IPersonsService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserDashboardService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserMovieOwnershipRepository.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserMovieOwnershipService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserMovieReviewRepository.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserMovieReviewService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserMovieWishlistRepository.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserMovieWishlistService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserPersonReviewRepository.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Interfaces/IUserPersonReviewService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/MovieService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/PersonsService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/UserDashboardService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/UserMovieOwnershipService.Import.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/UserMovieOwnershipService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/UserMovieReviewService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/UserMovieWishlistService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Application/Services/UserPersonReviewService.cs` | GUID引数・所有者クエリを維持し入口変換の回帰テスト |
| `src/MovieCollector.API/Controllers/MoviesController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/PersonsController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/UserContextHelper.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/UserDashboardController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/UserMovieOwnershipBulkController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/UserMovieOwnershipController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/UserMovieReviewController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/UserMovieWishlistController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Controllers/UserPersonReviewController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/MovieCollector.API/Domain/Entities/UserMovieOwnership.cs` | 値・複合キー維持。UserIdコメントを認証非依存の旧データ所有者へ整備 |
| `src/MovieCollector.API/Domain/Entities/UserMovieReview.cs` | 値・複合キー維持。UserIdコメントを認証非依存の旧データ所有者へ整備 |
| `src/MovieCollector.API/Domain/Entities/UserMovieWishlist.cs` | 値・複合キー維持。UserIdコメントを認証非依存の旧データ所有者へ整備 |
| `src/MovieCollector.API/Domain/Entities/UserPersonReview.cs` | 値・複合キー維持。UserIdコメントを認証非依存の旧データ所有者へ整備 |
| `src/MovieCollector.API/Infrastructures/Repository/MovieContext.cs` | 所有者条件を維持・回帰テスト。認証プロバイダー問い合わせは追加しない |
| `src/MovieCollector.API/Infrastructures/Repository/MovieRepository.cs` | 所有者条件を維持・回帰テスト。認証プロバイダー問い合わせは追加しない |
| `src/MovieCollector.API/Infrastructures/Repository/PersonsRepository.cs` | 所有者条件を維持・回帰テスト。認証プロバイダー問い合わせは追加しない |
| `src/MovieCollector.API/Infrastructures/Repository/UserMovieOwnershipRepository.cs` | 所有者条件を維持・回帰テスト。認証プロバイダー問い合わせは追加しない |
| `src/MovieCollector.API/Infrastructures/Repository/UserMovieReviewRepository.cs` | 所有者条件を維持・回帰テスト。認証プロバイダー問い合わせは追加しない |
| `src/MovieCollector.API/Infrastructures/Repository/UserMovieWishlistRepository.cs` | 所有者条件を維持・回帰テスト。認証プロバイダー問い合わせは追加しない |
| `src/MovieCollector.API/Infrastructures/Repository/UserPersonReviewRepository.cs` | 所有者条件を維持・回帰テスト。認証プロバイダー問い合わせは追加しない |
| `src/Shared/MovieCollector.Shared/DTOs/UserDto.cs` | DTOのUserIdをcanonical IDへ整合、DBキーの誤露出を確認 |
| `src/Shared/MovieCollector.Shared/DTOs/UserMovieOwnershipDto.cs` | DTOのUserIdをcanonical IDへ整合、DBキーの誤露出を確認 |
| `src/Shared/MovieCollector.Shared/DTOs/UserMovieReviewDto.cs` | DTOのUserIdをcanonical IDへ整合、DBキーの誤露出を確認 |
| `src/Shared/MovieCollector.Shared/DTOs/UserMovieWishlistDto.cs` | DTOのUserIdをcanonical IDへ整合、DBキーの誤露出を確認 |
| `src/Shared/MovieCollector.Shared/DTOs/UserPersonReviewDto.cs` | DTOのUserIdをcanonical IDへ整合、DBキーの誤露出を確認 |
| `src/MovieRegister.API/Controllers/MoviesController.cs` | 変更：Firebase限定の認証入口、canonical→DataOwnerId、所有者検証 |
| `src/UserManager/UserManager.API/Application/DTOs/AdminUserListItemDto.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/DTOs/UserDto.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/Interfaces/IEntraSyncService.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/Interfaces/IUserRepository.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/Interfaces/IUserService.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/Mappers/AdminUserMapper.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/Mappers/UserMapper.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/Services/AdminUserService.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Application/Services/UserService.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Controllers/AdminUsersController.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Controllers/UsersController.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Domain/Entities/User.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Infrastructure/Entra/GraphEntraSyncService.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Infrastructures/Repository/UserDbContext.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/UserManager/UserManager.API/Infrastructures/Repository/UserRepository.cs` | 変更：UID紐付け・canonical ID・監査の意味を整備（Graph処理は撤去） |
| `src/moviecollector.ui/src/auth/AuthProvider.tsx` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/auth/EntraAuthProvider.tsx` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/models/adminUser.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/models/auth.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/models/movie.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/models/personDetail.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/models/user.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/pages/UserManagementPage.tsx` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/pages/UserSettingsPage.tsx` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/services/adminUserService.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/services/movieService.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |
| `src/moviecollector.ui/src/services/personService.ts` | 変更または整合確認：UIDと内部GUID、アカウント切替cache、管理UI |

補助一覧は74ファイル。認証参照の主要一覧・プロジェクト依存はA2/A3、test変更はC3/D1も併読する。Favorites独立テーブル、未確認の個人設定DB等を想像で追加していない。

# 付録3. 公式資料・確認範囲

以下は2026-11-15の設計調査時点で参照した公式資料。リリース時には仕様・制限・料金を再確認する。文中のF/A/G/M番号はこの表を参照する。引用文を貼り付けず、製品仕様と本書の設計判断を分けて要約した。

| ID | 公式資料 | 確認した論点 |
|---|---|---|
| F1 | [Verify ID Tokens](https://firebase.google.com/docs/auth/admin/verify-id-tokens) | Firebase ID tokenの署名・claim・公開鍵・通常検証と失効確認の差 |
| F2 | [Custom Claims](https://firebase.google.com/docs/auth/admin/custom-claims) | 1000byte上限、全体上書き、ID token反映、force refresh |
| F3 | [Manage User Sessions](https://firebase.google.com/docs/auth/admin/manage-sessions) | ID token寿命、refresh失効、checkRevokedの追加通信 |
| F4 | [Redirect Best Practices](https://firebase.google.com/docs/auth/web/redirect-best-practices) | third-party storage、popup代替、同一origin reverse proxy |
| F5 | [Authentication State Persistence](https://firebase.google.com/docs/auth/web/auth-state-persistence) | 永続化方式と同一origin複数タブ |
| F6 | [Microsoft OAuth with JavaScript](https://firebase.google.com/docs/auth/web/microsoft-oauth) | client/secret、個人/組織、redirect、SDK flow、account link |
| F7 | [Users in Firebase Projects](https://firebase.google.com/docs/auth/users) | providerごとのEmail信頼、自動link、primary Email可変 |
| F8 | [Admin Manage Users](https://firebase.google.com/docs/auth/admin/manage-users) | UID/provider情報、複数account per Email設定時のprimary Email |
| F9 | [Link Multiple Auth Providers](https://firebase.google.com/docs/auth/web/account-linking) | 同一UIDへのlink、別UIDとの競合、unlink。SDK既知問題は採用版で要確認 |
| F10 | [Firebase FAQ](https://firebase.google.com/support/faq) | Cloud Billing紐付けでBlazeへ移行する条件 |
| F11 | [Authentication Limits](https://firebase.google.com/docs/auth/limits) | Spark/Identity Platformの適用範囲、濫用・頻度制限 |
| F12 | [Firebase Authentication](https://firebase.google.com/docs/auth/) / [Pricing](https://firebase.google.com/pricing) | 基礎AuthとIdentity Platform upgradeの差、Social signinと課金 |
| F13 | [Connect Auth Emulator](https://firebase.google.com/docs/emulator-suite/connect_auth) | unsigned token、Admin SDKのemulator環境変数 |
| A1 | [ACA Billing](https://learn.microsoft.com/azure/container-apps/billing) | subscription単位free grant、resourceとHTTP meter、scale zero |
| A2 | [ACA Scaling](https://learn.microsoft.com/azure/container-apps/scale-app) | Min/Max、revision単位、HTTPで起動、保守時の一時replica増 |
| A3 | [ACA Jobs](https://learn.microsoft.com/azure/container-apps/jobs) | Scheduled Job、5field cron、UTC |
| A4 | [ACA Managed Identity](https://learn.microsoft.com/azure/container-apps/managed-identity) | IDENTITY_ENDPOINT/IDENTITY_HEADER、MI token取得 |
| A5 | [ACA Secrets](https://learn.microsoft.com/azure/container-apps/manage-secrets) | app-level secret、rotation後のrestart/revision、listSecrets権限 |
| G1 | [WIF with AWS or Azure](https://docs.cloud.google.com/iam/docs/workload-identity-federation-with-other-clouds) | Azure token交換、attribute条件、VM IMDS向け設定、billing前提 |
| G2 | [ExternalAccountCredential .NET](https://googleapis.dev/dotnet/Google.Apis.Auth/latest/api/Google.Apis.Auth.OAuth2.ExternalAccountCredential.html) | external credential型とconfigの信頼境界 |
| G3 | [ProgrammaticExternalAccountCredential .NET](https://docs.cloud.google.com/dotnet/docs/reference/Google.Apis/latest/Google.Apis.Auth.OAuth2.ProgrammaticExternalAccountCredential) | subject token provider、ToGoogleCredential |
| G4 | [Firebase Admin Setup](https://firebase.google.com/docs/admin/setup) / [AppOptions .NET](https://firebase.google.com/docs/reference/admin/dotnet/class/firebase-admin/app-options) | SA/ADC、明示project ID、Credential受理型 |
| G5 | [Firebase Authentication IAM Permissions](https://docs.cloud.google.com/iam/docs/roles-permissions/firebaseauth) | users.get/update等と広い標準Admin role |
| G6 | [IAM Pricing](https://cloud.google.com/iam/pricing) | IAM API利用の料金。周辺サービスの0円保証ではない |
| M1 | [Access Token Claims](https://learn.microsoft.com/entra/identity-platform/access-token-claims-reference) | appid/azp、roles/scp、可変preferred_username |
| M2 | [Claims Validation](https://learn.microsoft.com/entra/identity-platform/claims-validation) / [Optional Claims](https://learn.microsoft.com/entra/identity-platform/optional-claims-reference) | app-only識別idtyp、actor許可、メールによる認可禁止 |
| M3 | [Authorize with a Specific Scheme（ASP.NET Core 10）](https://learn.microsoft.com/aspnet/core/security/authorization/limitingidentitybyscheme?view=aspnetcore-10.0) | policyのscheme指定、複数Identityの合成・属性相互作用 |

### 調査の限界

- mainの再帰treeを取得し、アプリソース・Controller・UserManager全構成・UI全TypeScript・関連テスト・設定・ModelSnapshot等、476ファイルを読み取り取得した。Controllerの98 HTTP操作、ユーザーID関連74ファイルを棚卸しした。変更予定箇所はA2/A3・付録で明記している。
- 認証/ID参照の静的確認は取得済みソースを対象とする。既存テストを実行して現行機能の正当性を証明したものではない。削除予定Graphや現行role混同の影響も実際のクラウド割当次第である。
- SQL Server本番データ、Azure subscription・ACA・registry・ログの実設定、Firebase projectの設定、OAuth登録manifest、actual M2M token、SA/WIF動作は未確認。これらを推測で「現行」と記載しない。
- FirebaseのGoogle/Microsoft実ログイン、Safari redirect、WIFからのAdmin SDK呼出し、0.5GiBでの稼働、cold start時間、最終料金は未検証。対応するリリースgateと推奨案を本書に定義した。
- 本書の構成を採るためのschema/API/設定変更はすべて将来の実装計画。今回、アプリコード・DB・Azure/Firebase・GitHub Issue/PRは変更していない。
