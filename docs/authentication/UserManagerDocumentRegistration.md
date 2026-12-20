# 規約とポリシーの新版登録

DocumentVersions のマイグレーションを適用し、環境変数 `ConnectionStrings__DefaultConnection` に対象の UserManager DB を設定する。接続先を確認し、UTF-8 の JSON ファイルを一件ずつ指定する。

```sh
dotnet UserManager.API.dll register-document privacy-v2.json
```

次はプライバシーポリシー第 2 版を通知のみにする入力例。本文と変更点を承認済み原稿に差し替える。

```json
{
  "kind": "Privacy",
  "version": 2,
  "body": "改定後の本文全文",
  "changes": "前版からの変更点",
  "publishedAt": "2027-01-01T00:00:00Z",
  "effectiveAt": "2027-02-01T00:00:00Z",
  "requiresAction": false
}
```

- 全項目が必須。本文と変更点は空白のみも不可。日時は UTC（末尾 Z）で、公開日時は施行日時以前とする。
- 利用規約（`Terms`）の全版とプライバシーポリシー（`Privacy`）の初版は `requiresAction` を `true` にする。
- 各文書の初版は 1。以降は取消済み・施行前を含め、版番号と施行日時をそれぞれ登録済みの最大値より大きくする。既存版は上書きできない。
- 登録成功時は終了コード 0、失敗時は 1 を返す。接続障害時は再実行の前に対象の文書種別と版番号で登録状況を確認する。
