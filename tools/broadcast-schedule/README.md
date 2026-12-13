# BS・CS映画放送予定の取得

スカパー！公式の公開番組検索から、指定月の映画放送予定を取得するPython CLI。
Python 3.10以降の標準ライブラリだけで動作し、APIキーやログインは不要。
検索結果を候補として取得し、番組詳細で映画本編かを確認してから出力する。
「制作」欄の映画の製作年も出力する。

```sh
# リポジトリ直下で実行（Windowsでは python3 の代わりに py -3 も使用可能）
python3 tools/broadcast-schedule/fetch_schedule.py --month 2026-11 --output broadcasts-2026-11.json

# 対象チャンネルを限定
python3 tools/broadcast-schedule/fetch_schedule.py --month 2026-11 --channel BS193 --channel CS240 -o broadcasts-2026-11.json

# 製作年の出力を省略（映画の判定は行う）
python3 tools/broadcast-schedule/fetch_schedule.py --month 2026-11 --skip-production-year -o broadcasts-2026-11.json

# 出力先の省略、または -o - で標準出力。進捗・注意・エラーは標準エラー出力
python3 tools/broadcast-schedule/fetch_schedule.py --month 2026-11 > broadcasts-2026-11.json
```

## 取得対象と掲載範囲

- 取得元：[スカパー！公式番組検索](https://www.skyperfectv.co.jp/program/)。映画ジャンル（`R000`）を放送日時順に検索し、全ページから候補を取得する。候補には映画以外も含まれるため、出力前に詳細を判定する。
- 既定はスカパー！サービスのBS・110度CSチャンネル全局。映画専門局以外の局も対象にする。チャンネル一覧は公式サイトのマスター（`/api/v1/channels/121`）から毎回取得する。
- プレミアムサービス／光は対象外。同一局の別サービスでの放送を重複登録しない。NHK BS、BS日テレ、BS朝日、BS-TBS、BSテレ東、BSフジ、BS11、BS12等、取得元のマスターにない無料BS局は取得しない。**BS・CS全局を網羅するツールではない。**
- 掲載は**当日から約1か月先まで**。指定月と掲載期間の共通範囲を検索する。終了済みの放送や未公開の予定は復元できない。たとえば11月2日に11月を指定すると、11月1日等の終了済み放送は含まれない。
- 全期間を検索できない場合は `coverage.isPartial: true` と `coverage.warnings` に明記する。`queriedFrom` / `queriedTo` は両端を含む検索日で、実際の番組公開状況や件数を保証するものではない。当日も終了済み番組が検索から外れるため部分取得として扱う。
- 完全に掲載期間外の月は終了コード1で失敗する。掲載範囲内で該当映画が0件の場合は正常に空の `items` を出力する。
- 放送予定は変更されることがあるため、登録前に再取得・確認する。サイト構造や検索仕様の変更時は、パーサーの更新が必要になる。

## 映画のみの判定

- 詳細ページのジャンルに「映画」があることを必須にする。ドラマ・テレビアニメ・情報番組・舞台などの非映画ジャンルは除外する。
- 映画ジャンルに誤分類された番組にも対応する。話数、シーズン番号、全話数、番組説明の連続アニメ・紀行番組・映画紹介番組などの根拠から、連続番組や映画関連番組を除外する。
- 番号だけで一律に除外しない。「映画『リリイ・シュシュのすべて』 #1」等、映画の放送であることが明示されたものは残す。タイトルに「ドラマ」「刑事」が含まれるだけでは除外しない。
- ジャンル不明、「映画／その他」、詳細が404・410等で参照できず映画本編と確認できない候補も出力しない。通信障害やページ構造の変更はエラーにし、既存の出力を保持する。
- アニメ映画や短編も対象。上映時間の下限や、製作年の有無で映画を除外しない。
- 映画の判定は番組表のジャンル・タイトル・説明に基づく。作品のTMDBでの同定は後続ツールで行う。別ジャンルに分類された映画は検索対象から外れる場合がある。

## 出力形式

1放送1要素の `items` 配列。同じ映画の再放送や字幕・吹替の別放送はそれぞれ保持する。
同一放送種別・チャンネル番号・開始日時の重複を除き、開始日時順に並べる。
件数は作品数ではなく、再放送・別チャンネル放送を含む放送枠数。
次は形式を示す架空の例。

```json
{
  "schemaVersion": 1,
  "month": "2026-11",
  "timeZone": "Asia/Tokyo",
  "retrievedAt": "2026-11-02T12:00:00+09:00",
  "source": {
    "name": "スカパー！",
    "url": "https://www.skyperfectv.co.jp/program/search/"
  },
  "coverage": {
    "queriedFrom": "2026-11-02",
    "queriedTo": "2026-11-30",
    "isPartial": true,
    "channels": ["BS193", "CS240"],
    "warnings": ["指定月の全期間は取得できません。取得元に掲載されている期間の放送予定のみを出力します。"]
  },
  "filtering": {
    "candidateCount": 3,
    "movieBroadcastCount": 1,
    "excludedCount": 2,
    "excludedByReason": {"nonMovieGenre": 1, "episodicProgram": 1}
  },
  "items": [
    {
      "title": "映画A",
      "rawTitle": "[映]映画Ａ【日本語吹替版】",
      "productionYear": 2024,
      "sourceGenres": ["映画／邦画"],
      "band": "BS",
      "channelNumber": "193",
      "channelName": "WOWOWシネマ",
      "startsAt": "2026-11-30T23:00:00+09:00",
      "endsAt": "2026-12-01T01:00:00+09:00",
      "audio": "Dubbed",
      "isFree": null,
      "quality": null,
      "programUrl": "https://www.skyperfectv.co.jp/program/detail/?uid=c123",
      "sourceBroadcastId": "456"
    }
  ]
}
```

- `title`：ID照合用の候補名。NFKC正規化し、既知の番組記号・字幕／吹替版表記のみ除去する。特集名や作品名の揺れは残るため、TMDBの自動照合成功を保証しない。
- `rawTitle`：番組表の原文。照合失敗時の再検索・確認用。
- `sourceGenres`：判定に用いた詳細ページのジャンル。
- `filtering`：検索候補の放送枠数、映画として残した放送枠数、除外件数と理由。`nonMovieGenre`（非映画ジャンル）、`episodicProgram`（連続番組）、`relatedProgram`（関連・情報番組）、`unconfirmed`（映画未確認）、`unavailable`（詳細参照不可）。映画と確認できない候補の除外件数は警告にも記録する。
- `productionYear`：番組詳細の制作／製作欄に記載された4桁の製作年（整数）。記載なし・曖昧な表記・年が競合する場合は `null` とし、警告に件数を出す。タイトルに含まれる数字、放送年、あらすじの舞台年、著作権表記からは推測しない。製作年とTMDBの公開年がずれることもあるため、照合の補助情報として使う。
- `startsAt` / `endsAt`：日本時間のISO 8601形式。深夜の24時以降や年越しを実日付に変換する。**開始日時が指定月に属する放送**を採用し、終了日時が翌月になる放送も保持する。
- `audio`：明示的な字幕／吹替表記から `Subtitled` / `Dubbed` を設定。それ以外は `Unknown`。`[字]` は日本語の文字放送の場合もあるため、字幕版とは推測しない。
- `isFree`：無料アイコンがある場合のみ `true`。それ以外は未確認の `null`。`quality` も推測せず `null`。
- `programUrl` / `sourceBroadcastId`：元の番組への参照。作品IDではなく、TMDB IDとして利用しない。

## 後続ツールとの接続

このツールは映画名と放送予定の収集のみを行う。TMDB照合・MovieRegistry内映画IDの取得・アプリへの登録は行わない。

1. `title` / `rawTitle` と `productionYear` から別ツールでTMDB IDを解決する。年が `null` の場合は作品名だけで検索し、候補を確認する。
2. 各要素に `tmdbId` を追加し、管理画面のJSON一括登録用JSONに変換する。MovieRegistryの映画IDが分かっている場合は `movieId` も使える。

放送に関する項目名は既存の登録形式に揃えてある。
登録時は `items` に放送項目と `tmdbId` または `movieId` を指定し、**500件以下・1MB以下**に分割する。`tmdbId` は登録時にMovieRegistry内の映画と照合される。
ID未解決の要素や `coverage.isPartial` の扱いは後続ツール側で確認する。
既存の仕様は [docs/MovieBroadcasts.md](../../docs/MovieBroadcasts.md) を参照。

## 通信・エラー

リクエストは逐次実行し、既定の間隔は1秒、タイムアウトは30秒。
`--interval` / `--timeout` で変更できる（有限の正数）。
通信エラー・HTTP 429・一部のHTTP 5xxは最大3回まで再試行する。
ページ欠落、検索条件未反映、不明なチャンネル、日時の解釈失敗、取得中のページ数変更はエラーにする。

映画の判定と製作年は検索結果の取得後に、番組詳細ページへアクセスして確認する。
**初回は番組ごとに追加の通信が発生するため、検索結果だけを取得する場合より時間がかかる。**
同一URLは1回だけ取得し、確認できた映画判定・ジャンル・製作年は `tools/broadcast-schedule/.cache/program-details.json` に保存する。
同名映画の年を混同しないよう、タイトルではなく番組URLをキーにする。
再実行時は確認済みの判定と年を再利用し、不明だった年・映画未確認の候補は再取得する。映画ではないと判定済みの番組は再実行でも除外する。
途中で失敗・中断した場合も、確認できた詳細情報は保存して次回の通信を減らす。
キャッシュは `--detail-cache PATH` で変更でき、`--detail-cache -` で無効にする。従来の `--year-cache` も同じ指定として使える。
製作年だけを持つ旧キャッシュ（schemaVersion 1）は、映画の根拠として利用せず、詳細を再取得して新形式（schemaVersion 2）に置き換える。
情報を更新したい場合はキャッシュを削除する。
`--skip-production-year` では製作年をすべて `null` にする。**この指定でも映画の判定に必要な詳細取得は行う。**

`--output` 指定時は全ページの取得・検証が成功した後にファイルを置き換える。
失敗時は既存ファイルを保持する。出力先の親フォルダは事前に作成する。
シェルの `>` によるリダイレクトではシェル側で先に出力ファイルが切り詰められるため、既存JSONの保持が必要な場合は `--output` を使う。
終了コードは成功0、取得／出力失敗1、引数エラー2、中断130。

## テスト

```sh
python3 -m unittest discover -s tools/broadcast-schedule -p 'test_*.py' -v
```

テストは外部通信を行わない。実際の取得確認は上記のCLIを実行する。
