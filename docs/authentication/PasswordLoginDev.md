# 開発環境のメール・パスワード認証

Firebase Authentication のメール・パスワード認証を使い、Google アカウントや実際のメールボックスを用意せずに開発検証を行えます。既存の Firebase Authentication の Spark プランと Azure Container Apps を使用します。 [Firebase の料金プラン](https://firebase.google.com/pricing)

## Firebase Console とテストユーザー

1. 開発用 Firebase プロジェクトを開きます。プロジェクト ID が PROD と異なり、Web、Catalog API、Import API、UserManager API とその Admin SDK 資格情報がすべて開発用プロジェクトを参照していることを確認します。
2. **Authentication → Sign-in method** で **Email/Password** のパスワード認証を有効にします。Google を有効にしたまま、メールリンクによるログインは無効にします。PROD の Firebase プロジェクトでは Google を有効にし、Email/Password を無効にします。
3. 開発用の **Authentication → Users → Add user** から、`writer@example.test`、`user01@example.test`、`user02@example.test` などのテストユーザーを作成します。アカウントごとに別の強いパスワードを生成し、アクセス制限のあるパスワード管理ツールで共有します。
4. 開発用の管理資格情報で Firebase Admin SDK を実行し、対象の UID に対して `emailVerified` を `true` に設定します。確認済みとして扱うのは、管理者自身が作成した開発用テストアカウントに限ります。下記の例はコンソールで作成した UID とメールを照合します。 [Firebase Admin SDK のユーザー更新](https://firebase.google.com/docs/auth/admin/manage-users#update_a_user)

管理者の端末で開発用 Application Default Credentials を構成し、一時環境で `firebase-admin` を用意します。作業前に Firebase Console のプロジェクト設定と資格情報の対象を照合してください。

```python
import firebase_admin
from firebase_admin import auth

project_id = input("DEV Firebase project ID: ").strip()
prod_id = input("PROD Firebase project ID: ").strip()
if not project_id or not prod_id or project_id == prod_id:
    raise SystemExit("Use a separate DEV Firebase project.")

app = firebase_admin.initialize_app(options={"projectId": project_id})
uid = input("DEV test user UID: ").strip()
email = input("DEV test user email: ").strip()
user = auth.get_user(uid, app=app)
if not email.endswith("@example.test") or user.email != email:
    raise SystemExit("Unexpected test account.")
auth.update_user(uid, email_verified=True, app=app)
```

### 招待とロール

1. 既存の開発用 Admin で MovieRegistry のユーザー管理を開きます。新規環境の最初の Admin は既存の初期設定手順で作成します。 [初期 Admin の設定](UserManagerIdentityMaintenance.md)
2. テストアカウントのメールに一致する招待を発行し、初期ロールに User、Writer または Admin を指定します。招待リンクを検証担当者に安全に共有します。
3. 担当者が招待リンクを開き、そのテストアカウントのメールとパスワードでログインすると、既存の招待受諾処理で Firebase UID と内部ユーザー ID が紐付き、Custom Claims が同期されます。権限変更や利用停止は既存のユーザー管理から行います。未招待テストでは Firebase ユーザーの作成とメール確認まで行い、招待は発行しません。 [招待登録](UserManagerInvitationRegistration.md)

## 環境別の設定

| 環境 | Web | Catalog API・Import API・UserManager API |
| --- | --- | --- |
| Azure DEV | 起動時の `MOVIE_REGISTRY_ENABLE_PASSWORD_LOGIN=true` と `MOVIE_REGISTRY_PASSWORD_LOGIN_PROJECT_ID=<DEV Firebase project ID>`。 `MOVIE_REGISTRY_GOOGLE_ONLY=true` | `Firebase__EnablePasswordLogin=true`、`Firebase__PasswordLoginProjectId=<DEV Firebase project ID>`、`Firebase__AllowedProviders__0=google.com` |
| Azure PROD | `MOVIE_REGISTRY_ENABLE_PASSWORD_LOGIN=false`。 `MOVIE_REGISTRY_GOOGLE_ONLY=true` | `Firebase__EnablePasswordLogin=false`、`Firebase__AllowedProviders__0=google.com` |
| LOCAL | `pnpm dev` では `VITE_ENABLE_PASSWORD_LOGIN=true`。Docker Compose では `.env/compose.env` に `MOVIEREGISTRY_ENABLE_PASSWORD_LOGIN=true` | 3 API の env ファイルで `Firebase__EnablePasswordLogin=true` と `Firebase__PasswordLoginProjectId=<local Firebase project ID>` |
| CI | 既定は無効。Auth Emulator の E2E 設定だけで有効 | 署名トークンのテストホストだけで個別に有効 |

フラグは小文字の `true` のみ有効です。Azure では Web と API の許可プロジェクト ID が各サービスの Firebase プロジェクト ID と一致した場合に有効になります。TST を DEV 検証先として使う場合は、対応するイメージを TST にデプロイします。

別管理の既存 Azure DEV を使う場合は、対象の4つの Container Apps で DEV の Firebase 設定を確認し、表の環境変数を各コンテナのテンプレートに設定して新しいリビジョンを作成します。Web には Firebase と API の公開設定を起動時に受け取るイメージを使用します。Web コンテナの起動時に `/deployment-config.js` が生成されます。

## デプロイ後の確認

- DEV で Google とメール・パスワードのログインを試し、再読み込み、ログアウト、Custom Claims 更新後のロール切替を確認します。User、Writer、Admin の操作範囲、および2つ以上の User のメモや評価が分離されることを確認します。
- 間違った資格情報で同じサインインエラーが返ること、未招待ユーザーが保護 API を利用できないこと、利用停止ユーザーが再ログインできず最新権限が必要な操作を拒否されることを確認します。
- PROD の `/login` で Google が表示され、メールとパスワードの入力欄が表示されないことを確認します。対応 Web イメージの `/deployment-config.js` では `passwordLoginEnabled:false` を確認し、3 API のフラグと Firebase プロジェクト ID を Container Apps のリビジョン設定で照合します。DEV で発行した ID トークンを各 PROD 保護 API に提示して HTTP 401 を確認します。トークンは端末の一時的な入力として扱い、コマンド履歴やログに残さないでください。

## テスト終了時

MovieRegistry で使用済みユーザーを利用停止し、権限同期とセッション失効を確認します。未使用の招待は取り消します。対象の UID を照合してから、開発用 Firebase Console の **Authentication → Users** でテストユーザーを削除し、パスワード管理ツールから該当項目を削除します。署名済み JWT だけを確認する読み取りなどには発行済みトークンの残存期間があるため、失効確認後、最後のトークンの有効期限と時計猶予が過ぎたことを確認します。 [利用停止と失効の運用](UserManagerIdentityMaintenance.md)

テスト用パスワード、ID トークン、Admin SDK 資格情報はソース、CI 変数、Web 公開設定、ログに含めないでください。Firebase 側でユーザーが作成されても、MovieRegistry の招待と初期ロールの付与が必要です。
