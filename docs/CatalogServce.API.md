# CatalogServce.API サービス仕様書

## 目次
1. [概要](#概要)
2. [アーキテクチャ](#アーキテクチャ)
3. [API仕様](#api仕様)
4. [データモデル](#データモデル)
5. [外部連携](#外部連携)
6. [エラーハンドリング](#エラーハンドリング)

## 概要

CatalogServce.API は、映画・人物の共有カタログと、ユーザーごとの所有情報・ウィッシュリスト・評価を管理します。ジャンル、タグ、シリーズ、国、放送予定の管理と、外部の評価スコア・配信情報の同期も担当します。

### 主な機能
- 映画情報のCRUD操作（作成、取得、更新、削除）
- 人物情報の管理（監督、俳優、プロデューサーなど）
- ジャンル、タグ、シリーズ、国の管理
- ページネーション対応の一覧取得
- TMDB APIとの連携
- 外部サービスIDの管理

### 技術スタック
- **フレームワーク**: ASP.NET Core 11.0
- **ORM**: Entity Framework Core
- **データベース**: SQL Server
- **API ドキュメント**: Swagger/OpenAPI (NSwag)
- **エラーハンドリング**: DotNext.Result パターン

## アーキテクチャ

### レイヤー構成

```
┌──────────────────────────────────────────┐
│         Controllers Layer                │
│  (Movies, Persons, Genres, Tags, etc.)   │
└──────────────┬───────────────────────────┘
               │
┌──────────────▼───────────────────────────┐
│          Services Layer                  │
│  (MovieService, PersonsService, etc.)    │
└──────────────┬───────────────────────────┘
               │
┌──────────────▼───────────────────────────┐
│        Repository Layer                  │
│  (IMovieRepository, IPersonsRepository)  │
└──────────────┬───────────────────────────┘
               │
┌──────────────▼───────────────────────────┐
│       Database (SQL Server)              │
│  (Movies, Persons, Genres, Tags, etc.)   │
└──────────────────────────────────────────┘
```

### コンポーネント説明

#### Controllers
- **MoviesController**: 映画に関するHTTP APIエンドポイントを提供
- **PersonsController**: 人物管理のHTTP APIエンドポイントを提供
- **GenresController**: ジャンル管理のHTTP APIエンドポイントを提供
- **TagsController**: タグ管理のHTTP APIエンドポイントを提供
- **SeriesController**: シリーズ管理のHTTP APIエンドポイントを提供
- **CountriesController**: 国管理のHTTP APIエンドポイントを提供

#### Services
- **MovieService**: 映画操作のビジネスロジックを実装
- **PersonsService**: 人物操作のビジネスロジックを実装
- **GenreService**: ジャンル操作のビジネスロジックを実装
- **TagService**: タグのCRUD操作を提供
- **SeriesService**: シリーズ操作のビジネスロジックを実装
- **CountryService**: 国操作のビジネスロジックを実装

#### Repository
- データベースアクセスの抽象化層
- Entity Frameworkを使用したCRUD操作
- リレーションデータのイーガーロード

## API仕様

### ベースURL
- Development: `https://localhost:7224`
- Docker: `http://localhost:8080`
- API Prefix: `/api/v1`

### 映画API

#### 1. 映画一覧・検索の取得
```http
GET /api/v1/movies/search?skip={skip}&take={take}&sortBy={sortBy}&sortOrder={sortOrder}&genreId={genreId}&seriesId={seriesId}&query={query}
```

**クエリパラメータ:**
- `query` (string, optional): タイトル（原題または邦題）の検索文字列。省略時は全件取得。
- `skip` (int, optional): スキップする件数（デフォルト: 0）
- `take` (int, optional): 取得する件数（デフォルト: 50）
- `sortBy` (string, optional): ソート基準フィールド（`id` / `createdAt` / `title` / `releasedDate`）。`query` の有無にかかわらず使用できます。
- `sortOrder` (string, optional): ソート順序（`asc` または `desc`）。`query` の有無にかかわらず使用できます。
- `genreId` (int, optional): ジャンルIDでフィルタリング。`query` が省略された場合に使用されます。
- `seriesId` (int, optional): シリーズIDでフィルタリング。`query` が省略された場合に使用されます。

**レスポンス:** 200 OK
```json
[
  {
    "id": 1,
    "originalTitle": "The Shawshank Redemption",
    "title": "ショーシャンクの空に",
    "mainImageUrl": "https://example.com/poster.jpg",
    "tmdbReviewScore": 8.7,
    "countries": [
      {
        "id": 1,
        "isoCode": "US",
        "name": "United States"
      }
    ],
    "genres": [
      {
        "id": 1,
        "name": "Drama"
      }
    ]
  }
]
```

**レビュースコアのフィールド:**
- `tmdbReviewScore` (decimal, nullable): TMDB のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は `null`。ユーザー自身の評価を表す `reviewScore` とは別のフィールドです。
- IMDb のレビュースコアは一覧では返しません。映画詳細の取得エンドポイントのみが返します。

**使用例:**
```http
# 全件取得
GET /api/v1/movies/search

# タイトルで検索
GET /api/v1/movies/search?query=Matrix

# タイトルで検索し、タイトル昇順にソート
GET /api/v1/movies/search?query=Matrix&sortBy=title&sortOrder=asc

# タイトルで昇順にソート
GET /api/v1/movies/search?sortBy=title&sortOrder=asc

# 公開日で降順にソート
GET /api/v1/movies/search?sortBy=releasedDate&sortOrder=desc

# ジャンルIDでフィルタリング（ジャンルID=1のみ）
GET /api/v1/movies/search?genreId=1

# シリーズIDでフィルタリング（シリーズID=2のみ）
GET /api/v1/movies/search?seriesId=2

# ジャンルでフィルタし、タイトルでソート
GET /api/v1/movies/search?genreId=1&sortBy=title&sortOrder=asc
```

**エラーレスポンス:**
- `400 Bad Request`: パラメータが不正

#### 2. 映画詳細の取得
```http
GET /api/v1/movies/{id}
```

**パスパラメータ:**
- `id` (long): 映画のID

**レスポンス:** 200 OK
```json
{
  "id": 1,
  "originalTitle": "The Shawshank Redemption",
  "title": "ショーシャンクの空に",
  "mainImageUrl": "https://example.com/poster.jpg",
  "releasedDate": "1994-09-23T00:00:00Z",
  "overview": "A banker wrongly imprisoned...",
  "tmdbReviewScore": 8.7,
  "tmdbVoteCount": 27431,
  "credits": [
    {
      "personId": 1,
      "personName": "Frank Darabont",
      "roles": ["Director"]
    }
  ],
  "series": [
    {
      "id": 1,
      "name": "Top Rated Movies"
    }
  ],
  "tags": [
    {
      "id": 1,
      "name": "prison"
    }
  ],
  "images": [
    {
      "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "url": "https://example.com/image1.jpg"
    }
  ],
  "externalIds": [
    {
      "id": 1,
      "serviceName": "TMDB",
      "externalId": "278"
    }
  ],
  "countries": [...],
  "genres": [...]
}
```

**レビュースコアのフィールド:**
- `tmdbReviewScore` (decimal, nullable): TMDB のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は `null`。
- `tmdbVoteCount` (int, nullable): TMDB のレビュースコアの投票数。未取得または投票なしの場合は `null`。
- `imdbReviewScore` (decimal, nullable): IMDb のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は `null`。IMDb 公式の評価データセット（`title.ratings.tsv.gz`）から定期的に取り込み、IMDb ID が登録されている映画のみ対象とします。
- `imdbVoteCount` (int, nullable): IMDb のレビュースコアの投票数。未取得または投票なしの場合は `null`。

**配信サービスのフィールド:**

日本で視聴できる配信サービスを提供形態ごとにグループ化して返します（[配信サービス情報の取り込み](#配信サービス情報の取り込み)を参照）。

```json
{
  "watchPageUrl": "https://www.themoviedb.org/movie/550-fight-club/watch?locale=JP",
  "watchProviders": [
    {
      "offerType": "flatrate",
      "label": "定額見放題",
      "providers": [
        { "providerId": 8, "name": "Netflix", "logoUrl": "https://image.tmdb.org/t/p/original/pbpMk2JmcoNnQwx5JGpXngfoWtp.jpg" }
      ]
    }
  ]
}
```

- `watchProviders` (array): 常に配列。未取得・日本で配信なしの場合は空配列（`null` にはなりません）。
  - `offerType` (string): TMDB の提供形態キー（`flatrate` / `free` / `ads` / `rent` / `buy` / それ以外）。
  - `label` (string): 日本語の表示ラベル。未知のキーはキー名そのもの。
  - `providers` (array): そのグループの配信サービス。空のグループは返しません。
    - `providerId` (int): TMDB の配信サービス ID。
    - `name` (string): 配信サービスの表示名。
    - `logoUrl` (string, nullable): ロゴの絶対 URL（`Tmdb:ImageBaseUrl` と連結）。取得できない場合は `null`。
- `watchPageUrl` (string, nullable): TMDB の視聴ページ URL。取得できていない場合は `null`。

グループの順序は `flatrate` → `free` → `ads` → `rent` → `buy` → 未知のキー（キー名の昇順）で固定です。
グループ内は `displayPriority` の昇順 → `providerId` の昇順で並びます。この順序は映画をまたいで一定です。

これらのフィールドは映画詳細（`GET /api/v1/movies/{id}` と `GET /api/v1/movies/external/{provider}/{externalId}`）にのみ含まれ、
映画一覧の `MovieSummaryDto` には含まれません。

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの映画が存在しない
- `400 Bad Request`: IDが不正

#### 3. 映画の作成
```http
POST /api/v1/movies
Content-Type: application/json
```

**リクエストボディ:**
```json
{
  "originalTitle": "The Shawshank Redemption",
  "title": "ショーシャンクの空に",
  "releasedDate": "1994-09-23T00:00:00Z",
  "overview": "A banker wrongly imprisoned...",
  "genreIds": [1, 2],
  "countryIds": [1],
  "seriesIds": [1],
  "tagIds": [1, 2],
  "imageIds": ["3fa85f64-5717-4562-b3fc-2c963f66afa6"],
  "mainImageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "credits": [
    {
      "personId": 1,
      "roles": ["Director"]
    }
  ],
  "externalIds": [
    {
      "serviceName": "TMDB",
      "externalId": "278"
    }
  ]
}
```

**レスポンス:** 201 Created
- 作成された映画の詳細（MovieDetailDto）を返す

**エラーレスポンス:**
- `400 Bad Request`: リクエストボディが不正、または作成に失敗

#### 4. 映画の更新
```http
PUT /api/v1/movies/{id}
Content-Type: application/json
```

**パスパラメータ:**
- `id` (long): 映画のID

**リクエストボディ:**
```json
{
  "id": 1,
  "originalTitle": "The Shawshank Redemption",
  "title": "ショーシャンクの空に - 完全版",
  "releasedDate": "1994-09-23T00:00:00Z",
  "overview": "Updated overview...",
  "genreIds": [1, 2],
  "countryIds": [1],
  "seriesIds": [1],
  "tagIds": [1, 2],
  "imageIds": ["3fa85f64-5717-4562-b3fc-2c963f66afa6"],
  "mainImageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "credits": [...],
  "externalIds": [...]
}
```

**レスポンス:** 200 OK
- 更新された映画の詳細（MovieDetailDto）を返す

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの映画が存在しない
- `400 Bad Request`: リクエストボディが不正、または更新に失敗

#### 5. 映画の削除
```http
DELETE /api/v1/movies/{id}
```

**パスパラメータ:**
- `id` (long): 映画のID

**レスポンス:** 204 No Content

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの映画が存在しない
- `400 Bad Request`: IDが不正、または削除に失敗

### ユーザー映画所有API

#### 1. 所有情報の取得
```http
GET /api/v1/users/me/movies/{movieId}/ownership
```

**パスパラメータ:**
- `movieId` (long): 映画のID

**レスポンス:**
- `200 OK`: 所有情報（`UserMovieOwnershipDto`）
- `404 Not Found`: 所有情報なし（UI は未所有として扱う）

#### 2. 所有情報の作成・更新
```http
PUT /api/v1/users/me/movies/{movieId}/ownership
```

リクエストボディは不要です。成功時は `200 OK` と所有情報を返します。
所有の登録・解除や一括登録では個人メモを読み書きしません。

#### 3. 所有情報の削除
```http
DELETE /api/v1/users/me/movies/{movieId}/ownership
```

**レスポンス:**
- `204 No Content`

### 本人用の映画メモAPI

`/api/v1/users/me/movies/{movieId}/memo` は所有状態とは独立しています。
未所有の作品でもメモを保存できます。本人の評価やほしいリストも変更しません。

| メソッド | 応答 |
| --- | --- |
| GET | 登録済みは `200 OK`、未登録は `404 Not Found` |
| PUT | 保存時は `200 OK`、映画が存在しなければ `404 Not Found` |
| DELETE | 未登録の場合も `204 No Content` |

PUT 本文は `{"memo":"映画館で観たい"}` です。未指定、空文字列、空白のみ、500文字超は `400 Bad Request` です。
GET と PUT の成功時は `{"userId":"00000000-0000-0000-0000-000000000001","movieId":123,"memo":"映画館で観たい"}` を返します。

### フレンドとの所有映画の共有

各経路の先頭は `/api/v1/users/me` です。認証済み本人の保存先を使用します。
Catalog の `Friends:Enabled` が未指定または無効なら共有操作は `404` です。
本人用メモと所有の操作は引き続き利用できます。

| メソッド | パス | 入出力 |
| --- | --- | --- |
| GET / PUT | `/movie-sharing` | PUT 本文・応答ともに `{"enabled":true}` の形式 |
| GET / PUT | `/movies/{movieId}/sharing` | PUT 本文は `{"excluded":true}`、応答は `{"enabled":false,"excluded":true}` の形式 |
| GET | `/movies/{movieId}/friend-owners` | `[{"displayName":"友人"}]` の形式。該当なしは `[]` |
| GET | `/friends/{friendId}/movies` | `items`、`totalCount`、`page`、`pageSize` を返す。相互登録がなければ `404` |

- 一括共有は既存利用者も初期状態では無効です。有効にすると、個別除外した作品を除き、現在と今後の所有作品が現在と今後の相互フレンドに公開されます。個別除外は一括共有を無効にした場合も所有を解除した場合も維持します。
- 設定の PUT では対応する真偽値の指定が必要です。作品別設定の対象映画が存在しない場合は `404` です。
- 所有者と作品一覧の取得時には毎回 UserManager に認証済み本人の相互フレンドを照会します。照会不能時は `503` とし、共有情報を返しません。共有関連の応答はキャッシュしません。
- 作品一覧のクエリは `page`（1始まり）、`pageSize`（1〜100、既定20）、`unownedOnly`（既定false）です。未所有の絞り込みは件数計算の前に行います。各作品の項目は `id`、`title`、`originalTitle`、`releasedDate`、`posterUrl`、閲覧者自身の所有を示す `owned` です。

### 人物API

#### 1. 人物一覧・検索の取得
```http
GET /api/v1/persons/search?skip={skip}&take={take}&sortBy={sortBy}&sortOrder={sortOrder}&query={query}
```

**クエリパラメータ:**
- `query` (string, optional): 名前（Name または EnglishName）の検索文字列。省略時は全件取得。
- `skip` (int, optional): スキップする件数（デフォルト: 0）
- `take` (int, optional): 取得する件数（デフォルト: 50）
- `sortBy` (string, optional): ソート基準フィールド（`id` または `createdAt`）。`query` が省略された場合に使用されます。
- `sortOrder` (string, optional): ソート順序（`asc` または `desc`）。`query` が省略された場合に使用されます。

**レスポンス:** 200 OK
```json
[
  {
    "id": 1,
    "originalName": "Frank Darabont",
    "translatedName": "フランク・ダラボン",
    "mainImageUrl": "https://example.com/person1.jpg"
  }
]
```

**使用例:**
```http
# 全件取得
GET /api/v1/persons/search

# 名前で検索
GET /api/v1/persons/search?query=Darabont

# ID昇順でソート
GET /api/v1/persons/search?sortBy=id&sortOrder=asc
```

**エラーレスポンス:**
- `400 Bad Request`: パラメータが不正

#### 2. 人物詳細の取得
```http
GET /api/v1/persons/{id}
```

**パスパラメータ:**
- `id` (long): 人物のID

**レスポンス:** 200 OK
```json
{
  "id": 1,
  "originalName": "Frank Darabont",
  "translatedName": "フランク・ダラボン",
  "mainImageUrl": "https://example.com/person1.jpg",
  "images": [...],
  "externalIds": [...]
}
```

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの人物が存在しない
- `400 Bad Request`: IDが不正

#### 3. 人物の作成
```http
POST /api/v1/persons
Content-Type: application/json
```

**リクエストボディ:**
```json
{
  "originalName": "Frank Darabont",
  "translatedName": "フランク・ダラボン",
  "imageIds": ["3fa85f64-5717-4562-b3fc-2c963f66afa6"],
  "mainImageId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "externalIds": [
    {
      "serviceName": "TMDB",
      "externalId": "123"
    }
  ]
}
```

**レスポンス:** 201 Created

**エラーレスポンス:**
- `400 Bad Request`: リクエストボディが不正、または作成に失敗

#### 4. 人物の更新
```http
PUT /api/v1/persons/{id}
Content-Type: application/json
```

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの人物が存在しない
- `400 Bad Request`: リクエストボディが不正、または更新に失敗

#### 5. 人物の削除
```http
DELETE /api/v1/persons/{id}
```

**レスポンス:** 204 No Content

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの人物が存在しない

### ジャンルAPI

#### 1. ジャンル一覧・検索の取得
```http
GET /api/genres/search?query={query}
```

**クエリパラメータ:**
- `query` (string, optional): ジャンル名の検索文字列（部分一致）。省略時は全件取得。

**レスポンス:** 200 OK
```json
[
  {
    "id": 1,
    "name": "Drama"
  },
  {
    "id": 2,
    "name": "Action"
  }
]
```

**使用例:**
```http
# 全件取得
GET /api/genres/search

# 名前で検索
GET /api/genres/search?query=action
```

#### 2. ジャンルの作成
```http
POST /api/genres
Content-Type: application/json
```

**リクエストボディ:**
```json
"Drama"
```

**レスポンス:** 201 Created
```json
{
  "id": 1,
  "name": "Drama"
}
```

#### 3. ジャンルの更新
```http
PUT /api/genres/{id}
Content-Type: application/json
```

**パスパラメータ:**
- `id` (int): ジャンルのID

**リクエストボディ:**
```json
"Updated Genre Name"
```

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDのジャンルが存在しない

#### 4. ジャンルの削除
```http
DELETE /api/genres/{id}
```

**レスポンス:** 204 No Content

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDのジャンルが存在しない

### タグAPI

#### 1. タグ一覧の取得
```http
GET /api/v1/tags
```

**レスポンス:** 200 OK
```json
[
  {
    "id": 1,
    "name": "prison"
  }
]
```

#### 2. タグの作成
```http
POST /api/v1/tags
Content-Type: application/json
```

**リクエストボディ:**
```json
"prison"
```

**レスポンス:** 200 OK
```json
{
  "id": 1,
  "name": "prison"
}
```

#### 3. タグの更新
```http
PUT /api/v1/tags/{id}
Content-Type: application/json
```

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDのタグが存在しない

#### 4. タグの削除
```http
DELETE /api/v1/tags/{id}
```

**レスポンス:** 204 No Content

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDのタグが存在しない

### シリーズAPI

#### 1. シリーズ一覧の取得
```http
GET /api/v1/series
```

**レスポンス:** 200 OK
```json
[
  {
    "id": 1,
    "name": "Marvel Cinematic Universe"
  }
]
```

#### 2. シリーズ詳細の取得
```http
GET /api/v1/series/{id}
```

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDのシリーズが存在しない

#### 3. シリーズの作成
```http
POST /api/v1/series
Content-Type: application/json
```

**リクエストボディ:**
```json
{
  "name": "Marvel Cinematic Universe"
}
```

**レスポンス:** 201 Created

#### 4. シリーズの更新
```http
PUT /api/v1/series/{id}
Content-Type: application/json
```

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDのシリーズが存在しない

#### 5. シリーズの削除
```http
DELETE /api/v1/series/{id}
```

**レスポンス:** 204 No Content

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDのシリーズが存在しない

### 国API

#### 1. 国一覧の取得
```http
GET /api/v1/countries?skip={skip}&take={take}
```

**クエリパラメータ:**
- `skip` (int, optional): スキップする件数（デフォルト: 0）
- `take` (int, optional): 取得する件数（デフォルト: 50）

**レスポンス:** 200 OK
```json
[
  {
    "id": 1,
    "isoCode": "US",
    "name": "United States"
  }
]
```

#### 2. 国詳細の取得（ID指定）
```http
GET /api/v1/countries/{id}
```

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの国が存在しない

#### 3. 国詳細の取得（ISOコード指定）
```http
GET /api/v1/countries/iso/{isoCode}
```

**パスパラメータ:**
- `isoCode` (string): ISO国コード（例: "US", "JP"）

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたISOコードの国が存在しない

#### 4. 国の作成
```http
POST /api/v1/countries
Content-Type: application/json
```

**リクエストボディ:**
```json
{
  "isoCode": "US",
  "name": "United States"
}
```

**レスポンス:** 201 Created

#### 5. 国の更新
```http
PUT /api/v1/countries/{id}
Content-Type: application/json
```

**レスポンス:** 200 OK

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの国が存在しない

#### 6. 国の削除
```http
DELETE /api/v1/countries/{id}
```

**レスポンス:** 204 No Content

**エラーレスポンス:**
- `404 Not Found`: 指定されたIDの国が存在しない

## データモデル

### Movie（映画エンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| Id | long | 映画の一意識別子（主キー） |
| OriginalTitle | string | 原題 |
| Title | string | 邦題または翻訳タイトル |
| ReleasedDate | DateTime? | 公開日 |
| Overview | string | 概要・あらすじ |
| MainImageId | Guid? | メイン画像のID（外部キー） |
| Genres | List<Genre> | ジャンルのリスト |
| Countries | List<Country> | 製作国のリスト |
| Series | List<Series> | シリーズのリスト |
| Tags | List<Tag> | タグのリスト |
| Images | List<Image> | 画像のリスト |
| Credits | List<MovieCredit> | クレジット情報（人物と役割） |
| ExternalIds | List<ExternalServiceId> | 外部サービスIDのリスト |

### Person（人物エンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| Id | long | 人物の一意識別子（主キー） |
| OriginalName | string | 原名 |
| TranslatedName | string | 翻訳名 |
| MainImageId | Guid? | メイン画像のID（外部キー） |
| Images | List<Image> | 画像のリスト |
| ExternalIds | List<ExternalServiceId> | 外部サービスIDのリスト |

### Genre（ジャンルエンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| Id | int | ジャンルの一意識別子（主キー） |
| Name | string | ジャンル名 |

### Tag（タグエンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| Id | int | タグの一意識別子（主キー） |
| Name | string | タグ名 |

### Series（シリーズエンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| Id | int | シリーズの一意識別子（主キー） |
| Name | string | シリーズ名 |

### Country（国エンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| Id | int | 国の一意識別子（主キー） |
| IsoCode | string | ISO国コード（例: "US", "JP"） |
| Name | string | 国名 |

### MovieCredit（映画クレジットエンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| MovieId | long | 映画ID（複合主キー） |
| PersonId | long | 人物ID（複合主キー） |
| Roles | List<string> | 役割のリスト（Director, Actor, Producerなど） |

### ExternalServiceId（外部サービスIDエンティティ）

| フィールド名 | 型 | 説明 |
|------------|-----|------|
| Id | long | 一意識別子（主キー） |
| ServiceName | string | サービス名（例: "TMDB"） |
| ExternalId | string | 外部サービス上のID |
| MovieId | long? | 関連する映画ID（外部キー） |
| PersonId | long? | 関連する人物ID（外部キー） |

## 外部連携

### TMDB（The Movie Database）連携

MovieCollectorは、TMDB APIとの連携機能を持っています。

**設定:**
```json
{
  "Tmdb": {
    "ApiKey": "YOUR_TMDB_API_KEY",
    "BaseUrl": "https://api.themoviedb.org/3"
  }
}
```

**用途:**
- 映画情報の取得
- 人物情報の取得
- 外部サービスIDの管理

**ExternalServiceIdの活用:**
- TMDBのIDを保存することで、映画や人物の情報を外部から取得・同期可能
- 他のサービス（IMDb、Wikidata等）のIDも保存可能

### TMDB レビュースコアの取り込み

TMDB のレビュースコア（`vote_average` / `vote_count`）を定期的に取り込み、`MovieReviewScores` テーブルに保存します。
既定ではアプリケーション起動時に 1 回実行し、以降は `PollingInterval` ごとに繰り返します。
起動時実行の切替や Azure Job の使い方は [同期運用手順](CatalogSyncOperations.md) を参照してください。

**設定:**
```json
{
  "TmdbReviewScore": {
    "Enabled": true,
    "PollingEnabled": true,
    "RunOnStartup": true,
    "PollingInterval": "7.00:00:00",
    "MaxRunDuration": "00:02:00",
    "MaxMoviesPerRun": 500,
    "RequestDelayMilliseconds": 250,
    "MaxRetryCount": 3
  }
}
```

| キー | 説明 | 既定値 |
|------|------|--------|
| `Enabled` | 取り込みを有効にするか。`false` の場合は取り込みを開始しない | `true` |
| `PollingEnabled` | API 内の周期取り込みを有効にするか | `true` |
| `RunOnStartup` | API 起動直後にも取り込むか | `true` |
| `PollingInterval` | 取り込み周期。この期間を過ぎたスコアが再取得の対象になる | `7.00:00:00`（7日） |
| `MaxRunDuration` | 1 回の実行時間の上限。超過すると打ち切り、処理済み分は保存される | `00:02:00`（2分） |
| `MaxMoviesPerRun` | 1 回の実行で処理する映画数の上限 | `500` |
| `RequestDelayMilliseconds` | TMDB へのリクエスト間隔（ミリ秒） | `250` |
| `MaxRetryCount` | 取得失敗時の最大再試行回数（429 / 5xx / タイムアウト） | `3` |

不正な値（負・0・解釈できない値）が設定されていても起動は失敗せず、既定値へフォールバックします。
`Enabled` が `false` の場合、または `Tmdb:ApiKey` が未設定の場合は、警告ログを出力して取り込みを開始しません。

**動作:**
- 対象は「TMDB の外部 ID を持ち、かつスコア未取得または最終取得日時が期限切れ」の映画
- 最終取得日時の昇順（未取得を先頭）で処理する
- 取得に失敗した映画は既存の保存値を保持し、最終取得日時も更新しないため次回の対象に残る
- 401 / 403（API キー不正）を受け取った場合は当該周期の取り込みを中止する
- スコアが変化した映画のみ映画詳細キャッシュを無効化する
- スコアの更新では `Movie.UpdatedAt` を変更しない

### Wikidata 経由の外部リンクの取り込み

IMDb ID を手がかりに Wikidata（`P345` = IMDb ID）から映画・人物の外部リンクを解決し、`ExternalIds` テーブルに保存します。
Wikipedia の記事は言語ごとにタイトルで識別されるため、Wikidata の QID を基点として `LanguagePriority` の順に記事を選びます。

**取得するリンク:**

| プロバイダー | Wikidata プロパティ（映画 / 人物） | 例 |
|------------|------------------------------|-----|
| `Wikidata` | -（QID そのもの） | `https://www.wikidata.org/wiki/Q172241` |
| `Wikipedia` | sitelinks | `https://ja.wikipedia.org/wiki/ショーシャンクの空に` |
| `Allcinema` | `P2465` / `P7214` | `https://www.allcinema.net/cinema/10909` |
| `AllMovie` | `P1562` / `P2019` | `https://www.allmovie.com/movie/-v133417` |
| `RottenTomatoes` | `P1258` | `https://www.rottentomatoes.com/m/shawshank_redemption` |
| `Metacritic` | `P1712` | `https://www.metacritic.com/movie/the-shawshank-redemption` |

**設定:**
```json
{
  "Wikidata": {
    "SparqlEndpoint": "https://query.wikidata.org/sparql",
    "UserAgent": "MovieCollector/1.0 (https://example.com/movieregistry)"
  },
  "WikidataLink": {
    "Enabled": true,
    "PollingEnabled": true,
    "RunOnStartup": true,
    "PollingInterval": "7.00:00:00",
    "MaxRunDuration": "00:10:00",
    "RequestTimeout": "00:01:30",
    "MaxTargetsPerRun": 20000,
    "BatchSize": 200,
    "RequestDelayMilliseconds": 1000,
    "MaxRetryCount": 3,
    "LanguagePriority": "ja,en"
  }
}
```

| キー | 説明 | 既定値 |
|------|------|--------|
| `Enabled` | 取り込みを有効にするか | `true` |
| `PollingEnabled` | API 内の周期取り込みを有効にするか | `true` |
| `RunOnStartup` | API 起動直後にも取り込むか | `true` |
| `PollingInterval` | 取り込み周期 | `7.00:00:00`（7日） |
| `MaxRunDuration` | 1 回の実行時間の上限 | `00:10:00`（10分） |
| `RequestTimeout` | 1 クエリのタイムアウト | `00:01:30`（90秒） |
| `MaxTargetsPerRun` | 1 回の実行で処理する対象数の上限（映画・人物それぞれ） | `20000` |
| `BatchSize` | 1 クエリにまとめる IMDb ID の件数（上限 500） | `200` |
| `RequestDelayMilliseconds` | クエリ間の待機時間（ミリ秒） | `1000` |
| `MaxRetryCount` | 取得失敗時の最大再試行回数 | `3` |
| `LanguagePriority` | Wikipedia 記事を採用する言語の優先順位（カンマ区切り） | `ja,en` |

Wikidata Query Service を利用する環境では、`Wikidata__UserAgent` にツール名、バージョン、運用者に連絡できる公開 URL を設定してください。
User-Agent の要件は [Wikimedia のポリシー](https://foundation.wikimedia.org/wiki/Policy%3AWikimedia_Foundation_User-Agent_Policy) を参照してください。WDQS は直列アクセスを前提とするため、
`RequestDelayMilliseconds` は 0 にしないでください。

**動作:**
- 対象は「IMDb ID を持ち、かつ表示用のリンク（Wikipedia / allcinema / AllMovie / Rotten Tomatoes / Metacritic）を
  1 つも持たない」映画・人物。解決済みの判定に Wikidata ID を使わないのは、登録時に TMDB から
  Wikidata ID だけが先に紐づくことがあり、それを解決済みとみなすと表示用リンクが永久に取得されなくなるため
- 複数の IMDb ID を 1 つの SPARQL クエリ（`VALUES`）にまとめて問い合わせる
- 表示用リンクが保存された時点で対象から外れるため、進捗を記録する専用テーブルを持たない
- Wikidata 上に対応する項目がない対象は毎回の周期で再問い合わせされる（後から記事が作成された場合に拾える）
- 同じ IMDb ID に複数の項目が対応する場合は、どれが正しいか判断できないため採用しない
- 既に同じ値が保存されている場合は更新しない（手動で登録した ID を無用に書き換えない）
- リンクが増えた対象のみ詳細キャッシュを無効化する（映画・人物とも詳細 DTO に外部リンクを含むため両方が対象）

なお、MovieRegister 経由の登録時には TMDB の `external_ids.wikidata_id` から Wikidata ID を紐づけます。
これは Wikidata 上の同一性を記録するもので、表示用リンクの解決はこの定期取り込みが IMDb ID から行います。

### 配信サービス情報の取り込み

TMDB の `GET /movie/{id}/watch/providers` から日本（JP）の配信情報を定期的に取り込み、専用の 2 テーブルへ保存します。
既定ではアプリケーション起動時に 1 回実行し、以降は `PollingInterval` ごとに繰り返します。
配信状況は時系列で変動するため、既存の外部リンク（`ExternalIds`）とは分けて保持します。

**テーブル:**

| テーブル | 主キー | 役割 |
|----------|--------|------|
| `MovieWatchProviders` | `(MovieId, OfferType, TmdbProviderId)` | 配信サービス 1 件＝1 行。取得成功のたびに映画単位で全置換される |
| `MovieWatchProviderStates` | `MovieId` | 映画ごとの取得状態（`FetchedAt` / `AttemptedAt` / `WatchPageUrl`） |

日時を配信サービス行と別のテーブルに持つのは、「取得成功したが日本の配信が 0 件」と「一度も取得できていない」を
区別するためです。前者は配信サービス行が 0 件でも `FetchedAt` に値が入ります。

| 状態 | 状態行 | `FetchedAt` | 意味 |
|------|:------:|:-----------:|------|
| 未試行 | なし | - | 一度も取得を試みていない。取り込み対象（最優先） |
| 失敗のみ | あり | `null` | 試行したが成功していない |
| 取得済み | あり | 値あり | 成功した。配信サービスは 0 件のこともある |

同一サービスが複数の提供形態で提供する場合（例: レンタルと購入）は別の行として保持します。
提供形態は列挙型にせず TMDB のキーをそのまま保存するため、TMDB が新しいキーを返しても取りこぼしません。

**設定:**
```json
{
  "Tmdb": {
    "ImageBaseUrl": "https://image.tmdb.org/t/p/original"
  },
  "MovieWatchProvider": {
    "Enabled": true,
    "PollingEnabled": true,
    "RunOnStartup": true,
    "RunOnRegistration": true,
    "PollingInterval": "30.00:00:00",
    "MaxRunDuration": "00:05:00",
    "MaxMoviesPerRun": 500,
    "RequestDelayMilliseconds": 250,
    "MaxRetryCount": 3,
    "RegistrationQueueCapacity": 500
  }
}
```

| キー | 説明 | 既定値 |
|------|------|--------|
| `Enabled` | 取り込みを有効にするか。`false` の場合は定期・単発取り込みと登録時取得を停止する（保存済みの表示は継続） | `true` |
| `PollingEnabled` | API 内の周期取り込みを有効にするか | `true` |
| `RunOnStartup` | API 起動直後にも取り込むか | `true` |
| `RunOnRegistration` | 新規登録時にも配信情報を取り込むか | `true` |
| `PollingInterval` | 同じ映画を再取得するまでの最短間隔 | `30.00:00:00`（30日） |
| `MaxRunDuration` | 1 回の実行時間の上限。超過すると打ち切り、処理済み分は保存される | `00:05:00`（5分） |
| `MaxMoviesPerRun` | 1 回の実行で処理する映画数の上限 | `500` |
| `RequestDelayMilliseconds` | TMDB へのリクエスト間隔（ミリ秒） | `250` |
| `MaxRetryCount` | 取得失敗時の最大再試行回数（429 / 5xx / タイムアウト） | `3` |
| `RegistrationQueueCapacity` | 登録時取得キューの容量。満杯時は投入せず定期取り込みに委ねる | `500` |

不正な値（負・0・解釈できない値）が設定されていても起動は失敗せず、警告ログを出力して既定値へフォールバックします。
`Enabled` が `false` の場合、または `Tmdb:ApiKey` が未設定の場合は、警告ログを出力して取り込みを開始しません。

**動作:**
- 対象は「TMDB の外部 ID を持ち、かつ未試行または最終試行日時が期限切れ」の映画
- 最終試行日時の昇順（未試行を先頭）で処理する。成功・失敗を問わず最終試行日時を更新するため、
  TMDB 側に存在しない映画がキューの先頭に居座り続けることがない
- 取得失敗（通信エラー・404・5xx・解析不能）では既存の配信情報と `FetchedAt` を保持し、`AttemptedAt` のみ更新する
- 取得成功では取得結果で全置換する。前回あったサービスが応答から消えれば保存内容からも消える
- 削除・挿入・状態行の更新は 1 つのトランザクションで確定するため、中間状態が残らない
- 401 / 403（API キー不正）を受け取った場合は当該周期の取り込みを中止する
- 内容が変化した映画のみ映画詳細キャッシュを無効化する
- 配信情報の更新では `Movie.UpdatedAt` を変更しない
- 停止シグナルを受けた場合は安全に中断し、中断された映画の `AttemptedAt` は更新しない（次回の対象に残る）

**登録時取得:**

映画の新規登録（単体登録・一括インポートとも `MovieService.AddMovieAsync` を通る）が成功すると、映画 ID を
プロセス内の有界キューへ投入します。専用のワーカーが 1 件ずつ取り出し、定期取り込みと同じ間隔を挟んで処理するため、
一括インポート時も TMDB のレート制限を超えません。登録処理はキューへの投入だけで応答を返し、取得の完了を待ちません。
キューが満杯の場合は投入せず情報ログを残します。捨てられた映画は状態行を持たないため、次回の定期取り込みで
最優先の対象になります。

**出典表示:**

TMDB は本エンドポイントのデータについて、出典として JustWatch を明示すること、および TMDB の視聴ページ
（`watchPageUrl`）へリンクすることを求めています。UI 側で「情報提供: TMDB / JustWatch」の表示と視聴ページへの
遷移操作を提供しています。

## エラーハンドリング

### エラーレスポンス形式

エラー時は適切なHTTPステータスコードとメッセージを返します。

**例:**
```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.1",
  "title": "Bad Request",
  "status": 400,
  "detail": "Invalid movie data."
}
```

### 一般的なエラーコード

| ステータスコード | 説明 |
|----------------|------|
| 200 OK | リクエストが成功 |
| 201 Created | リソースの作成が成功 |
| 204 No Content | リクエストが成功（レスポンスボディなし） |
| 400 Bad Request | リクエストが不正（データ検証エラーなど） |
| 404 Not Found | リソースが見つからない |
| 500 Internal Server Error | サーバー内部エラー |

### Result型パターン

MovieCollectorは`DotNext.Result<T>`パターンを使用してエラーハンドリングを実装しています。

**特徴:**
- 例外をResultオブジェクトとして返す
- `KeyNotFoundException` → 404 Not Found
- その他の例外 → 400 Bad Request

## パフォーマンス考慮事項

1. **非同期処理**: すべてのデータベース操作は非同期で実装
2. **ページネーション**: 大量のデータを扱う際はskip/takeパラメータで分割取得
3. **イーガーロード**: リレーションデータは必要に応じてイーガーロード
4. **インデックス**: 頻繁に検索されるフィールドにインデックスを設定

## 将来の拡張可能性

1. **検索機能**: タイトル、ジャンル、人物による高度な検索
2. **フィルタリング**: ~~公開年、評価、ジャンルなどによるフィルタリング~~ ✅ ジャンルフィルタリング実装済み（v1.1.0で追加）
3. **ソート機能**: ~~タイトル、公開日、評価などによるソート~~ ✅ タイトル・製作年でのソート実装済み（v1.1.0で追加）
4. **キャッシュ層**: Redis等を使用したデータキャッシュ
5. **全文検索**: Elasticsearchなどを使用した全文検索
6. **推薦機能**: 映画推薦アルゴリズムの実装
7. **認証・認可**: ユーザー管理と権限制御
8. **レート制限**: API呼び出しのレート制限
