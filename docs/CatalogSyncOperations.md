# Collector の外部データ同期

Collector（`CatalogServce.API`）は TMDB 評価、IMDb 評価、Wikidata リンク、国内配信情報を DB に保存する。映画詳細は保存済みのデータを読み取るため、同期の設定を切り替えても表示を継続する。

## 実行設定

各設定は `TmdbReviewScore`、`ImdbReviewScore`、`WikidataLink`、`MovieWatchProvider` のセクションごとに指定する。環境変数では `ImdbReviewScore__RunOnStartup=false` のように指定する。

| 設定 | 既定値 | 動作 |
| --- | --- | --- |
| `Enabled` | `true` | `false` で、その同期の API 内実行、単発実行、および配信情報の登録時取得を無効にする。 |
| `PollingEnabled` | `true` | API 内の周期同期を有効にする。単発実行や配信情報の登録時取得には影響しない。 |
| `RunOnStartup` | `true` | 周期同期が有効な場合は起動直後にも実行する。`false` の場合は起動後に最初の `PollingInterval` を待つ。 |
| `MovieWatchProvider:RunOnRegistration` | `true` | 映画の新規登録後に、API 内のキューで配信情報を取得する。 |

### ローカルの常時起動

既定設定では、設定と資格情報が揃った同期を起動時に一度実行し、完了後は設定周期で繰り返す。起動時の負荷だけを避ける場合は、対象の `RunOnStartup=false` を指定する。ホストを最初の周期より短い間隔で再起動し続けると、その同期は実行されない。

TMDB・IMDb 評価の周期と再取得間隔は既定で 7 日、配信情報は最終試行から 30 日。Wikidata は既定で 7 日ごとに未解決のリンクを再試行する。1 回の上限件数、処理時間、再試行は従来の設定に従うため、周期だけで全件の更新鮮度は保証できない。各同期は同じホスト内で前回の処理を待つ。別の同期や配信情報の登録キューは並行して動作しうる。

### Azure Container Apps のスケールゼロ運用

Job に移す同期は API 側で `PollingEnabled=false` を指定する。API が長く稼働する場合も、当該同期は Job の UTC スケジュールで実行する。API 側で配信情報の登録時取得も止める構成では `MovieWatchProvider__RunOnRegistration=false` を設定し、未取得の映画は次回以降の配信情報 Job に委ねる。登録後すぐの取得を優先する構成では `RunOnRegistration=true` のまま使える。キューは API のプロセス内にあるため、終了時の未処理分や満杯で投入できなかった分は周期同期または Job が回収する。

Job は起動ごとに対象を一度選出する。例えば毎日実行しても、7 日や 30 日の再取得間隔に達していない映画は引き続き対象外となる。新規・期限到達後の作品は次回の Job から対象となり、積み残しや失敗によって反映はさらに遅れうる。API が Redis を使う場合は、Job にも同じ Redis 接続と `Cache__KeyPrefix` を設定する。API がプロセス内キャッシュを使う場合、Job の更新は稼働中の API のキャッシュ期限（既定 30 分）または次の API 起動で表示に反映される。

## 単発実行と Azure Job の設定

既存のスキーマを適用した DB の接続文字列を `ConnectionStrings__DefaultConnection` で指定する。TMDB の 2 種には `Tmdb__ApiKey` も必要。Job は HTTP リスナーを開かず、API の認証設定や起動時マイグレーションも必要としない。利用するイメージのタグは API と同じコミットに固定する。

```sh
docker run --rm --env-file "$catalog_job_env_file" "$catalog_image" sync tmdb-review-score
docker run --rm --env-file "$catalog_job_env_file" "$catalog_image" sync imdb-review-score
docker run --rm --env-file "$catalog_job_env_file" "$catalog_image" sync wikidata-link
docker run --rm --env-file "$catalog_job_env_file" "$catalog_image" sync watch-provider
```

| 終了コード | 結果 |
| --- | --- |
| `0` | 1 回分の同期処理が終了した。対象なし、個別の取得失敗、設定上限での打ち切りも含むため、件数と鮮度をログ・DB で確認する。 |
| `1` | 無効な同期、必須設定の不足、またはバッチ全体の失敗。 |
| `2` | 引数エラー。`sync --help` で実行できる同期を表示する。 |
| `130` | ホストの停止要求により中断。保存済みの進捗は次回の実行に引き継がれる。 |

1. [ACA Scheduled Job の例](samples/catalog-sync-job.aca.yaml) のプレースホルダーを置き換える。Job のマネージド ID に Key Vault シークレットの読取を許可し、DB や外部 API に接続できる Container Apps 環境を選ぶ。Job を作成する前に対象の API 内周期同期を停止し、旧レプリカを終了する。
2. 対象ごとに Job 名・コンテナ名・最後の引数を変更する。DB と外部 API への負荷をずらす例として UTC 毎日 01:00 の `tmdb-review-score`、02:00 の `imdb-review-score`、03:00 の `wikidata-link`、04:00 の `watch-provider` を設定する。IMDb・Wikidata の Job では TMDB キーの参照とシークレットを省ける。実行上限 900 秒はこの例の値で、同期の時間上限、接続や取得のタイムアウトを変えた場合は見直す。
3. API が停止している検証環境で Job を手動実行し、対象の集計、実行ステータス、保存結果を確認する。API を再開し、映画詳細で反映を確認する。

```sh
az containerapp job create --resource-group "$resource_group" --name "$job_name" --yaml "$job_yaml"
az containerapp job execution list --resource-group "$resource_group" --name "$job_name" -o table
az containerapp job start --resource-group "$resource_group" --name "$job_name"
az containerapp job execution list --resource-group "$resource_group" --name "$job_name" -o table
```

Job は 1 実行あたり 1 レプリカ、再試行なしとする。これは別の実行との排他にはならない。同じ DB・同じ同期の Job は 1 定義に限定し、スケジュール間隔をレプリカ実行上限より長く取る。手動実行は実行中のものがなく次回予定まで上限時間以上あることを確認してから行う。配信情報の登録時取得を併用する場合は、同じ映画に対する TMDB への二重取得や書込みの競合がありうる。配信情報の置換は DB トランザクション単位で確定する。競合を運用で避ける場合は API 側の登録時取得を無効にする。API 内同期へ戻すときは、先に対象 Job のスケジュールを止めて実行が終了したことを確認し、API 側の設定を戻す。

## 初回の映画詳細表示の計測

変更前の `9d57b01` と、変更後に 4 種の `PollingEnabled` / `RunOnStartup` をすべて `false` にした構成を比較した。各構成を新規 .NET プロセスで 5 回ずつ交互に実行した。実際の Collector の HTTP パイプラインを ASP.NET Core TestServer で起動し、外部 ID 付きの映画 4 件を同じ SQLite の初期データとして用意した。外部 HTTP は 25 ms 遅延の固定レスポンスを返し、EF Core のコマンド実行と外部 HTTP の送信を計数した。測定区間はホスト開始から、詳細画面が使う `/core`、`/review-scores`、`/watch-providers` の並行リクエストがすべて応答するまで。DB の準備時間は計測から除いた。

| 指標 | 変更前 | Job に分離 |
| --- | ---: | ---: |
| 起動時に開始した同期 | 4 | 0 |
| 初回応答までの SQL コマンド数（中央値） | 47 | 13 |
| 初回応答までの外部 HTTP 呼出し数（中央値） | 10 | 0 |
| 初回応答までの時間（中央値） | 1,463 ms | 1,090 ms |
| 起動した同期の完了まで含めた SQL コマンド数 | 53 | 13 |
| 起動した同期の完了まで含めた外部 HTTP 呼出し数 | 10 | 0 |

所要時間の範囲は変更前が 1,357–1,625 ms、分離後が 1,054–1,104 ms。この値はローカル環境での比較で、Azure 上の起動時間や SQL Server の応答時間は別途計測する。
