# お知らせの運用

React は Azure Blob Storage の公開 `announcements/index.json` を直接読み込み、詳細ページを開いた際に対象の Markdown を取得します。ブラウザーの既読履歴は配信先とログインユーザーごとに保存されます。コンテンツの公開はアプリから独立しており、記事の更新でアプリを再ビルドする必要はありません。[設計書](Announcements-Design.md)

## 原稿を作成・更新する

1. リポジトリ直下の `announcements/articles/` に UTF-8 の Markdown を作ります。たとえば `2026-12-06-001.md` とします。本文の見出しは `##` から始め、タイトルや公開日時はインデックスに記載します。
2. `announcements/index.json` の配列に項目を追加します。必須の `id` は一意な文字列、`title` はタイトル、`publishedAt` はタイムゾーン付き ISO 8601、`category` は `feature`、`maintenance`、`bugfix`、`general` のいずれか、`important` は真偽値、`file` は `articles/<名前>.md` です。`summary` は任意の文字列です。不明なカテゴリは「その他」として表示します。

   ```json
   {
     "id": "2026-12-06-001",
     "title": "映画検索機能を改善しました",
     "publishedAt": "2026-12-06T09:00:00+09:00",
     "category": "feature",
     "important": false,
     "summary": "検索条件を追加しました。",
     "file": "articles/2026-12-06-001.md"
   }
   ```

3. 画像を添える場合は `announcements/articles/media/` に PNG、JPEG、WebP、GIF または AVIF を置き、Markdown で `![説明](media/filename.webp)` と参照します。外部画像と生 HTML は表示されません。
4. Node.js 26 で `node .github/scripts/validate-announcements.mjs` を実行し、PR で原稿をレビューします。インデックスと本文は同じ PR に含めます。
5. 更新時は同じ ID を使います。掲載を終了するときはインデックスから項目を外します。配信処理は、古いインデックスの参照先を維持するため Blob を自動削除しません。ロールバックは原稿変更の revert を `main` にマージして再公開します。

公開先は匿名で読み取れます。個人情報、認証情報、トークン、機密情報、未公開の脆弱性情報は原稿に含めないでください。未来日付は UI 上の表示条件です。公開前に秘匿が必要な記事は、公開時まで配信用ブランチにマージしないでください。キャッシュや閲覧者が保存済みのファイルは回収できません。

## ローカルで確認する

`src/Web/MovieRegistry.Web` で既存のローカル認証設定を用意し、`pnpm install --frozen-lockfile` と `pnpm dev` を実行します。配信先の既定値は `/announcement-content` です。ログイン後に `/announcements` を開きます。サンプルファイルは `public/announcement-content/` にあります。Azure への接続は不要です。配信用原稿を確認する場合は、その JSON と Markdown を別の作業ディレクトリに退避したサンプルの代わりに一時配置してください。サンプルディレクトリと配信用原稿は独立しています。

## Azure と UI の配信先をセットアップする

TST・prod では、リーガル通知と同じストレージアカウント内の専用 `announcements` コンテナを使います。CORS、コンテナ単位の RBAC、OIDC の信頼設定は [IaC の手順](https://github.com/wix-diesel/MovieRegistry.IaC/blob/main/docs/announcements.md)で準備します。配信先の URL は Web コンテナの起動時に自動設定されます。TST と prod のストレージアカウントは環境ごとに分けます。

## GitHub Actions を設定する

GitHub Environments に `announcements-dev` と `announcements-prod` を作り、次の Environment variables を環境ごとに設定します。

| 変数 | 値 |
| --- | --- |
| `ANNOUNCEMENTS_AZURE_CLIENT_ID` | Azure 公開専用 Entra アプリのクライアント ID |
| `ANNOUNCEMENTS_AZURE_TENANT_ID` | Entra テナント ID |
| `ANNOUNCEMENTS_AZURE_SUBSCRIPTION_ID` | 配信先の Azure サブスクリプション ID |
| `ANNOUNCEMENTS_STORAGE_ACCOUNT` | リーガル通知と共用する、環境専用のストレージアカウント名 |

両 Environment の配信ブランチを `main` に限定します。PROD は利用できる場合に必須レビューも設定します。[Announcements ワークフロー](../.github/workflows/announcements.yml)は、PR では検証のみを実行し、`main` の原稿変更を DEV に配信します。PROD は Actions の **Run workflow** で `main` と `prod` を選び、必要な承認を通して配信します。DEV も手動実行できます。空の配信用インデックスを初回公開すれば、UI には空状態が表示されます。

DEV の配信変数がすべて空の場合、自動実行は原稿を検証したうえで警告を残し、配信を省略します。変数が一部不足している場合や、手動実行で変数が不足している場合は、未設定の変数名を表示して失敗します。設定完了後は **Run workflow** から `main` と `dev` を選ぶと、現在の原稿を初回配信できます。

配信は環境ごとに直列化し、検証後に本文・画像をアップロードし、最後にインデックスを更新します。旧本文の削除はこのワークフローでは行いません。インデックスと本文の HTTP キャッシュは最大300秒です。開いたままの画面では、画面遷移やフォーカス復帰で再取得されるまで表示が残る場合があります。

## トラブルシューティング

| 症状 | 確認箇所 |
| --- | --- |
| 未設定の案内 | UI のビルド設定または起動時設定が対象環境へ反映されたかを確認します。 |
| 一覧の取得エラー | コンテナの匿名アクセスレベル、`index.json` の公開状況、UI オリジンと CORS、CSP、JSON 検証を確認します。`curl -i -H 'Origin: https://ui.example.com' '<BASE_URL>/index.json'` で応答を確認できます。 |
| 本文が見つからない | インデックスの `file` と Blob 名の大文字・小文字を含めた一致、公開ワークフローの結果、過去の本文が残っているかを確認します。 |
| 配信に失敗する | Environment の設定、フェデレーションの Subject、サービスプリンシパルのコンテナ RBAC、Azure 側の権限反映を確認します。 |
| 変更が見えない | ブラウザーのキャッシュと公開日時を確認し、約5分後に画面を開き直します。 |
| 既読が保存されない | ログイン中のユーザーと、ブラウザーのストレージ設定を確認します。端末間の同期はありません。 |
