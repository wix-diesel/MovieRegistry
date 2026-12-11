# MovieRegister CLIツール仕様書

## 目次
1. [概要](#概要)
2. [機能](#機能)
3. [使用方法](#使用方法)
4. [設定](#設定)
5. [ワークフロー](#ワークフロー)
6. [外部連携](#外部連携)
7. [エラーハンドリング](#エラーハンドリング)

## 概要

MovieRegisterは、TMDB（The Movie Database）から映画情報を取得し、CatalogServce.API に自動登録するコマンドラインツールです。映画のメタデータ、キャスト、クルー、画像などを一括で取得・登録できます。

### 主な特徴
- **コマンドラインインターフェース**: シンプルなCLI操作
- **TMDB API連携**: 詳細な映画情報の取得
- **カタログAPI連携**: 自動登録機能
- **バッチ処理**: キャスト・クルー情報の並列取得
- **柔軟な設定**: appsettings.jsonと環境変数対応
- **Graceful Shutdown**: Ctrl+Cでの安全な終了

### 技術スタック
- **.NET 10.0**: コンソールアプリケーション
- **Microsoft.Extensions.Hosting**: 依存性注入と設定管理
- **HttpClient**: HTTP通信
- **System.Text.Json**: JSON処理

## 機能

### 1. TMDB映画情報の取得
- 映画の詳細情報（タイトル、概要、公開日など）
- キャスト情報（最大40人まで設定可能）
- クルー情報（監督、プロデューサー、脚本家、撮影監督、編集者）
- 画像情報（ポスター、バックドロップ、プロフィール画像）
- 外部ID（TMDB ID、IMDb ID）

### 2. カタログAPIへの自動登録
- 国情報の作成・取得
- ジャンル情報の作成・取得
- シリーズ情報の作成・取得
- 人物情報の登録
- 映画情報の登録（すべてのメタデータを含む）

### 3. データ変換と最適化
- TMDB形式からMovieCollector形式への変換
- キャスト・クルーの並列取得による高速化
- 画像URLの収集と整理
- クレジット情報の役割別分類

## 使用方法

### 基本的な使用方法

```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --provider tmdb --id <TMDB_MOVIE_ID>
```

### コマンドライン引数

| 引数 | 説明 | 必須 | デフォルト |
|------|------|------|------------|
| `--provider` | 外部データプロバイダー（現在はtmdbのみ対応） | No | tmdb |
| `--id` | 取得する映画のTMDB ID | Yes（単一登録時） | - |
| `--csv` | CSV ファイルパス（CSV 一括登録時） | Yes（CSV 一括登録時） | - |

### 使用例

#### 1. TMDB IDを指定して映画を登録

```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --provider tmdb --id 550
```
※ ID 550は「Fight Club」のTMDB ID

#### 2. プロバイダーを省略（デフォルトでtmdb）

```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --id 278
```
※ ID 278は「The Shawshank Redemption」のTMDB ID

#### 3. CSV ファイルから一括登録

```bash
dotnet run --project src/ImportService/MovieRegister.CLI -- --csv /path/to/movies.csv
```

#### 旧 CLI の JSON 形式

以下は旧 CLI の入力形式です。現在のインポート API については [映画一括登録](MovieBatchRegistration.md) を参照してください。

**JSON フォーマット例:**
```json
[
  {
    "originalTitle": "Fight Club",
    "title": "ファイト・クラブ",
    "overview": "An insomniac office worker...",
    "releasedDate": "1999-10-15",
    "countries": ["US"],
    "languages": ["en"],
    "genres": ["Drama", "Thriller"],
    "tags": ["psychological", "dark"],
    "productionCompanies": ["Fox 2000 Pictures"],
    "series": [],
    "credits": {
      "cast": [
        {
          "person": { "name": "Brad Pitt", "englishName": "Brad Pitt" },
          "characterName": "Tyler Durden"
        }
      ],
      "crew": [
        {
          "person": { "name": "David Fincher", "englishName": "David Fincher" },
          "job": "Director"
        }
      ]
    },
    "images": [
      { "path": "https://image.tmdb.org/t/p/original/poster.jpg", "description": "Poster" }
    ],
    "externalIds": [
      { "provider": "Tmdb", "externalId": "550" }
    ]
  }
]
```



成功時の出力例：
```
Registering movie from TMDB (ID: 550)...
Fetching movie details from TMDB...
Fetching person details (40 people)...
Ensuring countries...
Ensuring genres...
Ensuring series...
Registering persons...
Creating movie in MovieCollector...
Successfully registered movie: Fight Club (ID: 1)
```

エラー時の出力例：
```
Error: Movie ID is required
Usage: --provider <provider> --id <movie_id>
```

### 終了コード

| コード | 説明 |
|--------|------|
| 0 | 正常終了 |
| 1 | 引数エラー（IDが指定されていない） |
| その他 | 実行時エラー |

## 設定

### appsettings.json

```json
{
  "MovieRegisterApi": {
    "BaseUrl": "https://localhost:7224/"
  },
  "ImageRegistration": {
    "Mode": "ExternalUrl"
  },
  "Tmdb": {
    "BaseUrl": "https://api.themoviedb.org/3/",
    "ApiKey": "",
    "Language": "ja-JP",
    "ImageBaseUrl": "https://image.tmdb.org/t/p/original",
    "MaxPeople": 40
  }
}
```

### 設定項目詳細

#### MovieRegisterApi セクション

| 項目 | 説明 | デフォルト値 |
|------|------|--------------|
| `BaseUrl` | カタログAPIのベースURL | https://localhost:7224/ |

#### ImageRegistration セクション

| 項目 | 説明 | デフォルト値 |
|------|------|--------------|
| `Mode` | 画像の登録モード。`ExternalUrl`（外部URLをそのまま登録）または `Upload`（画像をダウンロードしてMovieCollectorにファイルとしてアップロード） | ExternalUrl |

- **ExternalUrl**: TMDB等の画像URLをそのままカタログAPIに渡して登録します。ストレージを消費しませんが、外部サービスのURLに依存します。
- **Upload**: 画像URLからファイルをダウンロードし、カタログAPIの画像アップロードAPI（`POST api/v1/movies/{id}/images`、`POST api/v1/persons/{id}/images`）でストレージに保存します。個々の画像のアップロードに失敗した場合、その画像はスキップされ登録処理は継続します。

#### Tmdb セクション

| 項目 | 説明 | デフォルト値 |
|------|------|--------------|
| `BaseUrl` | TMDB APIのベースURL | https://api.themoviedb.org/3/ |
| `ApiKey` | TMDB API Key（必須） | - |
| `Language` | 取得する言語（ISO 639-1コード） | ja-JP |
| `ImageBaseUrl` | 画像のベースURL | https://image.tmdb.org/t/p/original |
| `MaxPeople` | 取得する最大キャスト数 | 40 |

### 環境変数

環境変数で設定を上書きできます：

```bash
# TMDB API Key
export MOVIEREGISTER_Tmdb__ApiKey="your_tmdb_api_key"

# カタログAPI URL
export MOVIEREGISTER_MovieRegisterApi__BaseUrl="https://api.example.com/"

# 言語設定
export MOVIEREGISTER_Tmdb__Language="en-US"

# 最大キャスト数
export MOVIEREGISTER_Tmdb__MaxPeople="50"

# 画像登録モード（ExternalUrl または Upload）
export MOVIEREGISTER_ImageRegistration__Mode="Upload"
```

Windows PowerShellの場合：
```powershell
$env:MOVIEREGISTER_Tmdb__ApiKey="your_tmdb_api_key"
```

### TMDB API Keyの取得方法

1. [TMDB](https://www.themoviedb.org/)にアカウント登録
2. アカウント設定から「API」セクションへ移動
3. 「Request an API Key」を選択
4. 必要事項を入力してAPI Keyを取得
5. `appsettings.json`の`Tmdb:ApiKey`に設定

## ワークフロー

### 全体フロー

```
┌────────────────────┐
│  CLI起動           │
│  --provider tmdb   │
│  --id 550          │
└─────────┬──────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 1. TMDB API                     │
│    映画詳細取得                  │
│    (credits, images含む)        │
└─────────┬───────────────────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 2. キャスト・クルー選択          │
│    - 最大40人のキャスト          │
│    - 監督、プロデューサー等      │
└─────────┬───────────────────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 3. TMDB API                     │
│    人物詳細取得（並列）          │
│    - 画像、外部ID               │
└─────────┬───────────────────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 4. Catalog API                  │
│    国情報の確認・作成            │
└─────────┬───────────────────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 5. Catalog API                  │
│    ジャンル情報の確認・作成      │
└─────────┬───────────────────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 6. Catalog API                  │
│    シリーズ情報の確認・作成      │
└─────────┬───────────────────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 7. Catalog API                  │
│    人物情報の登録                │
│    (キャスト・クルー全員)        │
└─────────┬───────────────────────┘
          │
          ▼
┌─────────────────────────────────┐
│ 8. Catalog API                  │
│    映画情報の登録                │
│    (全メタデータ含む)            │
└─────────┬───────────────────────┘
          │
          ▼
┌────────────────────┐
│  完了              │
│  映画ID返却        │
└────────────────────┘
```

### 詳細処理フロー

#### ステップ1: TMDB映画情報取得

**APIエンドポイント:**
```
GET /3/movie/{movie_id}?append_to_response=credits,images,external_ids
```

**取得データ:**
- `title`: 原題
- `original_title`: オリジナル言語のタイトル
- `overview`: 概要
- `release_date`: 公開日
- `production_countries`: 製作国
- `genres`: ジャンル
- `belongs_to_collection`: シリーズ情報
- `credits.cast`: キャスト情報
- `credits.crew`: クルー情報
- `images.posters`: ポスター画像
- `images.backdrops`: バックドロップ画像
- `external_ids`: 外部ID（IMDb等）

#### ステップ2: キャスト・クルー選択

**キャスト選択:**
- `MaxPeople`設定に基づいて上位N人を選択
- デフォルト: 40人

**クルー選択（役割別）:**
- **Directors**: `job == "Director"`
- **Producers**: `job == "Producer"`
- **Writers**: `department == "Writing"`
- **Cinematographers**: `job == "Director of Photography"`
- **Editors**: `department == "Editing"`

#### ステップ3: 人物詳細取得（並列処理）

**APIエンドポイント:**
```
GET /3/person/{person_id}?append_to_response=images,external_ids
```

**並列処理:**
```csharp
var personDetailTasks = selectedPeople.Select(async person =>
{
    return await _tmdbApiClient.GetPersonDetailsAsync(person.Id);
});

var personDetails = await Task.WhenAll(personDetailTasks);
```

**取得データ:**
- 人物の詳細情報
- プロフィール画像（最大5枚）
- 外部ID（IMDb等）

#### ステップ4-6: 国・ジャンル・シリーズ処理

**国の処理:**
```
For each production_country:
  1. GET /api/v1/countries/iso/{isoCode}
  2. 存在しない場合:
     POST /api/v1/countries (IsoCode, Name)
  3. IDを収集
```

**ジャンルの処理:**
```
For each genre:
  1. GET /api/genres/search (全ジャンル取得)
  2. 名前で検索
  3. 存在しない場合:
     POST /api/genres (Name)
  4. IDを収集
```

**シリーズの処理:**
```
If belongs_to_collection exists:
  1. GET /api/v1/series (全シリーズ取得)
  2. 名前で検索
  3. 存在しない場合:
     POST /api/v1/series (Name, PosterPath)
  4. IDを収集
```

#### ステップ7: 人物登録

**処理:**
```
For each person (cast + crew):
  POST /api/v1/persons
  {
    "originalName": "Tom Hanks",
    "translatedName": "トム・ハンクス",
    "imageIds": [...],
    "mainImageId": "...",
    "externalIds": [
      {
        "serviceName": "TMDB",
        "externalId": "31"
      },
      {
        "serviceName": "IMDb",
        "externalId": "nm0000158"
      }
    ]
  }
```

**返却:**
- 登録された人物のID
- IDを役割別（キャスト、監督など）にマッピング

#### ステップ8: 映画登録

**MovieCreateDto構築:**
```json
{
  "originalTitle": "Fight Club",
  "title": "ファイト・クラブ",
  "releasedDate": "1999-10-15T00:00:00Z",
  "overview": "An insomniac office worker...",
  "genreIds": [18, 53],
  "countryIds": [1, 2],
  "seriesIds": [],
  "tagIds": [],
  "imageIds": ["guid1", "guid2", ...],
  "mainImageId": "guid1",
  "credits": [
    {
      "personId": 1,
      "roles": ["Director"]
    },
    {
      "personId": 2,
      "roles": ["Cast"],
      "characterName": "Tyler Durden"
    }
  ],
  "externalIds": [
    {
      "serviceName": "TMDB",
      "externalId": "550"
    },
    {
      "serviceName": "IMDb",
      "externalId": "tt0137523"
    }
  ]
}
```

**APIエンドポイント:**
```
POST /api/v1/movies
```

## 外部連携

### TMDB API連携

#### 認証
すべてのリクエストにAPI Keyをクエリパラメータとして付与：
```
?api_key={ApiKey}
```

#### レート制限
TMDB APIにはレート制限があります：
- 40リクエスト/10秒
- 並列取得時は自動的に制限内に収まるよう設計

#### 言語設定
`Language`設定（例: "ja-JP"）により、ローカライズされたデータを取得：
- 邦題
- 日本語の概要
- 日本語の画像（存在する場合）

### カタログAPI連携

#### 認証
現在は認証なし。本番環境では適切な認証機構が必要。

#### エンドポイント使用順序
1. `GET /api/v1/countries` - 国情報（確認・作成）
2. `GET /api/genres/search` - ジャンル情報（確認）、`POST /api/genres` - ジャンル作成
3. `GET /api/v1/series` - シリーズ情報（確認）、`POST /api/v1/series` - シリーズ作成
4. `POST /api/v1/persons` - 人物情報（複数回登録）
5. `POST /api/v1/movies` - 映画情報（最後に1回登録）

## エラーハンドリング

### 一般的なエラー

#### 1. 引数エラー
```
Error: Movie ID is required
Usage: --provider <provider> --id <movie_id>
```
**原因:** `--id`引数が指定されていない
**対処:** 正しい引数を指定して再実行

#### 2. TMDB APIエラー
```
HTTP request failed: 401 Unauthorized
```
**原因:** API Keyが無効または設定されていない
**対処:** 正しいAPI Keyを`appsettings.json`または環境変数に設定

#### 3. カタログAPIエラー
```
HTTP request failed: 400 Bad Request
```
**原因:** 送信データが不正、またはAPIが起動していない
**対処:** 
- カタログAPIが起動しているか確認
- `MovieRegisterApi:BaseUrl`が正しいか確認

#### 4. ネットワークエラー
```
HTTP request failed: No connection could be made
```
**原因:** ネットワーク接続の問題
**対処:** インターネット接続を確認

### Graceful Shutdown

Ctrl+Cでの終了時：
```csharp
Console.CancelKeyPress += (sender, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};
```

- 実行中の処理を適切に終了
- リソースのクリーンアップ
- エラーコード0で終了

## パフォーマンス考慮事項

### 並列処理

**人物詳細取得の並列化:**
- 40人のキャストを1人ずつ取得すると40回のAPI呼び出し
- 並列処理により、大幅に高速化
```csharp
var tasks = people.Select(p => GetPersonDetailsAsync(p.Id));
await Task.WhenAll(tasks);
```

### API呼び出し回数

**1つの映画登録あたりの典型的な呼び出し数:**
- TMDB API: 1（映画詳細） + N（人物詳細、Nはキャスト・クルー数）
- カタログAPI:
  - 国: M回（製作国数、最大2回/国）
  - ジャンル: 1 + L回（ジャンル数、最大2回/ジャンル）
  - シリーズ: 最大2回
  - 人物: N回
  - 映画: 1回

**合計:** 約60-100回のAPI呼び出し（映画1本あたり）

## セキュリティ考慮事項

### API Key管理

**推奨:**
1. `appsettings.json`にAPI Keyを直接記述しない
2. 環境変数を使用
3. 秘密管理サービス（Azure Key Vault等）の利用

**例（環境変数使用）:**
```bash
export MOVIEREGISTER_Tmdb__ApiKey="your_secret_key"
dotnet run -- --id 550
```

### HTTPS通信

すべてのAPI通信はHTTPS経由で実行されます：
- TMDB API: https://api.themoviedb.org/3/
- カタログAPI: https://localhost:7224/（開発環境）

## トラブルシューティング

### よくある問題

#### Q: "Movie ID is required"エラーが出る
**A:** `--id`引数を指定してください。
```bash
dotnet run -- --id 550
```

#### Q: TMDB APIから401エラーが返る
**A:** API Keyが正しく設定されているか確認してください。
```bash
# 環境変数で設定
export MOVIEREGISTER_Tmdb__ApiKey="your_api_key"

# または appsettings.json を編集
{
  "Tmdb": {
    "ApiKey": "your_api_key"
  }
}
```

#### Q: カタログAPIに接続できない
**A:** 
1. カタログAPIが起動しているか確認
2. `MovieRegisterApi:BaseUrl`が正しいか確認
3. ファイアウォールの設定を確認

#### Q: 日本語の情報が取得できない
**A:** `Tmdb:Language`を"ja-JP"に設定してください。
```json
{
  "Tmdb": {
    "Language": "ja-JP"
  }
}
```

## 将来の拡張可能性

1. **複数プロバイダー対応**: IMDb、他の映画データベース
2. **バッチ登録**: 複数映画の一括登録
3. **更新機能**: 既存映画情報の更新
4. **カスタムマッピング**: データ変換ルールのカスタマイズ
5. **ロギング強化**: 詳細なログ出力とログレベル制御
6. **リトライ機能**: API呼び出し失敗時の自動リトライ
7. **進捗表示**: 登録進捗のリアルタイム表示
8. **ドライラン**: 実際に登録せずに処理を確認
