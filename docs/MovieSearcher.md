# MovieSearcher CLIツール仕様書

## 目次
1. [概要](#概要)
2. [機能](#機能)
3. [使用方法](#使用方法)
4. [CSV出力形式](#csv出力形式)
5. [設定](#設定)
6. [設計](#設計)
7. [エラーハンドリング](#エラーハンドリング)

## 概要

MovieSearcherは、映画タイトルをもとに外部プロバイダー（現在はTMDB）を検索し、一意に特定できた映画の外部IDをCSV形式で出力するコマンドラインツールです。

### 主な特徴

- **コマンドラインインターフェース**: シンプルなCLI操作
- **TMDB API連携**: タイトルによる映画検索
- **CSV出力**: UTF-8形式での標準出力またはファイル出力（`--output` オプション）
- **一意性検証**: ヒット件数が1件の場合、またはタイトル完全一致（空白除去後）が1件の場合にIDを確定値として扱う
- **テキストファイル入力**: UTF-8テキストファイルから複数タイトルを一括処理
- **フォルダ一括処理**: 入力フォルダを指定すると、フォルダ内の全テキストファイルを処理して出力フォルダにCSVとして書き出す
- **Strategyパターン**: プロバイダーと出力形式を将来簡単に切り替え可能
- **Graceful Shutdown**: Ctrl+Cでの安全な終了

### 技術スタック

- **.NET 10.0**: コンソールアプリケーション
- **Microsoft.Extensions.Hosting**: 依存性注入と設定管理
- **HttpClient**: HTTP通信
- **CsvHelper**: CSV出力

## 機能

### 映画検索

- 指定したタイトルを外部プロバイダーの検索APIに送信する
- ヒット件数が **1件のみ** の場合、その外部IDを確定値として採用する
- ヒット件数が **複数件** の場合、検索したタイトルと結果のタイトルから **空白（半角・全角）を除去** して比較し、完全一致する作品が **1件のみ** であれば、その外部IDを確定値として採用する
- **0件** または上記条件を満たさない場合は判断不能とし、IDを空白にする

### CSV出力

- 標準出力にUTF-8（BOMなし）のCSVを書き出す
- ヘッダ行と結果N行を出力する（複数タイトル処理時はヘッダは1行のみ）

## 使用方法

### 基本的な使用方法

```bash
# 映画タイトルを直接指定する場合
dotnet run --project tools/MovieSearcher -- --provider tmdb --title <映画タイトル>

# テキストファイルからタイトルを読み込む場合
dotnet run --project tools/MovieSearcher -- --provider tmdb --input-file <ファイルパス>

# CSVをファイルに出力する場合（--title または --input-file と組み合わせ可）
dotnet run --project tools/MovieSearcher -- --provider tmdb --title <映画タイトル> --output <出力ファイルパス>

# フォルダ内の全テキストファイルを一括処理する場合
dotnet run --project tools/MovieSearcher -- --provider tmdb --input-dir <入力フォルダパス> --output-dir <出力フォルダパス>
```

### コマンドライン引数

| 引数 | 説明 | 必須 | デフォルト |
|------|------|------|------------|
| `--provider` | 外部データプロバイダー（現在は `tmdb` のみ対応） | No | tmdb |
| `--title` | 検索する映画タイトル | `--title` か `--input-file` か `--input-dir` のどれか一方のみ必須 | - |
| `--input-file` | 映画タイトルを1行ずつ記載したUTF-8テキストファイルのパス | `--title` か `--input-file` か `--input-dir` のどれか一方のみ必須 | - |
| `--output` | CSV出力先ファイルパス | No | - （標準出力へ出力） |
| `--input-dir` | テキストファイルが格納された入力フォルダのパス | `--title` か `--input-file` か `--input-dir` のどれか一方のみ必須 | - |
| `--output-dir` | CSV出力先フォルダのパス | `--input-dir` 指定時は必須 | - |

> **備考**: `--title`、`--input-file`、`--input-dir` は同時に指定できません。`--input-file` を指定した場合、ファイルの各行が1タイトルとして処理されます。空行・空白のみの行はスキップされます。`--output` を省略した場合は標準出力へ出力されます。`--input-dir` を使用する場合は `--output-dir` の指定が必須で、`--output` と組み合わせることはできません。

### 使用例

#### 1件のみヒットした場合（ID取得成功）

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --title "ファイト・クラブ"
```

出力例:
```
タイトル,TMDB ID
ファイト・クラブ,550
```

#### 複数件ヒット・タイトル完全一致1件の場合（ID取得成功）

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --title "スパイダーマン"
```

出力例（「スパイダーマン」「スパイダーマン2」「スパイダーマン3」がヒットし、タイトル完全一致が1件の場合）:
```
タイトル,TMDB ID
スパイダーマン,557
```

#### 複数件ヒット・タイトル完全一致なしの場合（ID取得失敗）

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --title "スパイダー"
```

出力例（「スパイダー」と完全一致する作品がなく、部分一致のみの場合）:
```
タイトル,TMDB ID
スパイダー,
```

#### 0件ヒットした場合（ID取得失敗）

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --title "存在しない映画タイトル12345"
```

出力例:
```
タイトル,TMDB ID
存在しない映画タイトル12345,
```

#### テキストファイルから複数タイトルを一括処理する場合

テキストファイル（UTF-8）の例（`titles.txt`）:
```
ファイト・クラブ
スパイダーマン
存在しない映画タイトル12345
```

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --input-file titles.txt
```

出力例:
```
タイトル,TMDB ID
ファイト・クラブ,550
スパイダーマン,557
存在しない映画タイトル12345,
```

#### CSVをファイルに出力する場合

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --title "ファイト・クラブ" --output output.csv
```

`output.csv` に以下の内容が書き込まれます:
```
タイトル,TMDB ID
ファイト・クラブ,550
```

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --input-file titles.txt --output output.csv
```

#### フォルダを指定して一括処理する場合

入力フォルダ（`input/`）に以下のテキストファイルが存在する場合:

`input/movies.txt`:
```
ファイト・クラブ
スパイダーマン
```

`input/anime.txt`:
```
となりのトトロ
```

```bash
dotnet run --project tools/MovieSearcher -- --provider tmdb --input-dir input/ --output-dir output/
```

`output/movies.csv` に以下の内容が書き込まれます:
```
タイトル,TMDB ID
ファイト・クラブ,550
スパイダーマン,557
```

`output/anime.csv` に以下の内容が書き込まれます:
```
タイトル,TMDB ID
となりのトトロ,8392
```

> **備考**: 出力ファイル名は入力ファイル名と同じ名前（拡張子を `.csv` に変えたもの）になります。入力フォルダ内の `.txt` ファイルのみ処理対象となります。

### 終了コード

| コード | 説明 |
|--------|------|
| 0 | 正常終了（ID取得成功・失敗を問わず） |
| 1 | 引数エラー（`--title`、`--input-file`、`--input-dir` のいずれも指定されていない、または不正な組み合わせ） |
| 1 | ファイルエラー（`--input-file` で指定したファイルが読み込めない、または空） |
| 1 | フォルダエラー（`--input-dir` で指定したフォルダが読み込めない、またはフォルダ内の個別ファイル処理でエラーが発生した） |
| 1 | 出力エラー（`--output` または `--output-dir` で指定した先に書き込めない） |
| 1 | 実行時エラー（APIエラーなど） |

## CSV出力形式

### フォーマット

- **文字コード**: UTF-8（BOMなし）
- **改行コード**: CRLF（`\r\n`）
- **区切り文字**: カンマ（`,`）
- **ヘッダ行**: あり

### 列定義

| 列名 | 内容 |
|------|------|
| `タイトル` | コマンドラインで指定した映画タイトルをそのまま出力 |
| `TMDB ID` | 検索で一意に特定できた場合の TMDB ID。特定できなかった場合は空白 |

> **備考**: 「TMDB ID」列名はプロバイダー固有であり、`TmdbMovieSearchStrategy.ExternalIdColumnName` プロパティで定義されています。

## 設定

### appsettings.json

```json
{
  "Tmdb": {
    "BaseUrl": "https://api.themoviedb.org/3/",
    "ApiKey": "",
    "Language": "ja-JP"
  }
}
```

### 設定項目詳細

#### Tmdb セクション

| 項目 | 説明 | デフォルト値 |
|------|------|--------------|
| `BaseUrl` | TMDB APIのベースURL | https://api.themoviedb.org/3/ |
| `ApiKey` | TMDB API Key（必須） | - |
| `Language` | 検索言語（ISO 639-1コード） | ja-JP |

### 環境変数

環境変数でappsettings.jsonの設定を上書きできます（プレフィックス: `MOVIESEARCHER_`）:

```bash
# TMDB API Key
export MOVIESEARCHER_Tmdb__ApiKey="your_tmdb_api_key"

# 言語設定
export MOVIESEARCHER_Tmdb__Language="en-US"
```

Windows PowerShellの場合：
```powershell
$env:MOVIESEARCHER_Tmdb__ApiKey="your_tmdb_api_key"
```

### TMDB API Keyの取得方法

1. [TMDB](https://www.themoviedb.org/)にアカウント登録
2. アカウント設定から「API」セクションへ移動
3. 「Request an API Key」を選択
4. 必要事項を入力してAPI Keyを取得
5. `appsettings.json`の`Tmdb:ApiKey`に設定（または環境変数を使用）

## 設計

### アーキテクチャ

MovieSearcherはStrategyパターンを採用し、プロバイダーと出力形式をそれぞれ独立した戦略として定義しています。

```
MovieSearcherApplication
├── IMovieSearchStrategy（検索戦略）
│   └── TmdbMovieSearchStrategy（TMDB実装）
│         └── ITmdbSearchApiClient
│               └── TmdbSearchApiClient
└── IMovieOutputStrategy（出力戦略）
    └── CsvConsoleOutputStrategy（CSV標準出力実装）
```

### 主要クラス

| クラス / インターフェース | 役割 |
|--------------------------|------|
| `IMovieSearchStrategy` | 映画検索の抽象化。`ExternalIdColumnName`（列名）と`SearchUniqueIdAsync`（検索）を定義 |
| `TmdbMovieSearchStrategy` | TMDBを使った検索実装 |
| `IMovieOutputStrategy` | 結果出力の抽象化 |
| `CsvConsoleOutputStrategy` | CSV形式で標準出力へ書き出す実装 |
| `TmdbSearchApiClient` | TMDB `/search/movie` エンドポイントのHTTPクライアント |
| `TmdbUriHelper` | TMDB APIリクエストURIを構築するヘルパークラス |
| `MovieSearcherApplication` | CLIエントリーポイント。引数解析・検索・出力を調整 |

### TMDB 検索 API

**エンドポイント:**
```
GET /3/search/movie?query={title}&language={language}&api_key={apiKey}
```

**レスポンス（抜粋）:**
```json
{
  "total_results": 1,
  "results": [
    {
      "id": 550,
      "title": "ファイト・クラブ",
      "original_title": "Fight Club"
    }
  ]
}
```

`total_results` が `1` の場合は `results[0].id` を採用します。`total_results` が複数の場合は、検索クエリと各結果のタイトルから空白（半角・全角）を除去して比較し、完全一致が1件のみの場合にそのIDを採用します。

### 将来の拡張方法

#### 新しい検索プロバイダーの追加

1. `IMovieSearchStrategy` を実装したクラスを作成する
2. `ExternalIdColumnName` に列名を返すプロパティを実装する
3. `SearchUniqueIdAsync` に検索ロジックを実装する
4. `Program.cs` のDI登録を変更する

```csharp
// 例: IMDbプロバイダーの追加
public sealed class ImdbMovieSearchStrategy : IMovieSearchStrategy
{
    public string ExternalIdColumnName => "IMDb ID";

    public async Task<string?> SearchUniqueIdAsync(string title, CancellationToken cancellationToken)
    {
        // IMDb検索ロジック
    }
}
```

#### 新しい出力形式の追加

1. `IMovieOutputStrategy` を実装したクラスを作成する
2. `Program.cs` のDI登録を変更する

```csharp
// 例: JSONファイル出力の追加
public sealed class JsonFileOutputStrategy : IMovieOutputStrategy
{
    public void WriteResult(string title, string? externalId, string externalIdColumnName)
    {
        // JSON出力ロジック
    }
}
```

## エラーハンドリング

### 引数エラー

`--title`、`--input-file`、`--input-dir` のいずれも指定されていない場合、または不正な組み合わせの場合:
```
使用方法:
  dotnet run --project tools/MovieSearcher -- --provider tmdb --title <映画タイトル> [--output <出力ファイルパス>]
  dotnet run --project tools/MovieSearcher -- --provider tmdb --input-file <ファイルパス> [--output <出力ファイルパス>]
  dotnet run --project tools/MovieSearcher -- --provider tmdb --input-dir <入力フォルダパス> --output-dir <出力フォルダパス>
```
終了コード: `1`

### ファイルエラー

`--input-file` で指定したファイルが存在しない・読み込めない場合:
- エラーログを出力
- 終了コード `1` で終了

`--input-file` で指定したファイルに有効なタイトルが1行も存在しない（空ファイル・空白行のみ）場合:
- 情報ログを出力
- 終了コード `1` で終了

`--output` で指定したファイルに書き込めない場合（ディレクトリが存在しない・書き込み権限がないなど）:
- エラーログを出力
- 終了コード `1` で終了

### フォルダエラー

`--input-dir` で指定したフォルダが存在しない・読み込めない場合:
- エラーログを出力
- 終了コード `1` で終了

`--input-dir` で指定したフォルダに `.txt` ファイルが存在しない場合:
- 情報ログを出力
- 終了コード `0` で終了

`--input-dir` の処理中に一部のファイルでエラーが発生した場合:
- エラーが発生したファイルのエラーログを出力
- 残りのファイルは引き続き処理する
- 終了コード `1` で終了

### APIエラー

TMDB API呼び出しに失敗した場合（ネットワークエラー、認証エラーなど）:
- エラーログを出力
- 終了コード `1` で終了
- CSVは出力されない

### Graceful Shutdown

Ctrl+Cでの終了時:
- 実行中の処理を安全に終了
- リソースをクリーンアップ
