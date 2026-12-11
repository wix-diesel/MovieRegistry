# UserManager の Firebase 管理 API

#579 は、[採用設計](AdoptedDesign-20261115.md) B4・B7・B10 の一覧、ロール変更、Claims 同期 API を扱う。前提の #577 と #578 は PR #615 と PR #617 で main にマージ済み。

`FirebaseAdmin:Enabled=true` を設定した Development / Testing 構成で、対象の管理 API に `HumanAdminCurrent` を適用する。既定構成は従来の Entra 管理経路を使用する。招待・管理画面と Graph の撤去は後続作業で扱う。

| メソッドとパス | 入力・応答 |
|---|---|
| `GET /api/v1/admin/users` | `page`、`pageSize`（最大100）。既存一覧・サマリにユーザーごとの `eTag` と `claimsSync` を追加する。 |
| `PUT /api/v1/admin/users/{userId}/role` | 一覧の `eTag` を `If-Match` に指定し、`Idempotency-Key` と JSON の `role`、任意の `reason` を送る。ユーザーと同期状態を返す。 |
| `PUT /api/v1/admin/users/{userId}/status` | `If-Match`、`Idempotency-Key`、JSON の `status`（`Suspended` または `Active`）と任意の `reason`。ユーザーと同期状態を200または202で返す。 |
| `DELETE /api/v1/admin/users/{userId}` | `If-Match`、`Idempotency-Key`、任意の JSON ボディ `{"reason":"…"}`。同期完了時は204、保留時は202とユーザーを返す。 |
| `GET /api/v1/admin/users/{userId}/claims-sync` | `desiredVersion`、`syncedVersion`、`status`、`pendingActions`、`lastError` を返す。同期予定を持たない既存ユーザーは `NotConfigured` になる。 |
| `POST /api/v1/admin/users/{userId}/claims-sync` | `Idempotency-Key` のみ指定する。ボディやクエリを付けると400。同期目標版を維持して現時点の DB 値を再照合する。 |

ロール変更先は有効な Firebase 紐付けを持つ Active ユーザーに限定する。同じロールの指定は同期目標版を維持する。対象の ETag が現在値と一致しない場合は412を返す。冪等キーは実行者と操作種別ごとに一意で、同じキーに異なる入力を渡すと409になる。同じ入力の再送は新たな更新や同期を開始せず、現在の状態を返す。保留後に手動で再試行する場合は新しいキーを使用する。

ロール更新と再同期受付は共通の SQL Server アプリケーションロックを取得し、Serializable トランザクション内で実行者の最新 Admin 権限を再照合する。ロール、同期予定、成功監査は同時に確定する。降格時はセッション失効基準と Refresh Token 失効予定も保存する。同期済みは200、保留は202で、`Location` は同期状態 GET を指す。Firebase 障害中も DB で確定した降格は重要操作の認可に反映される。

## 利用停止・再開・論理削除

#580 は採用設計 B7・B10 に従う。依存する #578 と #579 は PR #617 と PR #618 で main にマージ済み。

停止・論理削除はロール変更と同じ排他境界で自己操作と最後の Active Admin の喪失を拒否する。利用状態、セッション失効基準、Firebase 同期の目標版と操作予定、成功監査を先に確定する。Firebase の処理は DB 確定後に実行し、保留時の `Location` は同期状態 GET を指す。Firebase と一度も紐付けられていないユーザーでは DB 内の停止・論理削除が完結する。紐付け履歴があり有効な紐付けを確認できない場合も DB を確定し、同期保留を返す。論理削除は内部 GUID、旧 OID、紐付け、プロフィール、映画の個人データ、Blob、過去監査を保持する。削除済みユーザーの再開は409になる。

再開には有効な Firebase 紐付けと停止同期の完了が必要になる。再開受付は `PendingActivation` として目標版を進め、停止時の失効基準を引き継ぐ。Firebase で現在のロール・失効基準・有効化を確認した後に、同期完了と `Active` を同時に確定する。再開の同期が保留された場合は、新しい冪等キーで手動再同期を実行する。停止前の JWT と停止前に認証されたセッションは再開後も重要操作に使用できない。

重要操作は最新 DB の状態で停止直後から拒否する。署名済み JWT だけを確認する通常操作では、発行済み JWT が有効な間は許可され得る。外部同期が失敗中は、新しい JWT の発行を止められないことがあり、停止からの残存時間の上限は保証できない。

## 再現手順

使い捨て DB の作成・削除が可能な SQL Server 2022 の接続文字列を `USERMANAGER_TEST_SQLSERVER` に設定する。結合テストは HTTP 経路と署名済みテスト JWT を使い、Firebase の外部境界をテスト用の応答に差し替える。

```sh
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --filter 'FullyQualifiedName~AdminUsersHttpTests'
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release
```

一覧から得た ETag でロール変更し、同期障害時の202と旧 Admin JWT の拒否を確認する。同期状態を GET し、手動 POST で現在の DB 値への反映を確認する。同時降格、自己降格、同一操作の逐次・並行再送、412/409、任意 Claims の拒否、監査保存失敗時のロールと同期予定のロールバックを検証する。利用状態テストでは、停止 PUT → Firebase の失効失敗（202）→ 最新認可と JWT-only 認可の応答比較 → 同期 POST → 再開 PUT → 有効化の失敗と再試行 → 新規認証の許可を確認する。論理削除 DELETE では外部障害からの再同期、過去監査と参照データの保持を検証する。実 Firebase・OAuth・ACA・本番 DB は検証対象外。

## 戻し方

対象の管理更新を入口で一時停止し、確定済みの利用状態、失効基準、ロール、同期予定、成功監査を DB に保持する。
