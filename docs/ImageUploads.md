# イベント駆動の画像変換

映画・人物の画像アップロード API は、申告 MIME と実際のバイト数だけを検査し、原本を非公開の `image-incoming` に保存する。API プロセスは画像をデコードせず、SkiaSharp にも依存しない。

本番の経路は **API → 非公開原本 Blob → Event Grid Basic → Storage Queue → MovieRegistry.ImageConversion.Worker → WebP と処理結果 Blob**。ワーカーは専用の Azure Function App に配備し、DB 接続情報・API の認証情報を渡さない。

## API と表示

- 映画・人物の既存アップロード URL は同じ。成功時は HTTP **202 Accepted** と画像 DTO を返す。
- Register や CLI が使う内部カタログ API も同じ変換経路に画像を登録し、既存の HTTP 200 と画像 DTO を返す。
- `Location: /api/v1/images/{id}/processing` を確認する。`HumanReader` 認可が必要。
- `processingStatus` は `Pending` / `Ready` / `Failed`。失敗理由は `processingError` に表示用の定型文を返す。例外詳細や原本データは公開しない。
- 編集画面と詳細画像は変換待ちを表示し、待機中だけ 3 秒間隔で状態を確認する。完了・失敗・画面離脱で停止する。
- 原本と結果を関連付けるキーは、エンティティ種別・ID・画像 ID・ランダムなジョブ ID で生成する。入力ファイル名は使わない。
- 状態確認時に結果を DB へ反映して映画・人物のキャッシュを無効化する。DB を常時ポーリングする常駐サービスは追加しない。
- 30 分を超えても結果がないジョブは、次の状態確認で失敗とする。画像を削除して再アップロードできる。
- 既存画像はマイグレーションで `Ready` に補完する。既存画像の一括変換と外部 URL のダウンロードは行わない。

## セキュリティと再実行

- 原本・処理結果コンテナは非公開。配信用 `images` だけを公開する。
- 入出力は 10 MiB 以下、幅・高さは 8,192px 以下、総画素数は 2,000 万以下。JPEG / PNG / BMP / WebP のシグネチャと実形式を検査する。
- 破損・途中で切れた画像、複数フレームの WebP、APNG を拒否する。WebP 品質 80、透過・EXIF 全 8 方向を維持し、元のメタデータを引き継がない。
- API はリクエスト全体 11 MiB、フォーム・同時受付数を制限する。ワーカーは 1 インスタンスにつき Queue の同時実行を 1 件に制限する。
- イベントの URL をダウンロードしない。固定のコンテナと形式検査済みキーから BlobClient を生成し、ETag が一致する原本だけを読む。
- 入力 Blob は生成後に更新しない。出力・結果の条件付き書き込みにより重複通知でも結果を上書きしない。
- 削除時は `Deleted` の状態 Blob を残し、遅延通知による再生成を防ぐ。DB レコードは再作成しない。
- 不正画像は `Failed` として正常終了する。一時的なストレージ障害は Queue の再試行に任せ、3 回失敗すると `image-events-poison` に移動する。Event Grid の配信失敗は `image-event-deadletter` に保存する。
- Function の実行期限は 1 分。ネイティブ処理の途中で協調的なキャンセルが効くとは限らないため、依存の更新と別プロセス・別権限の運用を維持する。

## ローカルの画像変換設定

Azurite を使い、カタログ API をホスト上で実行する場合は、開発環境で以下を設定する。ワーカーの設定例は [local.settings.json.example](../src/ImageProcessing/MovieRegistry.ImageConversion.Worker/local.settings.json.example) を参照する。

```dotenv
ImageJobs__ConnectionString=UseDevelopmentStorage=true
ImageJobs__PublicBaseUrl=http://localhost:10000/devstoreaccount1/images
ImageJobs__LocalEvents=true
```

入力・出力・状態コンテナと Queue は、ワーカーを `--initialize` 付きで実行すると作成できる。`ImageJobs__LocalEvents=true` は Development 環境で有効になり、API が原本の保存直後に Queue へイベントを送る。アップロードには Firebase で認証した Writer または Admin の最新権限が必要。

## Azure の構築と配備

**本番は Flex Consumption / On Demand / Always Ready 0 台に、ZIP パッケージで配備する。** ローカル用 Dockerfile をそのまま Azure の Premium プランへ配備すると固定費が発生するため、無料枠を使う構成とは分ける。

1. 画像処理専用の GPv2 Storage と、Function ホスト用 GPv2 Storage を同じリージョンに用意する。画像用アカウントでは Blob の匿名アクセスを許可し、公開するコンテナは `images` だけに限定する。ホスト用アカウントは非公開。
2. API とは別の Function App を Flex Consumption / .NET isolated 11.0 で作成する。API にも Managed Identity を割り当てる。
3. 画像用ストレージに入力・出力・状態・配信失敗用コンテナと `image-events` キューを作成する。Event Grid は原本コンテナの `BlobCreated` 通知をキューに配信する。API と Function App の各 Managed Identity には、使用するコンテナとキューの権限を割り当てる。Function App にはホスト用ストレージのアクセス権限も付与する。
4. API と Function App に次の設定を追加し、各サービスの Managed Identity で画像用ストレージに接続する。

   ```text
   ImageJobs__BlobServiceUri=https://<DATA_STORAGE>.blob.core.windows.net
   ImageJobs__QueueServiceUri=https://<DATA_STORAGE>.queue.core.windows.net
   ImageJobs__PublicBaseUrl=https://<DATA_STORAGE>.blob.core.windows.net/images
   ImageJobs__QueueName=image-events
   ```

   Function App にはホスト用ストレージと Queue トリガーの設定も追加する。

   ```text
   AzureWebJobsStorage__accountName=<HOST_STORAGE>
   ImageEvents__queueServiceUri=https://<DATA_STORAGE>.queue.core.windows.net
   ImageEvents__credential=managedidentity
   ```

5. Functions Core Tools v4、Syft、GNU coreutils を用意する。Worker は Functions の発行ファイルを配備するので、コンテナの digest の代わりに配備元の各ファイルの SHA-256 を記録する。リポジトリ直下のクリーンなチェックアウトで次を実行する。

   ```bash
   set -euo pipefail
   release=$(mktemp -d)
   git rev-parse HEAD > "$release/commit"
   dotnet --version > "$release/sdk-version"
   dotnet publish src/ImageProcessing/MovieRegistry.ImageConversion.Worker -c Release -o "$release/app"
   cd "$release/app"
   test -f host.json
   test ! -e local.settings.json
   syft dir:. -o spdx-json=../sbom.spdx.json
   find . -type f -print0 | sort -z | xargs -0 sha256sum > ../files.sha256
   sha256sum --check ../files.sha256 > ../verification.log
   func azure functionapp publish "<FUNCTION_APP>" --dotnet-isolated --no-build
   ```

   配備前に対象アプリと生成物を確認する。検査失敗時は配備しない。配備後は下記の動作検証を実施し、配備 ID、検証日時・結果とともに `$release` の直下の記録ファイルを非公開の配布記録に保管する。発行ファイル本体や接続設定は記録に含めない。

6. API の EF Core マイグレーションを適用してから新版 API を配備する。
7. 画像用ストレージのライフサイクル管理を設定する。原本は 1 日、処理状態・削除記録・配信失敗は 8 日を超えたものを削除し、Queue の既定の保持期間 7 日を超えて削除記録を残す。`images` と Function 管理用コンテナは自動削除の対象にしない。原本が既に削除されている遅延通知は無視する。
8. `image-events-poison` と `image-event-deadletter` を監視する。管理者が原因を解消してから再実行する。無効な画像を際限なく再試行しない。

## 検証

```sh
# Azurite を先に起動する。
IMAGE_TEST_STORAGE=UseDevelopmentStorage=true dotnet test tests/MovieCollector.Tests/MovieCollector.Tests.csproj
```

テストは Queue 通知の取り出し、変換・結果保存・重複通知・不正画像・古い ETag・別コンテナ・削除後の遅延通知を実際のストレージ経由で検証する。接続変数を省略するとストレージ結合テストだけをスキップする。
