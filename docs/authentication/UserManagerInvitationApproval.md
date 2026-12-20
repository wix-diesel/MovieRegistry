# UserManager の従来の招待承認

従来の承認待ち申請を手動で処理する場合は `FirebaseAdmin:Enabled=true`、`InvitationRegistration:Enabled=true`、`InvitationApproval:Enabled=true` を設定する。現在の招待は、本人が招待先と一致する確認済みアカウントでログインして受諾する。[招待登録](UserManagerInvitationRegistration.md)

## API での再現

1. 管理者が `GET /api/v1/admin/invitations?status=PendingApproval` から既存の申請の `invitationId`、`candidateUid`、`eTag`、メール照合結果を取得する。
2. 管理者が `POST /api/v1/admin/invitations/{id}/approve` に最新の `eTag` を `If-Match` で指定し、`Idempotency-Key` と下記の入力を送る。
3. 同期済みなら 200 と `userId`、`status: Active`、`sync` が返る。同期待ちの場合は 202 と `status: PendingActivation` が返る。同じ管理者が同じ入力・元の `If-Match`・同じ操作キーで再送すると、既に確定したユーザーの同期状況を返す。既存の再試行間隔が過ぎていれば同期を再試行する。すぐに再同期する必要があれば管理者用の `POST /api/v1/admin/users/{userId}/claims-sync` を使う。
4. 申請者が `GET /api/v1/users/me/registration` で `Active` を確認し、Firebase クライアントで `getIdToken(true)` を実行する。更新後の ID トークンで権限付き API が利用できる。

| フィールド | 指定内容 |
|---|---|
| `candidateUid` | 管理者が一覧で確認した UID。承認時に申請の UID と完全一致を検査する。 |
| `verificationMethod` | 既知の連絡経路で照合した場合は `AdminIdentityConfirmed`。手動メール確認を使う場合は `MailboxChallengeConfirmed`。 |
| `verificationBasis` | `InPerson`、`KnownPhone`、`KnownMessaging`、または手動メール確認の `InvitationMailbox`。 |
| `code` | `AdminIdentityConfirmed` のとき、申請者から既知の連絡経路で受け取ったチャレンジ。 `MailboxChallengeConfirmed` のときは省略する。 |
| `confirmEmailMismatch` | プロバイダーのメールが招待先と異なる場合、既知の連絡経路で本人を確認したうえで `true` を指定する。 |

手動メール確認を使う場合は、管理者が発行したコードを招待先へ手動送付し、同じ申請者が `POST /api/v1/invitations/{id}/verify` で消費する。承認時に申請のメール照合結果が一致し、手動メール確認の期限内である必要がある。メールを取得できない場合も、既知の連絡経路で本人確認できる。

古い版は 412、申請 UID またはコードの不一致は 403、取消・招待期限切れ・確認期限切れは 410。現在版の使用済み招待に別キーで承認する操作と重複 UID は 409。既存ユーザーへの紐付けは発行時に固定した内部 GUID を使用する。監査には招待 ID、確認方法と経路、メール照合結果を記録する。

承認後は `GET /api/v1/users/me/documents` で本人の履歴と初版免除に基づく必要な文書操作を取得できる。同意・確認の履歴は本人が操作した時点で記録する。

## 検証と切り戻し

使い捨て SQL Server 2022 の接続文字列を `USERMANAGER_TEST_SQLSERVER` に設定する。以下の HTTP テストは、署名テスト鍵と Firebase 管理 SDK のテスト応答を使用する。

```sh
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --filter FullyQualifiedName~InvitationApproval
```

`InvitationApproval:Enabled=false` で承認を停止できる。確定した紐付け、内部 GUID、監査と同期予定を保全する。誤紐付けは利用停止、セッション失効、本人確認済みの復旧手順で扱う。
