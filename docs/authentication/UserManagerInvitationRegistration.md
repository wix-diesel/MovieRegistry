# UserManager の招待登録と利用状態

管理者または[招待権限を付与された利用者](UserManagerAdminInvitations.md)が招待 URL を発行して本人に共有する。新規登録では、本人が招待先と一致する確認済みメールアドレスで Firebase にログインし、ユーザー名の入力、利用規約への同意、プライバシーポリシーの確認を行って受諾する。

`FirebaseAdmin:Enabled=true` と `InvitationRegistration:Enabled=true` を設定し、Firebase Human JWT と管理 SDK を構成する。従来の承認待ち申請も、申請時のアカウントで有効なリンクを開き直せば同じ手順で登録できる。[採用設計](AdoptedDesign-20261115.md)

| メソッド・パス | 認可と入出力 |
|---|---|
| `POST /api/v1/invitations/preview` | FirebaseSignedIn。JSON の `token` を受け取り、200 と `kind`（`New` または `Migration`）、`requiredActions`（各要素は `kind`、`version`、`action`）を返す。 |
| `POST /api/v1/invitations/accept` | FirebaseSignedIn。JSON の `token`、`actions` とヘッダーの `Idempotency-Key` が必須。新規登録には `userName` も必須。登録後は 200 と `invitationId`、`status: Active` または `PendingActivation` を返す。 |
| `GET /api/v1/users/me/registration` | FirebaseSignedIn。200 と本人の状態。未申請・未登録は `NotRegistered`。申請中は自分の招待 ID、本人確認期限、手動メール確認の状態を返す。 |

事前確認と受諾では Firebase Admin SDK で ID トークンの停止・失効と UID を確認する。署名済みのサインインプロバイダーの連携先メールと、SDK が取得した確認済みの Firebase メールが、どちらも招待先と一致することを要求する。メールを照合できない場合は招待を消費せず、403 `invitation_email_not_verified` を返す。

事前確認では移行先本人の文書操作と初版免除を考慮し、既存の名前やメール、招待 ID を返さない。招待・文書操作履歴・監査を更新せず、HTTP ログと応答のキャッシュを抑止する。事前確認は受諾とは別に発行者と UID ごとに毎分 5 回までとし、超過時は 429 を返す。受諾済み・承認済み・期限切れ・取消済みの招待は 410、いずれかの文書に現行版がない場合は 503 を返す。

開発検証用の `password` サインインでは、Firebase UID をプロバイダーの識別子として記録し、Admin SDK で取得した最新の確認済み Firebase アカウントのメールを招待先と照合する。 [開発環境のメール・パスワード認証](PasswordLoginDev.md)

新規登録の `userName` は前後の空白を除いて UTF-16 で 1〜100 単位とし、制御文字を含めず、重複は許容する。`actions` には事前確認で得た両文書の `kind`、`version`、`action` と、本人が操作を行ったことを示す `confirmed: true` を送る。操作が不足している場合は 400 `invalid_document_actions`、版が変わった場合は 409 `document_actions_changed` を返す。

移行招待は既存ユーザーの名前を維持する。`userName` の指定は 400 `invalid_invitation_input` となる。`actions` には既存ユーザー本人に必要な文書操作だけを送る。初版免除や対応済みの履歴により必要な操作がなければ `[]` を送る。

Web の招待画面では、事前確認で返った文書の指定版を取得し、本人が同意・確認して「招待を受ける」を押したときに送信する。事前確認後に必要な版や操作が変わった場合は招待内容を再確認できる。

招待は一つの UID だけが使用できる。ユーザー、UID の紐付け、招待の消費、同期予定、監査、本人が送った文書操作の履歴を同時に確定し、確定後に Firebase へ権限を同期する。監査上の確認方法は `VerifiedProviderEmail`。同じ本人が受諾を再送した場合は登録済みの状態を返し、権限の反映が残っていれば同期を試みる。Web は状態が `Active` になったら ID トークンを更新する。

確定済みの `Idempotency-Key` では、招待トークン、前後の空白を除いた名前、文書の種別・版・操作・確認の有無を照合する。配列の並びを変えても同じ要求として扱い、入力を変更すると 409 `idempotency_key_reused` を返す。改定後も確定時の要求をそのまま再送でき、再送によって新版への操作履歴が追加されることはない。旧形式の受付は、本人の登録時の文書操作を保存済みの履歴から特定できる場合に照合する。

受諾のレート上限は UID ごとに毎分 5 リクエスト。招待トークンは JSON 本文で送る。従来の承認待ち申請に対する確認は [招待承認](UserManagerInvitationApproval.md) を参照。

不明な招待や別 UID の確認先は 404。期限切れ・取消・別 UID が先に申請した招待を受諾しようとすると共通の 410 `invitation_unavailable`。移行対象や UID が既に紐付いている場合は 409。Firebase または DB の照会障害は 503。申請状態の参照と再送でトークン、ハッシュ、チャレンジ、対象メールは返さない。

## 検証と切り戻し

使い捨て SQL Server 2022 の接続文字列を `USERMANAGER_TEST_SQLSERVER` に設定する。テストは隔離 DB へ migration を適用し、署名テスト鍵と Firebase Admin SDK のテスト用応答を使って HTTP と DB の確定結果を確認する。

```sh
dotnet test tests/UserManager.Tests/UserManager.Tests.csproj --configuration Release --filter 'FullyQualifiedName~Registration|FullyQualifiedName~InvitationPreview|FullyQualifiedName~MailboxChallenge|FullyQualifiedName~FirebaseUserAdminTests'
dotnet ef migrations script 20261117022855_AddInvitationsAndClaimsSync 20261118094558_AddInvitationRegistration --idempotent --project src/UserManager/UserManager.API --context UserDbContext
```

切り戻しは `InvitationRegistration:Enabled=false` で受付と確認を停止する。登録済みユーザー、承認待ち申請と監査履歴は DB に保持される。
