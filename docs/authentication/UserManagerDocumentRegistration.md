# 規約とポリシーの新版登録

`StoreDocumentMarkdownReference` マイグレーションを適用する。UserManager API と登録コマンドの両方で、`ConnectionStrings__DefaultConnection` を対象の UserManager DB、`BlobStorage__ConnectionString` を対象環境のストレージアカウント、`Documents__MarkdownContainer` を規約・ポリシー用の非公開コンテナ名（例 `legal-documents`）に設定する。

## Markdown の配置と版の登録

1. プライベートの `MovieRegistry.Content` で承認した Markdown を非公開 Blob に配置する。たとえば原稿 `legal/privacy/v2.md` はコンテナ内の `privacy/v2.md` に置く。規約は `terms/v<版番号>.md`、ポリシーは `privacy/v<版番号>.md` とし、承認済みの版を上書き・削除しない。取消済みの版も保持する。
2. 対象の DB とコンテナを確認し、承認済みの版情報を UTF-8 の JSON で一件ずつ登録する。

```sh
dotnet UserManager.API.dll register-document privacy-v2.json
```

次はプライバシーポリシー第 2 版を通知のみにする入力例。本文は先に `privacy/v2.md` に配置する。

```json
{
  "kind": "Privacy",
  "version": 2,
  "changes": "前版からの変更点",
  "publishedAt": "2027-01-01T00:00:00Z",
  "effectiveAt": "2027-02-01T00:00:00Z",
  "requiresAction": false
}
```

- 全項目が必須。変更点は空白のみも不可。日時は UTC（末尾 Z）で、公開日時は施行日時以前とする。
- コマンドは版番号に対応する Blob を読み、本文が空白のみでない UTF-8（256 KiB 以下）であることを確認してから、版情報と本文の SHA-256 を DB に登録する。Blob を読めない場合は登録しない。
- 登録前に UserManager DB の未適用マイグレーションを確認する。未適用なら `Prepare MovieRegistry databases` の `Apply` でスキーマを更新してから再実行する。接続エラー時は失敗した段階と SQL エラー番号または Blob の HTTP 状態を表示し、接続文字列やサーバーの応答本文は表示しない。
- 利用規約（`Terms`）の全版とプライバシーポリシー（`Privacy`）の初版は `requiresAction` を `true` にする。
- 各文書の初版は 1。以降は取消済み・施行前を含め、版番号と施行日時をそれぞれ登録済みの最大値より大きくする。既存版は上書きできない。
- 登録成功時は終了コード 0、失敗時は 1 を返す。接続障害時は再実行の前に対象の文書種別と版番号で登録状況を確認する。

API は公開日時以降、取得した Markdown を登録時の値と照合して本文を返す。Blob が見つからない場合や内容が異なる場合は 503 を返す。復旧時は同じパスに登録時と同じバイト列を戻す。切替前に本文を DB へ登録した版は従来の本文で閲覧できる。旧スキーマへ戻す場合は、Markdown 版を登録する前に行う。

## 施行前の取消と訂正告知

接続先と対象の文書種別・版番号・施行日時（UTC）を確認する。次の例ではプライバシーポリシー第 2 版を取り消す。

```sh
dotnet UserManager.API.dll cancel-document Privacy 2
```

- 種別は `Terms` または `Privacy`、版番号は正の整数で指定する。施行日時より前の未取消の版だけが対象。成功時は終了コード 0 を返し、本文や変更点を保持したまま `CancelledAt` に取消日時（UTC）を記録する。施行判定と取消日時には SQL Server の同一の UTC 時刻を使用する。
- 対象なし、施行時刻ちょうどを含む施行済み、再取消、入力や接続のエラーは終了コード 1。接続障害時は再実行前に対象行の `CancelledAt` を確認する。
- 取消を確認したら、元の告知と同じ経路で、対象文書・版番号、予定していた施行日時、取消理由、その版は施行されず対応不要であることを速やかに訂正告知する。差し替え版がある場合は新しい版番号と施行日時も案内する。
- 施行後に誤りが判明した場合は、既存版を保持し、訂正した全文と変更点を `register-document` で新版として登録する。取消後の差し替えも同様に、取消済みを含む全版より大きい版番号と遅い施行日時を指定し、訂正内容と施行日時を告知する。

## 初版の導入

初版原稿のレビュー、重要なお知らせの配信、既存登録者の免除、切替・復旧は [原稿レビュー](FirstLogin-ManuscriptReview.md)、[告知手順](FirstLogin-Publication.md)、[初版切替手順](FirstLogin-Cutover.md) を参照する。
