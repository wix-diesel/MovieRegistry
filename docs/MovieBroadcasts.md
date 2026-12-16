# 映画のBS・CS放送予定

映画詳細の「視聴方法」に、配信サービスと放送予定をまとめて表示する。既存のレビュー、評価、メモ、所有・ウィッシュリストの保存処理は従来のAPIを使う。

## 登録と表示

- Writer / Admin は映画詳細、または管理画面の「BS・CS放送管理」（`/settings/movie-broadcasts`）から放送予定を登録できる。管理ページでは映画IDで対象作品を確認し、登録・編集・削除できる。User は映画詳細の閲覧と絞り込みを利用できる。
- 放送種別（BS / CS）、チャンネル名、開始・終了日時は必須。チャンネル番号、字幕・吹替・原語、料金、画質、番組ページURLは任意。
- 日時入力と表示は日本時間（JST）。APIはオフセット付き日時を受け取り、データベースにはUTCで保存する。
- 現在放送中、または取得時刻から30日以内に開始する予定を開始日時順に表示する。終了済みの予定は表示しない。
- 日時・チャンネル・字幕／吹替・料金・画質を1件1行で表示し、放送種別と音声で絞り込みできる。狭い画面では一覧内を横スクロールする。
- 次回放送カードと、一覧のカレンダー追加・編集・削除ボタンは表示しない。番組ページURLがある場合はチャンネル名から開く。
- 配信サービスは提供形態を行見出しにまとめ、サービス内にはロゴと名前だけを表示する。リンク先はAPIが返すTMDB視聴ページを使い、URLがない場合は遷移操作を表示しない。
- 番組ページURLはHTTP / HTTPSのみ許可する。料金や音声が未確認の場合に、無料・字幕と推定して表示しない。
- 取得失敗と未登録を別々に表示する。放送予定の取得失敗時も配信サービスは表示する。

手動登録とJSON・CSV一括登録に対応する。アプリ内では番組表提供事業者との連携や自動収集を行わない。外部で放送予定を収集する場合は、独立した [放送予定取得CLI](../tools/broadcast-schedule/README.md) を利用できる。CLIの出力に `tmdbId` または `movieId` を追加し、登録形式に変換する。本番データにサンプルの放送予定は追加しない。管理ページの一覧は期間制限なしで過去・30日後以降も表示する。

## JSON・CSV一括登録

管理ページの「JSON・CSV一括登録」でファイルを選択（1MB以下）、またはJSON・CSVを貼り付ける。「取り込み内容を確認」で入力内容と日本時間の日時を確認してから登録する。各行にTMDBの映画ID（`tmdbId`）、MovieRegistryの映画ID（`movieId`）、または作品名（`title`）を指定する。`movieId` は映画詳細URLの `/movies/123` の数字に対応する。

### CSVの例

UTF-8（BOM付きも可）のカンマ区切りで、先頭行に列名を指定する。ヘッダーを除き1回500件まで。超える場合はチャンネル別などに分割し、それぞれにヘッダーを付ける。タイムゾーンなしの日時は日本時間として扱う。任意項目は空欄にできる。

```csv
tmdbId,title,band,channelName,channelNumber,startsAt,endsAt
550,ファイト・クラブ,BS,WOWOWシネマ,193ch,2026-12-01 21:00,2026-12-01 23:00
```

WOWOW確認用CSVの「作品名」「チャンネル」「開始日時（日本時間）」「終了日時（日本時間）」も利用できる。「TMDB」（参照URL）と「備考」は登録しない。映画IDは `tmdbId` 列から取得する。`band` 列がない場合、WOWOWプライム・ライブ・シネマはBSの191ch・192ch・193chとして補完する。

### JSONの例

```json
{
  "items": [
    {
      "tmdbId": 550,
      "band": "BS",
      "channelName": "WOWOWシネマ",
      "channelNumber": "193ch",
      "startsAt": "2026-12-01T21:00:00+09:00",
      "endsAt": "2026-12-01T23:00:00+09:00",
      "audio": "Subtitled",
      "isFree": false,
      "quality": "HD",
      "programUrl": null
    }
  ]
}
```

- IDで指定する場合は `tmdbId` と `movieId` のいずれか一方を正の整数で指定する。IDが不明な場合は `title` を指定し、必要に応じて照合用の製作年（`productionYear`）を付ける。放送予定には `band`、`channelName`、`startsAt`、`endsAt` が必須。日時は `+09:00` や `Z` 付きで指定する。
- `audio`：`Unknown`（省略時・未確認）、`Subtitled`（字幕）、`Dubbed`（吹替）、`Original`（原語）。`isFree`：`true`（無料）、`false`（有料）、`null` または省略（未確認）。その他の項目は省略可能。
- 1回1〜500件。複数映画を混在できる。APIの本文上限は2MB。
- 既定では、MovieRegistryに未登録の映画の行だけをスキップする。「映画も新規登録する」を選ぶと、通常のTMDB映画登録と同じ処理で、人物・クレジット、画像、外部IDなどを登録する。あらすじは日本語を優先し、未掲載の場合は英語を使う。レビュースコアは通常の定期同期で取得する。明示した `movieId` が存在しない行は常にスキップする。
- TMDBで作品が見つからない場合はスキップ、または入力した `title` で映画を登録する。製作年は照合用に保持し、公開日は補完しない。複数候補やTMDBへの照会失敗は行単位の失敗として記録する。
- 「登録を開始」でRegisterがジョブを受付する。依頼者は「一括登録履歴」でステータス、登録・スキップ・失敗の件数、行ごとの理由を確認できる。TMDB映画は放送予定の確定前に登録し、同じタスクIDに作成結果を記録する。再実行時は登録済みの映画を再利用する。新規映画がある場合は、同じタスクIDの1ジョブを映画一括登録の履歴に表示する。
- 同じ映画・放送種別・チャンネル名・UTC開始日時は、指定したIDの種類にかかわらず重複としてスキップする。種別と局名は前後の空白および大文字小文字を正規化する。入力内の重複も対象で、最初の予定を保持する。
- 既存予定の変更は手動登録の一覧から行う。確認画面では入力内の重複を、実行時には登録済みの放送予定との重複も確認する。

## API

ImportService の `POST /api/v1/broadcast-imports/preview` と `POST /api/v1/broadcast-imports` は従来の `application/json` と `multipart/form-data` を受け付ける。ファイルを送る場合は以下のフィールドを使う。

| フィールド | 内容 |
| --- | --- |
| `file` | UTF-8 の .csv または .json（1MB以下）。貼り付けの場合は paste.txt として送信し、サーバーが内容から判別する。 |
| `registerMissingMovies` | 未登録映画も登録する場合は true。既定は false。 |
| `registerWithoutTmdb` | 未登録映画の登録時に TMDB 未掲載作品も登録する場合は true。既定は false。 |

画面は確認時と登録時に同じファイルと設定を送る。ファイル中の登録方針は使わない。ImportService は毎回解析と検証を行い、入力エラーがあればジョブを作らず HTTP 400 を返す。行別エラーの `errors` には `lineNumber`（CSV の行番号または JSON の先頭を1とする項目番号）、`field`、`message` を含める。容量超過は HTTP 413 を返す。

| メソッド | パス | ポリシー | 成功 |
| --- | --- | --- | --- |
| GET | `/api/v1/movies/{movieId}/broadcasts` | Reader | 200：items / from / until |
| GET | `/api/v1/movies/{movieId}/broadcasts/management` | Writer | 200：期間制限なしの予定配列 |
| POST | `/api/v1/movie-broadcasts/import`（Collectorの同期API） | Writer | 200：importedCount / skippedCount |
| POST | `/api/v1/broadcast-imports/preview`（Register） | Writer | 200：rows / movies |
| POST | `/api/v1/broadcast-imports`（Register） | Writer | 202：taskId |
| GET | `/api/v1/tasks`、`/api/v1/tasks/{taskId}`（Register） | Writer・依頼者本人 | 200：受付情報、件数、詳細 |
| POST | `/api/v1/movies/{movieId}/broadcasts` | Writer | 201：登録した予定 |
| PUT | `/api/v1/movies/{movieId}/broadcasts/{id}` | Writer | 200：更新した予定 |
| DELETE | `/api/v1/movies/{movieId}/broadcasts/{id}` | Writer | 204 |

手動登録で存在しない映画・映画に属さない予定は404。不正な入力や、同期APIで複数の映画に対応するTMDB IDは400。番組の終了日時は開始日時より後である必要がある。

## データベース更新

`20261031180105_AddMovieBroadcastSchedules` で放送予定テーブル、映画への外部キー（映画削除時に連動削除）、映画IDと開始日時の索引を追加する。

Collectorの `AddBroadcastImportCommits` はカタログへ書き込んだタスクの結果を保持し、Registerの `AddBroadcastImportHistory` は依頼者のタスク履歴に受付情報を追加する。両サービスの通常のデプロイ時の手順で適用する。手動適用の場合は、各コマンドの前に[接続文字列の環境変数](DatabaseMigrations.md)を対象 DB に設定する。

```sh
dotnet ef database update --project src/CatalogService/CatalogServce.API --startup-project src/CatalogService/CatalogServce.API
dotnet ef database update --project src/ImportService/MovieRegistry.Import.API --startup-project src/ImportService/MovieRegistry.Import.API
```

## 検証

サービス・コントローラーのテストで、30日間の範囲、放送中、映画間の分離、入力検証、日時変換、CRUD、ポリシー、SQLiteでの保存・並べ替え・連動削除を確認する。フロントエンドでは絞り込み、エラー・未登録、ロール別の登録、不要な行操作が表示されないこと、JST日時、配信リンクと出典表示を確認する。


