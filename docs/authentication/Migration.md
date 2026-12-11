# 認証基盤の採用方針と段階移行

段階移行時の記録。切替後の運用は [設定契約](Configuration.md) と [旧人間用認証の撤去手順](PostCutoverCleanup.md) を参照する。

対象: #564、本PR: #565。
設計の調査基準はmain `b211bc868815f794523e4df5a06d8dfd5291f9ec`。
今回の最新照合対象は `c409bc22f85ad1a9701ea6aa80567596c17856d0`。着手時の基準コミットから#545がマージされたため取り込み、ルート・認可に変更がないことを再確認した。

本PRは設計・対応表・テストだけを追加する。現在のEntra認証・認可、DB schema、GUID、クラウド設定を変更しない。
後続PRは各Issueの依存PRがマージされてから着手する。#565に先行依存はない。

## 根拠と優先順位

- [採用設計の保存版](AdoptedDesign-20261115.md): 元の設計書を収録。A2の変更対象、B3/B10のAPI契約、C2の不変条件、D1-01の棚卸し範囲が本PRの根拠。
- [現行APIの固定対応表](EndpointAuthorization.md): 各APIのEndpointDataSourceと照合する98操作、公開/内部経路、匿名例外。
- [現行の認可仕様](../Authorization.md): 今動作しているLegacyの説明。
- [Firebase・Entraの設定契約](Configuration.md)と[ステージング確認表](StagingChecklist.md): #566の設定入力・確認手順・担当者作業。現行コードへの設定有効化ではない。
- [EntraM2M の明示登録](EntraM2M.md): #572 の Application 専用 permission と caller allowlist、スキーム境界。テスト host で検証し、API/CLI の切替は後続タスク。
- 親Issue #564の37分割と本書は、元の14 PR案を具体化する。元設計の「通常操作は最大約1時間」の記述は、下記の同期失敗時の制限を含めて解釈する。

## 維持する境界

| 項目 | 採用方針 |
|---|---|
| 人間の認証 | Firebase ID token、Google/Microsoft。独自パスワード/独自JWT/SMS/追加Firestoreを導入しない |
| 権限の正本 | 独立UserManager API/DB。Custom Claimsは`role`一値、`app_user_id`内部GUID、正整数`claims_version` |
| ロール階層 | Reader=User/Writer/Admin、Writer=Writer/Admin、Admin=Admin。認証成功と招待済みActiveを区別 |
| 通常操作 | 署名JWTで閲覧・単件個人操作を認可し、個人データは所有者を検証 |
| 重要操作 | Writer/Admin、個人bulkは毎回最新Role/Active/UID紐付け/version・失効状態を確認。照会不能は503、古いJWTへfallbackしない |
| M2M | Entra CCF/MSALを維持。独立EntraM2M scheme・専用permission・caller allowlist。人間Adminを付けず、サービスoidを個人IDにしない |
| API経路 | 人間の公開APIはFirebaseHuman、M2Mは`/internal/v1/**`。同一操作で両schemeを合成しない |
| 既存ID | UserManager PK≠個人データUserId=旧OID。内部GUID→旧所有者OIDのローカル対応表と明示CLIで保全。GUID/Blobキーの書換やEmail一致による統合は禁止 |
| 招待 | 安全乱数、hash保存、期限、単回使用、取消。全員を管理者の本人確認・承認対象とする。Email/verifiedだけでActive化しない |
| 同期 | DB変更・同期予定・成功監査を原子的に保存。Firebase障害でDBの降格・停止を戻さない。version/排他/read-back/Unknown/再試行で収束 |
| 実行環境 | 独立ACA Consumption、Min0/Max1、0.25vCPU/0.5GiBを初期候補。常駐workerの完了に依存せず即時/管理者/終了型Jobで同期 |
| credential/費用 | Spark維持、初期は最小権限SAキーを安全に注入。WIFはPoC後。無料枠はsubscription共有であり0円を保証しない |

FirebaseにはCASがないため外部Claimsの厳密な単調性を保証しない。
停止/Claims削除/refresh失効が失敗中は通常JWT操作の残存を「必ず1時間以内」と保証しない。
重要操作はDBで先に拒否する。剥奪commit後に始まる新しい判断は拒否し、既に認可済みのin-flight操作とは区別する。
最新認可の成功結果をキャッシュした再利用可能な許可券にしない。

## 段階移行の明示モード契約

以下の`Authentication:Mode`は**後続実装が満たす設定契約**であり、本PRで追加・読み取り・設定しない。
現行の設定へこのキーを追加しても新認証が使えるわけではない。

| モード | 人間API | M2M | 有効化条件 |
|---|---|---|---|
| Legacy | 現行Entra Bearer、現行Reader/Writer/AdminとOID | 現行CCFの既存経路 | 現在の稼働状態。本PRと後続の未有効な土台はここで維持 |
| Firebase | 公開APIはFirebaseHumanを単独で明示。招待前はFirebaseSignedInのみ | EntraM2Mを内部経路だけへ単独で明示 | テストhost/開発で必要な依存機能が完成、本番は#600の全gate合格と明示切替後 |

- 一つのデプロイの人間用公開APIにLegacyとFirebaseを同時に適用しない。UI・三API・内部callerの整合する構成を明示的に選ぶ。
- Firebaseの署名/issuer/audience/claim検証失敗、設定欠落、UserManager障害でLegacyへ自動fallbackしない。無効なモード・必須設定欠落は起動時に拒否する契約とする。
- 未完成のFirebase機能は本番へ公開しない。土台を先にマージする場合もテストhost/開発構成だけで検証する。
- Firebaseでは各操作に単一の専用policy/schemeを明示し、全Controllerへの旧Reader/Writer強制と新policyを重ねない。Default/Fallbackは拒否する。
- 新認証handlerを追加するだけのPRで既定schemeや公開APIを切り替えない。本PRのruntimeテストは**現行Legacy**を固定し、後続で実装・有効化する際に対応表も明示更新する。
- 切替後の障害では重要操作/ログインを停止しDB正本と監査を保全する。剥奪済み利用者を復活させる無条件のLegacy復帰は禁止。

## 本番有効化のgate（#600で記録）

実行順は [切替・復元手順](CutoverRunbook.md)、判定と証跡は [検証レポート](CutoverVerification.md) を参照する。

- 実DBの内部GUID/旧OID/四種の個人データ/ImportTaskを照合し、一意・孤立なし・衝突なし・件数一致を確認。実DBの確認結果を架空fixtureで代替しない。
- 実Entra tokenとmanifestのissuer/audience/version/idtyp/application permission、Register専用callerを確認。M2M CCFの実呼出しが継続する。
- Google/Microsoft個人・組織、未招待UID拒否、同一origin redirect、Safari/複数タブを実機で確認。
- SA/OAuth Secretの最小権限・保管・更新・旧key無効化を演習。Secretや生tokenをGit/Issue/PR/CIログへ出さない。
- 旧Writer/Admin JWT、同期timeout、UserManager停止、インポート待機中の権限剥奪を拒否する。
- 本番artifactでE2E bypass、unsigned emulator token、`/__test/**`を拒否する。
- ACA cold start/メモリ/SQL/Job並走、共有無料枠と追加費用を測定する。
- バックアップ復元、切替後差分の保全、maintenance・復旧手順をレビューする。

## このPRの検証と再現

```bash
dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj -m:1 --filter 'FullyQualifiedName~Authorization|FullyQualifiedName~LegacyDataOwnerIsolationTests|FullyQualifiedName~AuthenticationTests'
```

`EndpointAuthorizationTests`は本番三APIをTesting/Development/Productionで起動し、全ルートを固定表と完全比較する。
Reader/Writer/Adminの実効policyを全Controller操作で照合し、ロール無し/未知ロールも拒否する。
匿名サムネイル以外の全操作へHTTPを送り401を確認する。開発healthとmiddlewareのSwaggerも別途検査する。
未指定操作追加・policy削除・匿名化の負例で、棚卸し検査が失敗することを確認する。

`LegacyDataOwnerIsolationTests`は架空UserManager DBの内部GUID≠OIDを作り、同じ映画/人物に二人分の個人データを保存する。
本番のController→Service→RepositoryとSQLiteを通し、所有・Wishlist・映画レビュー・人物レビューの参照/更新/削除が相互干渉しないことを確認する。
テストtokenに内部GUIDも含め、LegacyではOIDが保存キーであり内部GUIDへ置換されないことを検証する。
新しいID対応表・Firebase handler自体は後続の範囲であり、このfixtureの合格を移行完了と扱わない。

未実施: 実OAuth、実Entra token/manifest、実DB照合、実ACA/Firebase、鍵更新・本番復元演習。
戻し方: 追加文書・テスト・テスト参照だけを戻す。DB migration・認証設定の変更はない。
