# お知らせの配信仕様

React は Azure Blob Storage の公開 `announcements/index.json` を直接読み込み、詳細ページを開いた際に対象の Markdown を取得します。ブラウザーの既読履歴は配信先とログインユーザーごとに保存されます。記事の更新でアプリを再ビルドする必要はありません。[設計書](Announcements-Design.md)

## コンテンツの形式

インデックスは JSON 配列です。各項目の `id` は一意、`publishedAt` はタイムゾーン付き ISO 8601、`category` は `feature`、`maintenance`、`bugfix`、`general` のいずれか、`important` は真偽値、`file` は `articles/<名前>.md` とします。`summary` は任意です。記事本文は UTF-8 の Markdown とし、画面がタイトルを表示するため見出しは `##` から始めます。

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

画像は `articles/media/` の PNG、JPEG、WebP、GIF、AVIF を `![説明](media/filename.webp)` の形式で参照します。外部画像と生 HTML は表示されません。公開 Blob は匿名で読めるため、機密情報や公開前に秘匿が必要な原稿は配信しません。

## ローカルで確認する

`src/Web/MovieRegistry.Web` で既存のローカル認証設定を用意し、`pnpm install --frozen-lockfile` と `pnpm dev` を実行します。配信先の既定値は `/announcement-content` です。ログイン後に `/announcements` を開きます。表示用のサンプルは `public/announcement-content/` にあります。Azure への接続は不要です。

## 配信先

TST・prod では、リーガル通知と同じストレージアカウント内の専用 `announcements` コンテナを使います。`legal-documents` は非公開です。Web の配信先 URL は環境ごとに起動時設定から渡します。本文・画像を先にアップロードし、最後にインデックスを更新します。旧本文は、キャッシュ済みのインデックスから参照される可能性があるため即時削除しません。

インデックスと本文の HTTP キャッシュは最大300秒です。開いたままの画面では、画面遷移やフォーカス復帰で再取得されるまで表示が残る場合があります。

## トラブルシューティング

| 症状 | 確認箇所 |
| --- | --- |
| 未設定の案内 | Web の起動時設定に対象環境の公開 URL が反映されたかを確認します。 |
| 一覧の取得エラー | コンテナの匿名アクセス、`index.json`、UI オリジンと CORS、CSP、JSON 検証を確認します。 |
| 本文が見つからない | インデックスの `file` と Blob 名の大文字・小文字を含めた一致を確認します。 |
| 変更が見えない | ブラウザーのキャッシュと公開日時を確認し、約5分後に画面を開き直します。 |
| 既読が保存されない | ログイン中のユーザーとブラウザーのストレージ設定を確認します。端末間の同期はありません。 |
