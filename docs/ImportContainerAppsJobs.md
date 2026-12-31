# インポートジョブの構成と運用

Azure の Import API は入力と依頼者を Import DB に保存してから、システム割り当て Managed Identity で ARM の Job 起動 API を呼びます。HTTP 202 はタスクの永続化を示します。Job は同じ Import API イメージを単発モードで起動し、結果を保存して終了します。Import API がスケールゼロになった後も実行は続きます。Catalog が内部認可を照会すると、Import API は必要な間だけ HTTP スケールします。

開発環境では Channel とローカルワーカーが同じ実行処理を呼びます。ワーカーは起動時と稼働中に未処理のタスクを復元します。Azure モードではインポートと旧ファイル清掃の定期ワーカーを起動しません。

## 状態と整合性

- 映画・ドラマの CSV、JSON、ID 入力は、入力から決まる処理順と結果を Import DB に保存します。成功、スキップ、恒久的な入力エラーを確定済みとして扱います。完了時はそれらを順に集計し、詳細結果にまとめます。
- Catalog は `(TaskId, ItemIndex)` の登録記録を作品の作成・更新と同じトランザクションで保存します。再開時に最初の未確定作品の記録を確認して、Catalog だけが確定していた場合も成功件数と作品 ID を復元します。Catalog の登録記録には現時点で自動削除期限を設けていません。
- 放送予定は既存のタスク ID 単位の整合性を維持します。登録途中の TMDB 作品と、トランザクションで確定した放送予定の結果を Catalog が記録します。進捗件数は放送予定の確定時に更新します。
- DB の直列化トランザクションにより、異なるタスクを含め有効な処理リースは一つです。リースは2分間有効で、30秒ごとに更新します。終了時は解放を試み、強制停止後は期限切れで再開できます。Catalog への書込みは両サービスが毎回現在の権限とリースを照合します。照合後に送信済みの書込みは完了することがあり、作品の登録記録で再送を保護します。
- Azure の競合した実行は、5秒から最大30秒まで間隔を伸ばしながら15分を上限に実行権を待ちます。その後は失敗終了し、Azure のリトライ対象になります。待機は起動されたコンテナの中でのみ発生します。連続して実行権を取れない場合は、先行処理終了後に履歴から再実行します。開始順は保証されません。
- 一時障害では入力を保持します。映画単位の試行は3回までで、指数バックオフを使います。Catalog と TMDB の対象応答に `Retry-After` があれば待機します。長い待機は DB に記録して次の実行へ引き継ぎます。ローカルの自動復旧は連続3回の一時障害で止まり、手動再実行で再開できます。
- 認可拒否はタスクをエラーにし、認可サービスの一時的な障害は再実行可能な中断にします。入力不備は恒久的なエラーとして扱います。既存のキャンセル API は準備状態のタスクをキャンセルできます。開始済みのタスクを止める場合は運用者が Job 実行を停止します。停止したタスクの入力と途中結果は次の実行に利用できます。
- Azure は画像 URL を既存の方式で登録します。ローカルで画像アップロードモードを選択した場合、画像転送は作品の DB トランザクションの外にあります。作品確定直後の強制停止では、画像が未転送のまま作品を再開することがあります。

## 設定

| 設定 | 値 |
| --- | --- |
| `ImportJob__ExecutionMode` | `Local` または `AzureContainerAppsJob`。Development と Testing の既定値は `Local`。本番 Web API では明示が必要。 |
| `ImportJob__RunLocalWorker` | Local の既定値は `true`。単発モードを手動で検証する間は `false` にできる。 |
| `ImportJob__Azure__SubscriptionId` | 対象 Job のサブスクリプション GUID。 |
| `ImportJob__Azure__ResourceGroupName` | 対象 Job のリソースグループ。 |
| `ImportJob__Azure__JobName` | 対象 Job の名前。 |
| `MovieRegisterApi__UseInternalCatalog` | インポート実行時は `true`。 |
| `ConnectionStrings__ImportTasks` | Import DB の接続設定。 |
| `M2MClients__Catalog__*`、`M2MClients__UserAuthorization__*` | 既存の Register 専用 Entra クライアント設定。 |
| `Tmdb__BaseUrl`、`Tmdb__ApiKey` | 既存の TMDB 設定。 |
| `PayloadStorage__BasePath` | 旧ペイロードの保存先。現在受け付ける入力は SQL に保存。 |

### 開発環境で単発実行する

通常は既存のローカル Docker Compose の構成を使います。CLI で実行を制御する場合は、`MOVIEREGISTRY_IMPORT_RUN_WORKER=false` を指定して Register を起動し、いつも通りタスクを受け付けます。同じ Compose プロジェクトと設定ファイルを使い、取得したタスク ID をセットします。

```sh
export MOVIEREGISTRY_IMPORT_RUN_WORKER=false
docker compose -f src/compose.local-firebase.yml up -d register
docker compose -f src/compose.local-firebase.yml --profile import-worker run \
  --rm --name mr-import-worker import-worker import --task-id "$TASK_ID"
```

別の端末から `docker kill mr-import-worker` で停止でき、リースの期限が切れた後に同じコマンドで再開できます。ローカルの依存サービスと Import DB は作業中も起動しておきます。Compose の既存認証構成を使う場合は Firebase と Entra の設定が必要です。CI の HTTP 結合テストと Playwright の E2E ホストでは外部認証と TMDB をスタブ化し、Azure リソースなしで実行します。

Docker を使わない場合も、同じ設定で `dotnet MovieRegistry.Import.API.dll import --task-id "$TASK_ID"` を実行できます。単発モードに HTTP リスナーはありません。

| 終了コード | 意味 |
| --- | --- |
| 0 | 完了済みまたはキャンセル済み。個々の作品の恒久的失敗は完了結果に含む。 |
| 1 | 一時障害または実行待ちの上限。 |
| 2 | 入力引数、設定、タスクの恒久的エラー。 |
| 130 | SIGTERM または SIGINT による中断。 |

Container Apps Jobs は非ゼロ終了に対して共通のリトライ設定を適用します。既にエラーで確定したタスクをリトライした場合でも作品を再処理しません。

## Azure の有効化と復旧

1. Catalog DB に `AddCatalogImportCommits`、Import DB に `AddImportJobCheckpoints` を既存の DB マイグレーション手順で適用します。Catalog API と Import API は対応する同じリリースを指定します。
2. 作業中のインポートを終了させ、Azure Files をマウントした既存の Import API で `dotnet MovieRegistry.Import.API.dll --migrate-import-payloads` を実行します。移行結果の残件がゼロであることを確認します。Job は SQL 上の入力を使い、旧 Azure Files は API の移行と清掃用に残します。旧実装が既に途中まで書き込んだ入力の件数は、過去の Catalog 操作と照合して判断します。
3. TST の GitHub Environment 変数 `IMPORT_JOBS_MODE` を `provision` にして、同じリリースの Job と専用のシステム割り当て Managed Identity を作成します。Database Setup の Apply で Job の ID に Import DB の読み書き権限を設定します。Catalog API が新しい登録記録を返せる状態を確認してから、`IMPORT_JOBS_MODE` を `enabled` にして API を切り替えます。Import API の ID は対象 Job の読み取りと起動に使い、Job 自身の ID は Import DB 接続に使います。
4. TST で受け付け、実行結果、強制停止後の再開、Catalog の重複有無を確認します。RBAC の反映待ちで一時的に起動が拒否された場合は、待機後に同じタスクを再実行します。
5. 起動失敗や起動結果不明のタスクでは、履歴の「再実行」または所有者本人から `POST /api/v1/tasks/{taskId}/retry` を使用します。起動予約から2分間は重複起動を抑止します。別の所有者のタスクは 404、実行中や再試行待ちのタスクは 409 を返します。Azure の実行履歴とアプリの履歴を TaskId で照合します。

ARM の起動権限は実行テンプレートを操作できるため、Azure 上では Job が参照できるシークレットの利用権限とみなします。Web から渡す値は永続化済みタスクの GUID のみです。シークレット参照、イメージ、CPU・メモリ、コマンドは ARM で取得した定義を使用します。起動用テンプレートには `containers` と、設定されている場合は `initContainers` を含めます。定義に `volumes` が含まれていると、値が `null` でも起動 API は HTTP 400 を返します。運用者が直接起動する場合はこの形式のテンプレートを用意し、`import` コンテナの `args[2]` に対象 GUID を指定して `az containerapp job start --yaml <template>` を使用します。通常の再実行には所有者確認がある API を使います。

ロールバック時は Job の新規起動を停止し、実行中の Job を完了させるか停止後にリース期限を待ちます。次に `IMPORT_JOBS_MODE=provision` で対応済みイメージを再デプロイし、同じチェックポイントを Local ワーカーで引き継ぎます。DB の追加テーブルと列は保持します。恒久的に戻す場合は `disabled` を設定し、Incremental デプロイで残る Job とロール割り当て、Import DB の Job 用ユーザーを対象確認後に個別に解除します。

## 消費量と監視

初期値は Manual、Consumption、0.5 vCPU、1 GiB、並列度1、完了レプリカ数1、各レプリカのタイムアウト3600秒、再試行2回です。既存の最大32 MiBの入力と、JSON デシリアライズ、登録結果、TMDB 応答を同時に保持するため、TST で計測できるまでメモリに余裕を確保します。稼働中の Job と既存サービスの使用量は同じサブスクリプションの無料枠を消費します。月20回を各1時間と仮定した場合、Job の初回実行分は36,000 vCPU秒と72,000 GiB秒です。3回ずつ実行すると108,000 vCPU秒と216,000 GiB秒です。レプリカの待機時間、他サービス、Azure SQL やストレージの使用量も実績で確認します。

既存 Container Apps Environment の設定と Azure の Job 実行履歴を使用します。Log Analytics は新設しません。実行時間とメモリを TST で測り、Import API が最小0・最大1の状態で完了することを確認します。手動復旧の負担が増えた場合は、頻度を抑えた復旧スケジュールが SQL の自動一時停止に与える影響を評価します。

- [Azure Container Apps のジョブと起動権限](https://learn.microsoft.com/azure/container-apps/jobs)
- [Job 起動 REST API](https://learn.microsoft.com/rest/api/resource-manager/containerapps/jobs/start?view=rest-resource-manager-containerapps-2025-07-01)
- [Azure Container Apps の課金](https://learn.microsoft.com/azure/container-apps/billing)
