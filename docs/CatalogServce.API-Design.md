# CatalogServce.API サービス設計詳細

## 目次
1. [システム設計概要](#システム設計概要)
2. [データベース設計](#データベース設計)
3. [クラス設計](#クラス設計)
4. [処理フロー詳細](#処理フロー詳細)
5. [エラーハンドリング戦略](#エラーハンドリング戦略)
6. [設定とデプロイメント](#設定とデプロイメント)
7. [テスト戦略](#テスト戦略)

## システム設計概要

### 設計原則

1. **レイヤードアーキテクチャ**: ドメイン、アプリケーション、インフラストラクチャ層の分離
2. **依存性注入**: ASP.NET Coreの組み込みDIコンテナを使用
3. **リポジトリパターン**: データアクセスの抽象化
4. **マッパーパターン**: DTOとエンティティの変換を自動化（Riok.Mapperly使用）
5. **Result型パターン**: 例外をResultオブジェクトとして返す（DotNext使用）
6. **非同期ファーストアプローチ**: すべてのI/O操作を非同期で実装

### アーキテクチャパターン

- **リポジトリパターン**: データアクセスの抽象化と単体テストの容易化
- **サービス層パターン**: ビジネスロジックの集約
- **DTO（Data Transfer Object）パターン**: APIとドメインモデルの分離
- **マッパーパターン**: コード生成による型安全なマッピング
- **Result型パターン**: エラーハンドリングの明示化

## データベース設計

### ER図

```
┌────────────┐         ┌────────────┐
│   Movie    │◄───────►│  Country   │
└─────┬──────┘  M   N  └────────────┘
      │
      │ M                ┌────────────┐
      ├─────────────────►│   Genre    │
      │              N   └────────────┘
      │
      │ M                ┌────────────┐
      ├─────────────────►│   Series   │
      │              N   └────────────┘
      │
      │ M                ┌────────────┐
      ├─────────────────►│    Tag     │
      │              N   └────────────┘
      │
      │ M                ┌────────────┐
      ├─────────────────►│   Person   │
      │              N   └────────────┘
      │              (MovieCredit)
      │
      │ 1                ┌────────────┐
      ├─────────────────►│   Image    │
      │              M   └────────────┘
      │
      │ 1                ┌──────────────────┐
      └─────────────────►│ExternalServiceId │
                     M   └──────────────────┘
```

### テーブル定義

#### Movies テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | bigint | NOT NULL | 主キー、自動採番 |
| OriginalTitle | nvarchar(MAX) | NOT NULL | 原題 |
| Title | nvarchar(MAX) | NULL | 邦題または翻訳タイトル |
| ReleasedDate | datetime2 | NULL | 公開日 |
| Overview | nvarchar(MAX) | NULL | 概要・あらすじ |
| MainImageId | uniqueidentifier | NULL | メイン画像ID（外部キー） |

**インデックス:**
- PRIMARY KEY: Id
- INDEX: OriginalTitle（検索の高速化）
- FOREIGN KEY: MainImageId REFERENCES Images(Id)

#### Persons テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | bigint | NOT NULL | 主キー、自動採番 |
| OriginalName | nvarchar(MAX) | NOT NULL | 原名 |
| TranslatedName | nvarchar(MAX) | NULL | 翻訳名 |
| Gender | int | NULL | 性別（Enum） |
| Birthday | datetime2 | NULL | 誕生日 |
| Country | nvarchar(MAX) | NULL | 出身国 |
| MainImageId | uniqueidentifier | NULL | メイン画像ID（外部キー） |

**インデックス:**
- PRIMARY KEY: Id
- INDEX: OriginalName
- FOREIGN KEY: MainImageId REFERENCES Images(Id)

#### Genres テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | int | NOT NULL | 主キー、自動採番 |
| Name | nvarchar(MAX) | NOT NULL | ジャンル名 |
| CreatedAt | datetime2 | NOT NULL | 作成日時 |
| UpdatedAt | datetime2 | NOT NULL | 更新日時 |

**インデックス:**
- PRIMARY KEY: Id
- UNIQUE INDEX: Name（重複防止）

#### Tags テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | bigint | NOT NULL | 主キー、自動採番 |
| Name | nvarchar(MAX) | NOT NULL | タグ名 |

**インデックス:**
- PRIMARY KEY: Id
- INDEX: Name

#### Series テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | int | NOT NULL | 主キー、自動採番 |
| Name | nvarchar(MAX) | NOT NULL | シリーズ名 |
| PosterPath | nvarchar(MAX) | NULL | ポスター画像のパス |

**インデックス:**
- PRIMARY KEY: Id

#### Countries テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | int | NOT NULL | 主キー、自動採番 |
| IsoCode | nvarchar(MAX) | NOT NULL | ISO国コード（例: "US", "JP"） |
| Name | nvarchar(MAX) | NOT NULL | 国名 |

**インデックス:**
- PRIMARY KEY: Id
- UNIQUE INDEX: IsoCode（重複防止）

#### Images テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | bigint | NOT NULL | 主キー、自動採番 |
| Path | nvarchar(MAX) | NOT NULL | 画像パス |
| Description | nvarchar(MAX) | NULL | 説明 |
| MovieId | bigint | NULL | 関連する映画ID（外部キー） |
| PersonId | bigint | NULL | 関連する人物ID（外部キー） |

**インデックス:**
- PRIMARY KEY: Id
- FOREIGN KEY: MovieId REFERENCES Movies(Id) ON DELETE CASCADE
- FOREIGN KEY: PersonId REFERENCES Persons(Id) ON DELETE CASCADE

#### ExternalServiceIds テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| Id | bigint | NOT NULL | 主キー、自動採番 |
| ServiceName | nvarchar(MAX) | NOT NULL | サービス名（例: "TMDB", "IMDb"） |
| ExternalId | nvarchar(MAX) | NOT NULL | 外部サービス上のID |
| Url | nvarchar(MAX) | NULL | 外部サービスのURL |
| MovieId | bigint | NULL | 関連する映画ID（外部キー） |
| PersonId | bigint | NULL | 関連する人物ID（外部キー） |

**インデックス:**
- PRIMARY KEY: Id
- FOREIGN KEY: MovieId REFERENCES Movies(Id) ON DELETE CASCADE
- FOREIGN KEY: PersonId REFERENCES Persons(Id) ON DELETE CASCADE
- INDEX: ServiceName, ExternalId（外部IDによる検索の高速化）

### 中間テーブル（多対多リレーション）

#### MovieCredits テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| MovieId | bigint | NOT NULL | 映画ID（複合主キー） |
| PersonId | bigint | NOT NULL | 人物ID（複合主キー） |
| Role | int | NOT NULL | 役割（Enum: Cast, Director, Producer, Writer, Cinematographer, Editor）（複合主キー） |
| CharacterName | nvarchar(MAX) | NULL | キャラクター名（俳優の場合） |

**インデックス:**
- PRIMARY KEY: (MovieId, PersonId, Role)
- FOREIGN KEY: MovieId REFERENCES Movies(Id) ON DELETE CASCADE
- FOREIGN KEY: PersonId REFERENCES Persons(Id) ON DELETE CASCADE

**Enum定義:**
```csharp
public enum CreditRole
{
    Cast = 0,
    Director = 1,
    Producer = 2,
    Writer = 3,
    Cinematographer = 4,
    Editor = 5
}

public enum Gender
{
    Unknown = 0,
    Female = 1,
    Male = 2,
    NonBinary = 3
}
```

#### MovieGenres テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| MovieId | bigint | NOT NULL | 映画ID（複合主キー） |
| GenreId | int | NOT NULL | ジャンルID（複合主キー） |

**インデックス:**
- PRIMARY KEY: (MovieId, GenreId)
- FOREIGN KEY: MovieId REFERENCES Movies(Id) ON DELETE CASCADE
- FOREIGN KEY: GenreId REFERENCES Genres(Id) ON DELETE CASCADE

#### MovieSeries テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| MovieId | bigint | NOT NULL | 映画ID（複合主キー） |
| SeriesId | int | NOT NULL | シリーズID（複合主キー） |

**インデックス:**
- PRIMARY KEY: (MovieId, SeriesId)
- FOREIGN KEY: MovieId REFERENCES Movies(Id) ON DELETE CASCADE
- FOREIGN KEY: SeriesId REFERENCES Series(Id) ON DELETE CASCADE

#### MovieTags テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| MovieId | bigint | NOT NULL | 映画ID（複合主キー） |
| TagId | bigint | NOT NULL | タグID（複合主キー） |

**インデックス:**
- PRIMARY KEY: (MovieId, TagId)
- FOREIGN KEY: MovieId REFERENCES Movies(Id) ON DELETE CASCADE
- FOREIGN KEY: TagId REFERENCES Tags(Id) ON DELETE CASCADE

#### MovieCountries テーブル

| カラム名 | 型 | NULL | 説明 |
|---------|-----|------|------|
| MovieId | bigint | NOT NULL | 映画ID（複合主キー） |
| CountryId | int | NOT NULL | 国ID（複合主キー） |

**インデックス:**
- PRIMARY KEY: (MovieId, CountryId)
- FOREIGN KEY: MovieId REFERENCES Movies(Id) ON DELETE CASCADE
- FOREIGN KEY: CountryId REFERENCES Countries(Id) ON DELETE CASCADE

### マイグレーション

Entity Framework Core Migrationsを使用してスキーマ管理を行います。

**マイグレーションコマンド:**
```bash
# 新しいマイグレーションの作成
dotnet ef migrations add MigrationName

# データベースの更新
dotnet ef database update

# マイグレーションの取り消し
dotnet ef database update PreviousMigrationName
```

## クラス設計

### ドメイン層（Entities）

#### Movie エンティティ

```csharp
public class Movie
{
    public long Id { get; set; }
    public string OriginalTitle { get; set; }
    public string? Title { get; set; }
    public DateTime? ReleasedDate { get; set; }
    public string? Overview { get; set; }
    public Guid? MainImageId { get; set; }
    
    // Navigation Properties
    public ICollection<MovieGenre> Genres { get; set; }
    public ICollection<MovieCountry> Countries { get; set; }
    public ICollection<MovieSeries> Series { get; set; }
    public ICollection<MovieTag> Tags { get; set; }
    public ICollection<Image> Images { get; set; }
    public ICollection<MovieCredit> Credits { get; set; }
    public ICollection<ExternalServiceId> ExternalIds { get; set; }
}
```

#### Person エンティティ

```csharp
public class Person
{
    public long Id { get; set; }
    public string OriginalName { get; set; }
    public string? TranslatedName { get; set; }
    public Gender? Gender { get; set; }
    public DateTime? Birthday { get; set; }
    public string? Country { get; set; }
    public Guid? MainImageId { get; set; }
    
    // Navigation Properties
    public ICollection<Image> Images { get; set; }
    public ICollection<ExternalServiceId> ExternalIds { get; set; }
    public ICollection<MovieCredit> MovieCredits { get; set; }
}
```

### アプリケーション層（DTOs）

#### MovieDetailDto

```csharp
public class MovieDetailDto
{
    public long Id { get; set; }
    public string OriginalTitle { get; set; }
    public string? Title { get; set; }
    public string? MainImageUrl { get; set; }
    public DateTime? ReleasedDate { get; set; }
    public string? Overview { get; set; }
    
    public List<MovieCreditsDetailDto> Credits { get; set; }
    public List<SeriesDto> Series { get; set; }
    public List<TagDto> Tags { get; set; }
    public List<ImageDto> Images { get; set; }
    public List<ExternalServiceIdDto> ExternalIds { get; set; }
    public List<string> Countries { get; set; }
    public List<GenreDto> Genres { get; set; }
}
```

#### MovieSummaryDto

```csharp
public class MovieSummaryDto
{
    public long Id { get; set; }
    public string OriginalTitle { get; set; }
    public string? Title { get; set; }
    public string? MainImageUrl { get; set; }
    public List<string> Countries { get; set; }
    public List<GenreDto> Genres { get; set; }
}
```

#### MovieCreateDto / MovieUpdateDto

```csharp
public class MovieCreateDto
{
    public string OriginalTitle { get; set; }
    public string? Title { get; set; }
    public DateTime? ReleasedDate { get; set; }
    public string? Overview { get; set; }
    
    public List<int> GenreIds { get; set; }
    public List<int> CountryIds { get; set; }
    public List<int> SeriesIds { get; set; }
    public List<long> TagIds { get; set; }
    public List<Guid> ImageIds { get; set; }
    public Guid? MainImageId { get; set; }
    
    public List<MovieCreditDto> Credits { get; set; }
    public List<ExternalServiceIdDto> ExternalIds { get; set; }
}

public class MovieUpdateDto : MovieCreateDto
{
    public long Id { get; set; }
}
```

### サービス層

#### IMovieService / MovieService

```csharp
public interface IMovieService
{
    Task<Result<List<MovieSummaryDto>>> GetMoviesAsync(int skip, int take);
    Task<Result<MovieDetailDto>> GetMovieAsync(long id);
    Task<Result<MovieDetailDto>> AddMovieAsync(MovieCreateDto dto);
    Task<Result<MovieDetailDto>> UpdateMovieAsync(long id, MovieUpdateDto dto);
    Task<Result<bool>> DeleteMovieAsync(long id);
}

public class MovieService : IMovieService
{
    private readonly IMovieRepository _repository;
    private readonly IMovieMapper _mapper;
    private readonly ILogger<MovieService> _logger;
    
    public MovieService(
        IMovieRepository repository,
        IMovieMapper mapper,
        ILogger<MovieService> logger)
    {
        _repository = repository;
        _mapper = mapper;
        _logger = logger;
    }
    
    // Implementation...
}
```

### リポジトリ層

#### IMovieRepository / MovieRepository

```csharp
public interface IMovieRepository
{
    Task<List<Movie>> GetMoviesAsync(int skip, int take);
    Task<Movie?> GetMovieAsync(long id);
    Task<Movie> AddMovieAsync(Movie movie);
    Task<Movie> UpdateMovieAsync(Movie movie);
    Task DeleteMovieAsync(long id);
    
    // Relation synchronization methods
    Task SetMovieCountriesAsync(long movieId, List<int> countryIds);
    Task SetMovieGenresAsync(long movieId, List<int> genreIds);
    Task SetMovieSeriesAsync(long movieId, List<int> seriesIds);
    Task SetMovieTagsAsync(long movieId, List<long> tagIds);
}
```

### マッパー層（Riok.Mapperly）

#### MovieMapper

```csharp
[Mapper]
public partial class MovieMapper : IMovieMapper
{
    // Summary mapping (for list views)
    public partial MovieSummaryDto ToSummaryDto(Movie movie);
    
    // Detail mapping (for single item views)
    public partial MovieDetailDto ToDetailDto(Movie movie);
    
    // Entity mapping (for creation/updates)
    public partial Movie ToEntity(MovieCreateDto dto);
    public partial Movie ToEntity(MovieUpdateDto dto);
    
    // Custom mappings
    private List<string> MapCountries(ICollection<MovieCountry> movieCountries)
    {
        return movieCountries.Select(mc => mc.Country.Name).ToList();
    }
    
    private List<MovieCreditsDetailDto> MapCredits(ICollection<MovieCredit> credits)
    {
        // Group credits by role and person
        // Return structured credit information
    }
}
```

**Riok.Mapperlyの特徴:**
- コンパイル時にマッピングコードを生成
- リフレクションを使用しないため高速
- 型安全なマッピング
- カスタムマッピングロジックのサポート

## 処理フロー詳細

### 映画作成処理

```
┌──────────────┐
│   Client     │
└──────┬───────┘
       │ POST /api/v1/movies (JSON)
       ▼
┌──────────────────────┐
│ MoviesController     │
│ - バリデーション      │
└──────┬───────────────┘
       │ AddMovieAsync(dto)
       ▼
┌──────────────────────┐
│ MovieService         │
│ 1. DTOをEntityに変換 │──→ MovieMapper.ToEntity(dto)
└──────┬───────────────┘
       │
       ▼
┌──────────────────────┐
│ MovieRepository      │
│ 2. Movieエンティティ │
│    を保存            │──→ [Database: Movies]
│ 3. 既存リレーション  │
│    をUnchangedに設定 │
└──────┬───────────────┘
       │ 保存されたID取得
       ▼
┌──────────────────────┐
│ MovieService         │
│ 4. リレーション同期  │
└──────┬───────────────┘
       │
       ├──→ SetMovieCountriesAsync(id, countryIds)
       ├──→ SetMovieGenresAsync(id, genreIds)
       ├──→ SetMovieSeriesAsync(id, seriesIds)
       └──→ SetMovieTagsAsync(id, tagIds)
       │
       ▼
┌──────────────────────┐
│ MovieRepository      │
│ 5. 既存リレーション  │
│    を削除            │──→ [Database: 中間テーブル]
│ 6. 新しいリレーション│
│    を追加            │──→ [Database: 中間テーブル]
└──────┬───────────────┘
       │
       ▼
┌──────────────────────┐
│ MovieService         │
│ 7. エンティティ再取得│──→ Include all relations
│ 8. DTOに変換         │──→ MovieMapper.ToDetailDto()
└──────┬───────────────┘
       │
       ▼
┌──────────────────────┐
│ MoviesController     │
│ - 201 Created        │
│ - MovieDetailDto返却 │
└──────┬───────────────┘
       │
       ▼
┌──────────────┐
│   Client     │
└──────────────┘
```

**重要な実装詳細:**

1. **既存エンティティの処理:**
   - 既に存在するGenre、Country、Series、Tagは`EntityState.Unchanged`にマーク
   - これにより、EF Coreが既存エンティティをINSERTしようとするのを防ぐ

2. **リレーション同期:**
   - 既存の中間テーブルレコードをすべて削除
   - 新しいIDリストに基づいて中間テーブルレコードを追加
   - これにより、常に最新のリレーションが保持される

### 映画更新処理

```
1. 既存映画エンティティの取得（リレーション含む）
   ↓
2. DTOの値でエンティティを更新
   ↓
3. リレーション同期（作成処理と同じ）
   - 既存リレーション削除
   - 新しいリレーション追加
   ↓
4. エンティティ再取得とDTO変換
   ↓
5. 更新されたDTOを返却
```

### 映画削除処理

```
1. 映画エンティティの取得
   ↓
2. DeleteMovieAsync(id)
   ↓
3. カスケード削除
   - Images（ON DELETE CASCADE）
   - ExternalServiceIds（ON DELETE CASCADE）
   - 中間テーブルレコード（ON DELETE CASCADE）
   ↓
4. 204 No Content返却
```

## エラーハンドリング戦略

### Result型パターン

MovieCollectorは`DotNext.Result<T>`ライブラリを使用して、例外をResultオブジェクトとして返します。

**実装例:**
```csharp
public async Task<Result<MovieDetailDto>> GetMovieAsync(long id)
{
    try
    {
        var movie = await _repository.GetMovieAsync(id);
        
        if (movie == null)
        {
            return new KeyNotFoundException($"Movie with id {id} not found");
        }
        
        var dto = _mapper.ToDetailDto(movie);
        return Result.FromValue(dto);
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Failed to get movie {MovieId}", id);
        return Result.FromException<MovieDetailDto>(ex);
    }
}
```

**コントローラーでのハンドリング:**
```csharp
[HttpGet("{id:long}")]
public async Task<ActionResult<MovieDetailDto>> GetMovie(long id)
{
    var result = await _movieService.GetMovieAsync(id);
    
    if (result.IsSuccessful)
    {
        return Ok(result.Value);
    }
    
    if (result.Error is KeyNotFoundException)
    {
        return NotFound();
    }
    
    return BadRequest(result.Error.Message);
}
```

### エラー分類

1. **ビジネスロジックエラー（400系）**
   - バリデーションエラー
   - 不正なデータ
   - リレーションの不整合

2. **リソースエラー（404）**
   - `KeyNotFoundException` → 404 Not Found
   - 存在しない映画、人物、ジャンルなど

3. **サーバーエラー（500系）**
   - データベース接続エラー
   - 予期しない例外

### ロギング

**ILogger<T>を使用:**
```csharp
_logger.LogInformation("Creating movie: {OriginalTitle}", dto.OriginalTitle);
_logger.LogWarning("Movie {MovieId} not found", id);
_logger.LogError(ex, "Failed to update movie {MovieId}", id);
```

## 設定とデプロイメント

### appsettings.json

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "ConnectionStrings": {
    "DefaultConnection": ""
  },
  "Tmdb": {
    "ApiKey": "YOUR_TMDB_API_KEY",
    "BaseUrl": "https://api.themoviedb.org/3"
  }
}
```

### 環境変数オーバーライド

Docker環境では環境変数で設定をオーバーライド可能：
```bash
ConnectionStrings__DefaultConnection="Server=..."
Tmdb__ApiKey="..."
```

### 依存性注入設定（Program.cs）

```csharp
// Database
builder.Services.AddDbContext<MovieDbContext>(options =>
{
    options.UseSqlServer(connectionString);
});

// Repositories
builder.Services.AddScoped<IMovieRepository, MovieRepository>();
builder.Services.AddScoped<IGenreRepository, GenreRepository>();
builder.Services.AddScoped<IPersonsRepository, PersonsRepository>();
builder.Services.AddScoped<ITagRepository, TagRepository>();
builder.Services.AddScoped<ISeriesRepository, SeriesRepository>();
builder.Services.AddScoped<ICountryRepository, CountryRepository>();

// Services
builder.Services.AddScoped<MovieService>();
builder.Services.AddScoped<GenreService>();
builder.Services.AddScoped<PersonsService>();
builder.Services.AddScoped<TagService>();
builder.Services.AddScoped<SeriesService>();
builder.Services.AddScoped<CountryService>();
builder.Services.AddScoped<TmdbService>();

// Mappers
builder.Services.AddScoped<IMovieMapper, MovieMapper>();
builder.Services.AddScoped<IPersonMapper, PersonMapper>();
builder.Services.AddScoped<IGenreMapper, GenreMapper>();
builder.Services.AddScoped<ITagMapper, TagMapper>();
builder.Services.AddScoped<ISeriesMapper, SeriesMapper>();

// HTTP Client for TMDB
builder.Services.AddHttpClient<TmdbService>();

// Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
```

### Dockerビルド

**Dockerfile構成:**
1. `mcr.microsoft.com/dotnet/sdk:10.0` イメージでビルド
2. `mcr.microsoft.com/dotnet/aspnet:10.0` イメージで実行
3. マルチステージビルドで最小サイズを実現

## テスト戦略

### 単体テスト

**推奨テストフレームワーク:**
- xUnit
- NSubstitute（モック）
- FluentAssertions（アサーション）

**テスト対象:**

1. **Services層**
```csharp
public class MovieServiceTests
{
    [Fact]
    public async Task GetMovieAsync_ExistingId_ReturnsMovie()
    {
        // Arrange
        var mockRepo = Substitute.For<IMovieRepository>();
        var mockMapper = Substitute.For<IMovieMapper>();
        var service = new MovieService(mockRepo, mockMapper, null);
        
        // Act & Assert
        // ...
    }
    
    [Fact]
    public async Task GetMovieAsync_NonExistingId_ReturnsNotFound()
    {
        // ...
    }
}
```

2. **Mappers**
```csharp
public class MovieMapperTests
{
    [Fact]
    public void ToDetailDto_ValidMovie_MapsCorrectly()
    {
        // ...
    }
}
```

### 統合テスト

**WebApplicationFactory使用:**
```csharp
public class MoviesControllerIntegrationTests : 
    IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    
    public MoviesControllerIntegrationTests(
        WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }
    
    [Fact]
    public async Task GetMovies_ReturnsSuccessStatusCode()
    {
        var response = await _client.GetAsync("/api/v1/movies/search");
        response.EnsureSuccessStatusCode();
    }
}
```

### テストデータベース

- InMemory Database（EF Core）またはTestcontainersを使用
- 各テスト後にデータをクリーンアップ

## パフォーマンス考慮事項

1. **非同期処理**: すべてのデータベース操作は非同期で実装
2. **イーガーロード**: `.Include()`を使用してN+1問題を回避
3. **AsNoTracking**: 読み取り専用クエリでトラッキングを無効化
4. **ページネーション**: skip/takeパラメータで大量データを分割取得
5. **インデックス**: 頻繁に検索されるカラムにインデックスを設定

## セキュリティ考慮事項

1. **HTTPS**: 本番環境では必須
2. **認証・認可**: 現在未実装（将来的にJWT認証などを追加）
3. **SQLインジェクション対策**: EF Coreのパラメータ化クエリで自動対応
4. **XSS対策**: ASP.NET Coreのビルトイン保護機能
5. **CORS**: 必要に応じて適切に設定

## 将来の技術的改善

1. **キャッシュ層**: Redisを使用したデータキャッシュ
2. **全文検索**: Elasticsearchの統合
3. **イベント駆動**: 映画登録時のイベント発行（メッセージキュー）
4. **GraphQL**: REST APIに加えてGraphQLエンドポイント提供
5. **CQRS**: 読み取りと書き込みの分離
6. **認証・認可**: JWT/OAuth2の実装
7. **レート制限**: API呼び出しのレート制限
8. **監視**: Application Insights/Prometheusの統合
