# ローカル画像ストレージの公開URL

リバースプロキシ配下やHTTPリクエストのない処理でローカル画像を扱う場合は、`LocalFileStorage:PublicBaseUrl` に信頼する公開URLを設定します。

```json
{ "LocalFileStorage": { "PublicBaseUrl": "https://movies.example.com/catalog" } }
```

保存時はこのURLを基準に画像URLを生成し、削除時も同じオリジンと `/catalog/images/` 配下であることを検証します。内部リクエストのHTTP/HTTPS、ホスト名、ポートには依存しません。未設定時は現在のリクエストを基準とし、リクエストもない場合は絶対URLからの削除を拒否します。相対キーの削除は常に画像ルート内に制限します。

新規画像参照の既定値 `ImageSource.External` は安全側の分類です。管理画像の作成はアップロード専用の処理が明示的に `LocalStorage` を指定します。既存DBの分類は変更しません。
