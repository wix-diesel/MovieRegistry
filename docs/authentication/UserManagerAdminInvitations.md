# UserManager の管理者向け招待 API

#585 は、採用設計 B5・B10 の招待発行、閲覧、取消、再発行を扱う。開発・テスト環境で `FirebaseAdmin:Enabled` を明示し、Firebase 管理 SDK と `InvitationAdminCurrent` による最新の管理者権限確認を設定する。本番切替は親 Issue の条件に従う。[採用設計](AdoptedDesign-20261115.md) 本番切替条件

`AdminInvitations:PublicOrigin` には招待を受け付ける UI のオリジンを設定する。既定は開発 UI の `http://localhost:58366`。HTTPS とループバック HTTP を指定できる。`AdminInvitations:DefaultExpiresInHours` の既定値は 72 時間。再発行時の有効期限は再発行時点から既定の時間を適用する。

| メソッド・パス | 入出力 |
|---|---|
| `POST /api/v1/admin/invitations` | `Idempotency-Key` と JSON の `email`、`initialRole`、任意の `targetUserId`、任意の `expiresIn`（正の整数の時間数）。初回は 201 と `invitationId`、`expiresAt`、`url` を返す。 |
| `GET /api/v1/admin/invitations` | `status`、`page`、`pageSize` は任意。各項目に取消・再発行に使う `eTag` とマスク済みメールを含む。状態は `Issued`、`PendingApproval`、`Accepted`、`Revoked`、`Expired`。承認待ちの申請には取得できた `candidateProvider`、本人確認チャレンジの期限 `verificationExpiresAt`、確認済みメールを承認根拠に使える期限 `mailboxVerifiedUntil` も含む。最大 100 件/ページ。 |
| `DELETE /api/v1/admin/invitations/{id}` | `If-Match`、`Idempotency-Key`、任意の JSON `{"reason":"…"}`。取消済みの現在版を指定した場合も 204。 |
| `POST /api/v1/admin/invitations/{id}/reissue` | `If-Match` と `Idempotency-Key`。旧招待を無効にして同じ連絡先・ロール・対象 ID の招待を発行。取消済みや期限切れの招待からも再発行できる。一度置換した招待を再度置換しようとすると 409。 |
| `POST /api/v1/admin/users` | Firebase 構成では 409 `invitation_flow_required` と招待 API の案内を返す。 |

メールは前後の空白を除き、ドメインを IDNA ASCII の小文字にする。ローカル部の文字と大小は保持する。管理者は招待する本人の確認済みメールを指定して URL を共有する。本人確認済みの既存 Entra ユーザーを移行する場合は、その内部 ID を `targetUserId` に指定する。対象は未連携の Active または Pending ユーザーに限る。[招待登録](UserManagerInvitationRegistration.md)

招待トークンは 32 バイトの暗号学的乱数を base64url で表現し、DB にはその ASCII 文字列の SHA-256 のみを保存する。URL は `/invite/accept#token=…` を使う。応答には `Cache-Control: no-store` を設定する。成功監査に招待 ID と操作受付を記録する。取消理由は冪等性の入力照合に使用する。受付再送で一致する発行・再発行は 200 で同じ ID と期限を返す。同じリンクが必要になった場合は一覧から結果の招待を特定し、現在の `eTag` と新しい操作キーで再発行する。同じ操作キーで入力を変えると 409、別キーで古い版を指定すると 412、受諾済みの取消・再発行は 409。

## 検証と切り戻し

テスト用 DB の作成・削除が可能な使い捨て SQL Server 2022 の接続文字列を `USERMANAGER_TEST_SQLSERVER` に設定し、下記を実行する。HTTP テストはテスト鍵と Firebase のテスト用応答を使用する。

```sh
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --filter 'FullyQualifiedName~AdminUsersHttpTests'
```

停止する場合は新規発行と再発行を入口で止め、必要な未使用招待を取り消す。既存の内部 ID、招待／受付履歴と紐付けを保全する。

## 一般ユーザーへの招待発行権限の付与

一般ユーザーの招待は初期状態で無効。招待できる人を増やす前に #84 の公開条件を再確認し、総務省への登録・届出等が必要な場合や要否が未確定の場合は本番で有効化しない。フレンド登録・映画共有の設定とは独立している。

開発・検証時は UserManager で `FirebaseAdmin:Enabled`、`InvitationRegistration:Enabled`、`UserInvitations:Enabled` を有効にし、Web は `VITE_USER_INVITATIONS_ENABLED=true` をビルド時に設定する。Docker は同名のビルド引数を使用する。

| メソッド・パス | 認可と動作 |
|---|---|
| `PUT /api/v1/admin/users/{userId}/invitation-permission` | InvitationAdminCurrent。管理画面の対象行で確認した `If-Match`、`Idempotency-Key` と `{"canInvite":true}` または `{"canInvite":false}` を指定する。ロールは変わらない。 |
| `GET /api/v1/users/me/invitation-permission` | InvitationCurrent。利用中で、管理者から許可を受けた User・Writer の本人に限り `canInvite` が true になる。 |
| `POST /api/v1/users/me/invitations` | InvitationCurrent。発行時に権限を再確認する。`Idempotency-Key` と JSON の `email` だけを受け付け、発行者を記録する。新規登録用の User ロールに固定し、対象ユーザー ID・ロール・期限の指定は拒否する。 |

許可を受けた本人は設定画面で招待 URL と QR コードを発行し、アプリ外で相手に渡す。メールの自動送信は行わない。URL は初回応答だけに含まれる。期限・受諾時の本人確認・使い切りの条件は[通常の招待登録](UserManagerInvitationRegistration.md)と共通。招待を受諾してもフレンド関係や所有情報の閲覧権限は付与されない。

招待権限の取消や機能の無効化は以後の発行を止める。既に発行したリンクも停止する場合は、管理者が招待管理から個別に取り消す。
