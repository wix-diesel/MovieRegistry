# Movie Registry

Movie Registryは、映画情報を収集・管理するためのマイクロサービスアーキテクチャベースのアプリケーションです。

[映画メモとフレンド共有の仕様・公開条件](docs/MovieFriends.md)

## ソース構成

| ディレクトリ | 内容 |
| --- | --- |
| `src/CatalogService` | カタログ API と Aspire AppHost |
| `src/ImportService` | インポート API、登録 CLI、登録処理の共通ライブラリ |
| `src/UserManager` | ユーザー管理 API と認証データ移行 CLI |
| `src/ImageProcessing` | 画像変換ワーカー、画像処理、画像ジョブのライブラリ |
| `src/Shared` | API 間の共通型とサービス設定 |
| `src/Web` | Web アプリと Playwright 用の API ホスト |
| `tools/MovieSearcher` | 映画検索 CLI |
| `tests` | .NET テストプロジェクト |

## サービス概要

このリポジトリには以下のサービスが含まれています：

### CatalogServce.API

映画・人物の共有カタログと、ユーザーごとの所有情報・ウィッシュリスト・評価を管理するREST APIです。

**主な機能：**

- 映画のCRUD操作（作成、取得、更新、削除）
- 人物（監督、俳優など）の管理
- 映画・人物画像の登録（ファイルアップロード／外部URL）と管理
- ジャンル、タグ、シリーズ、国の管理
- 放送予定の管理と、外部の評価スコア・配信情報の同期
- ページネーション対応の一覧取得

**技術スタック：**

- ASP.NET Core 11.0
- Entity Framework Core
- SQL Server
- Swagger/OpenAPI (NSwag)

詳細は [API仕様](./docs/CatalogServce.API.md) と [設計詳細](./docs/CatalogServce.API-Design.md) を参照してください。

### MovieRegistry.Import.API

TMDB ID、CSV、JSON、テキストからの映画取り込みを受け付け、タスクの実行状況とキャンセルを管理します。映画データの登録・更新には CatalogServce.API の内部APIを使います。

### MovieRegistry.Web

映画・人物の閲覧・編集、個人コレクションの管理、取り込み状況の確認、ユーザー管理を行うWebアプリです。

**主な機能：**

- 映画一覧・人物一覧の閲覧
- お知らせの閲覧とブラウザー内の既読管理。[運用手順](./docs/Announcements.md)
- 人物詳細ページ（基本情報、評価・メモの保存、フィルモグラフィーの横スクロール表示）

**技術スタック：**

- React 19
- Vite
- TypeScript

### MovieRegistry.ImageConversion.Worker

アップロードされた映画・人物画像をキュー経由で受け付け、検証してWebPに変換します。配備とローカル実行の手順は [画像変換のドキュメント](./docs/ImageUploads.md) を参照してください。

### UserManager.API

プロフィール、招待、ロール、アカウントの利用状態を管理し、他のAPIからの権限照会に応答します。

### MovieRegister.CLI

TMDBから映画情報を取得して登録するコンソールアプリケーション（CLIツール）です。

**主な機能：**

- TMDBから映画情報の取得
- CatalogServce.APIへの自動登録
- コマンドライン引数による映画の指定

**技術スタック：**

- .NET 11.0（コンソールアプリケーション）
- Microsoft.Extensions.Hosting
- HttpClient

詳細な仕様については、[MovieRegisterドキュメント](./docs/MovieRegister.md)を参照してください。

### ブラウザ拡張機能

このリポジトリにはブラウザ拡張のソースや配布設定は含まれていません。Web のビルドとテストに拡張機能や所蔵タイトルのファイルは不要です。

### 映画放送予定の取得CLI

`tools/broadcast-schedule` に、指定月のBS・CS映画放送予定をJSONで取得するPython CLIがあります。
Python 3.10以降で動作し、追加パッケージやAPIキーは不要です。

```sh
python3 tools/broadcast-schedule/fetch_schedule.py --month 2026-11 --output broadcasts-2026-11.json
```

取得元はスカパー！の公開番組検索で、掲載期間は当日から約1か月先までです。
取得範囲・JSON形式・後続のID照合については [ツールのREADME](./tools/broadcast-schedule/README.md) を参照してください。

## セットアップ手順

UserManager の Cosmos DB 基盤テストは [Emulator の起動と CI の再現手順](docs/authentication/UserManagerCosmosFoundation.md#ローカルと-ci) を参照してください。

### 前提条件

- Docker Desktop または Docker Engine
- .NET SDK 11.0 (ローカル開発の場合)
- SQL Server (ローカル開発の場合)

### Dockerを使用したセットアップ

#### CatalogServce.API サービスの起動

1. **リポジトリのクローン**

   ```bash
   git clone "https://github.com/<owner>/<repository>.git" MovieRegistry
   cd MovieRegistry
   ```

2. **SQL Serverコンテナの起動**

   ```bash
   read -rsp 'SQL Server のパスワードを入力 ' MSSQL_SA_PASSWORD
   printf '\n'
   export MSSQL_SA_PASSWORD
   docker run -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD \
      -p 1433:1433 --name sqlserver \
      -d mcr.microsoft.com/mssql/server:2022-latest
   ```

3. **CatalogServce.API イメージのビルド**

   ```bash
   docker build -f src/CatalogService/CatalogServce.API/Dockerfile -t moviecollector:latest .
   ```

4. **CatalogServce.API コンテナの起動**

   ```bash
   docker run -d -p 8080:8080 -p 8081:8081 \
      -e ConnectionStrings__DefaultConnection="Server=host.docker.internal;Database=MovieDb;User Id=sa;Password=${MSSQL_SA_PASSWORD};TrustServerCertificate=True;" \
      -e Tmdb__ApiKey="YOUR_TMDB_API_KEY" \
      -e Tmdb__BaseUrl="https://api.themoviedb.org/3" \
      --name CatalogService \
      moviecollector:latest
   ```

5. **動作確認**
   ブラウザで以下のURLにアクセスして、Swagger UIを確認します：
   ```
   http://localhost:8080/swagger
   ```

#### MovieRegistry.Web サービスの起動

1. **MovieRegistry.Web イメージのビルド**
   [ビルド設定](./docs/ContainerPackaging.md#ui-のビルド設定)に沿って接続先とFirebaseの環境変数を設定し、リポジトリのルートで実行します。

   ```bash
   docker build -t moviecollector-ui:latest \
     --build-arg VITE_API_BASE_URL --build-arg VITE_REGISTER_API_BASE_URL \
     --build-arg VITE_USER_MANAGER_URL --build-arg VITE_FIREBASE_PROJECT_ID \
     --build-arg VITE_FIREBASE_API_KEY --build-arg VITE_FIREBASE_APP_ID \
     --build-arg VITE_FIREBASE_AUTH_DOMAIN src/Web/MovieRegistry.Web
   ```

2. **MovieRegistry.Web コンテナの起動**

   ```bash
   docker run -d -p 8082:80 \
      --name WebService \
      moviecollector-ui:latest
   ```

3. **動作確認**
   ブラウザで以下のURLにアクセスします：
   ```
   http://localhost:8082
   ```

### ローカル開発環境のセットアップ

#### CatalogServce.API

1. **SQL Serverのセットアップ**
   - SQL Serverをインストールし、起動します
   - データベース `MovieDb` を作成します
   - 接続文字列は `ConnectionStrings__DefaultConnection` 環境変数、またはリポジトリ直下で `dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<SQL接続文字列>" --project src/CatalogService/CatalogServce.API` を実行して設定します。UserManager API は [Cosmos DB Emulator](docs/authentication/UserManagerCosmosFoundation.md#api-と-cli-の接続設定)に接続します。

2. **依存関係のインストール**

   ```bash
   cd src/CatalogService/CatalogServce.API
   dotnet restore
   ```

3. **データベースマイグレーション**

   ```bash
   dotnet ef database update
   ```

4. **TMDB API Keyの設定**
   Catalog API のプロジェクトディレクトリで次を実行します。環境変数 `Tmdb__ApiKey` でも設定できます。

   ```bash
   dotnet user-secrets set "Tmdb:ApiKey" "<TMDB APIキー>"
   ```

   映画詳細ページに表示する IMDb レビュースコアは、IMDb が公開している評価データセット（`title.ratings.tsv.gz`）を定期的に取得して反映します。認証は不要のため API Key の設定は要りません。取得元を変更する場合のみ `Imdb:DatasetUrl` を設定します。

   > データセットは IMDb の規約により個人利用・非商用利用に限定されています。

5. **サービスの起動**
   [認証設定](docs/authentication/Configuration.md) の Firebase プロジェクトと UserManager への CCF 設定を用意します。

   ```bash
   dotnet run
   ```

6. **動作確認**
   ブラウザで `https://localhost:7224/swagger` にアクセスします

#### MovieRegister（CLIツール）

1. **依存関係のインストール**

   ```bash
   cd src/ImportService/MovieRegister.CLI
   dotnet restore
   ```

2. **設定ファイルの編集**
   [CLI 専用の CCF 設定](docs/authentication/RegisterM2MClient.md) を用意します。TMDB と画像登録の設定例は以下のとおりです。

   ```json
   {
     "ImageRegistration": {
       "Mode": "ExternalUrl"
     },
     "Tmdb": {
       "ApiKey": "YOUR_TMDB_API_KEY",
       "BaseUrl": "https://api.themoviedb.org/3"
     }
   }
   ```

   `ImageRegistration:Mode` で画像の登録方法を切り替えられます：
   - `ExternalUrl`（既定値）: 外部URLをそのままCatalogServce.APIに登録
   - `Upload`: 画像をダウンロードしてCatalogServce.APIにファイルとしてアップロード

3. **実行**
   ```bash
   dotnet run -- --provider tmdb --id 550
   ```
   （例：Fight Club（TMDB ID: 550）を登録）

## 設定

### 環境変数

#### CatalogServce.API

| 変数名                                          | 説明                                                                         | デフォルト値                                       |
| ----------------------------------------------- | ---------------------------------------------------------------------------- | -------------------------------------------------- |
| `ConnectionStrings__DefaultConnection`          | SQL Server接続文字列                                                         | -                                                  |
| `Tmdb__ApiKey`                                  | TMDB API Key                                                                 | -                                                  |
| `Tmdb__BaseUrl`                                 | TMDB APIベースURL                                                            | `https://api.themoviedb.org/3`                     |
| `Tmdb__ImageBaseUrl`                            | TMDB画像CDNのベースURL（配信サービスのロゴに使用）                           | `https://image.tmdb.org/t/p/original`              |
| `TmdbReviewScore__Enabled`                      | TMDBレビュースコアの取り込みを有効にするか                                   | `true`                                             |
| `TmdbReviewScore__PollingInterval`              | レビュースコアの取り込み周期                                                 | `7.00:00:00`（7日）                                |
| `TmdbReviewScore__MaxRunDuration`               | 1回の取り込みの実行時間上限                                                  | `00:02:00`（2分）                                  |
| `TmdbReviewScore__MaxMoviesPerRun`              | 1回の取り込みで処理する映画数の上限                                          | `500`                                              |
| `TmdbReviewScore__RequestDelayMilliseconds`     | TMDBへのリクエスト間隔（ミリ秒）                                             | `250`                                              |
| `TmdbReviewScore__MaxRetryCount`                | 取得失敗時の最大再試行回数                                                   | `3`                                                |
| `Imdb__DatasetUrl`                              | IMDb評価データセットのURL                                                    | `https://datasets.imdbws.com/title.ratings.tsv.gz` |
| `ImdbReviewScore__Enabled`                      | IMDbレビュースコアの取り込みを有効にするか                                   | `true`                                             |
| `ImdbReviewScore__PollingInterval`              | レビュースコアの取り込み周期                                                 | `7.00:00:00`（7日）                                |
| `ImdbReviewScore__MaxRunDuration`               | 1回の取り込みの実行時間上限（ダウンロードと解析を含む）                      | `00:05:00`（5分）                                  |
| `ImdbReviewScore__MaxMoviesPerRun`              | 1回の取り込みで処理する映画数の上限                                          | `20000`                                            |
| `ImdbReviewScore__RequestDelayMilliseconds`     | 反映1件ごとの待機（ミリ秒）。データセットは1回で取得するため既定は待機なし   | `0`                                                |
| `ImdbReviewScore__MaxRetryCount`                | 取得失敗時の最大再試行回数                                                   | `3`                                                |
| `ImdbReviewScore__DatasetTimeout`               | データセットのダウンロードと解析1回分の時間上限                              | `00:05:00`（5分）                                  |
| `MovieWatchProvider__Enabled`                   | 配信サービス情報の取り込みを有効にするか（`false` でも保存済みの表示は継続） | `true`                                             |
| `MovieWatchProvider__PollingInterval`           | 同じ映画を再取得するまでの最短間隔                                           | `30.00:00:00`（30日）                              |
| `MovieWatchProvider__MaxRunDuration`            | 1回の取り込みの実行時間上限                                                  | `00:05:00`（5分）                                  |
| `MovieWatchProvider__MaxMoviesPerRun`           | 1回の取り込みで処理する映画数の上限                                          | `500`                                              |
| `MovieWatchProvider__RequestDelayMilliseconds`  | TMDBへのリクエスト間隔（ミリ秒）                                             | `250`                                              |
| `MovieWatchProvider__MaxRetryCount`             | 取得失敗時の最大再試行回数                                                   | `3`                                                |
| `MovieWatchProvider__RegistrationQueueCapacity` | 登録時取得キューの容量。満杯時は投入せず定期取り込みに委ねる                 | `500`                                              |

Collector の外部データ同期の起動時設定と Azure Job は [同期運用手順](docs/CatalogSyncOperations.md) を参照。

> 配信サービス情報の設定値は、不正な値を指定しても起動を失敗させず、警告ログを出したうえで既定値へフォールバックします。

#### MovieRegistry.Web

APIの接続先とFirebaseの設定は、Viteの環境変数で指定します。[ビルド設定](./docs/ContainerPackaging.md#ui-のビルド設定)

### appsettings.json

詳細な設定は各サービスの `appsettings.json` ファイルで管理されています。

## API ドキュメント

各サービスは起動時にSwagger UIを提供します：

- **CatalogServce.API**: `http://localhost:8080/swagger` (Docker) / `https://localhost:7224/swagger` (ローカル)

詳細なAPI仕様については、以下のドキュメントを参照してください：

- [CatalogServce.API仕様](./docs/CatalogServce.API.md)
- [MovieRegister CLI仕様](./docs/MovieRegister.md)

## 開発

### ビルド

```bash
dotnet build
```

### テスト実行

```bash
dotnet test
```

## ライセンス

このプロジェクトのライセンス情報については、LICENSEファイルを参照してください。

## 問い合わせ

問題や質問がある場合は、GitHubのIssuesで報告してください。
