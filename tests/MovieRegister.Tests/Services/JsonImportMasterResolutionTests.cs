using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegister.Application;
using MovieRegister.MovieRegisterApi;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Options;
using MovieRegister.Services;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures.Repository;
using Xunit.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace MovieRegister.Tests.Services;

/// <summary>JSON インポートの実行単位でマスタ ID を再利用できることを検証する。</summary>
public sealed class JsonImportMasterResolutionTests(ITestOutputHelper output)
{
    private readonly Mock<IMovieRegisterApiClient> _catalog = new();
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>同じ新規マスタを指定した 10 作品での API 呼び出し回数と、書き込みに使う ID を検証する。</summary>
    [Theory]
    [InlineData("register-api")]
    [InlineData("cli-register")]
    [InlineData("cli-update")]
    public async Task Import_ReusesNewMasterIdsAcrossTenMovies(string entryPoint)
    {
        List<GenreDto> genres = [];
        List<TagDto> tags = [];
        List<SeriesDto> series = [];
        List<ProductionCompanyDto> companies = [];
        _catalog.Setup(api => api.GetGenresAsync(Ct)).ReturnsAsync(() => genres.ToList());
        _catalog.Setup(api => api.GetTagsAsync(Ct)).ReturnsAsync(() => tags.ToList());
        _catalog.Setup(api => api.GetSeriesAsync(Ct)).ReturnsAsync(() => series.ToList());
        _catalog.Setup(api => api.GetProductionCompaniesAsync(Ct)).ReturnsAsync(() => companies.ToList());
        _catalog.Setup(api => api.CreateGenresAsync(It.IsAny<IEnumerable<string>>(), Ct)).ReturnsAsync(() =>
        {
            genres.Add(new GenreDto { Id = 11, Name = "Action" });
            return genres.ToList();
        });
        _catalog.Setup(api => api.CreateTagsAsync(It.IsAny<IEnumerable<string>>(), Ct)).ReturnsAsync(() =>
        {
            tags.Add(new TagDto { Id = 12, Name = "Classic" });
            return tags.ToList();
        });
        _catalog.Setup(api => api.CreateSeriesAsync(It.IsAny<SeriesDto>(), Ct)).ReturnsAsync(() =>
        {
            var created = new SeriesDto { Id = 13, Name = "Series" };
            series.Add(created);
            return created;
        });
        _catalog.Setup(api => api.CreateProductionCompaniesAsync(It.IsAny<IEnumerable<string>>(), Ct)).ReturnsAsync(() =>
        {
            companies.Add(new ProductionCompanyDto { Id = 14, Name = "Studio" });
            return companies.ToList();
        });
        _catalog.Setup(api => api.CreateMovieAsync(It.IsAny<MovieCreateDto>(), Ct))
            .ReturnsAsync(new MovieDetailDto { Id = 1 });
        _catalog.Setup(api => api.GetMovieByExternalIdAsync("tmdb", It.IsAny<string>(), Ct))
            .ReturnsAsync(new MovieDetailDto { Id = 2 });
        _catalog.Setup(api => api.UpdateMovieAsync(2, It.IsAny<MovieUpdateRequestDto>(), Ct))
            .ReturnsAsync(new MovieDetailDto { Id = 2 });

        var movies = Enumerable.Range(1, 10).Select(index => new MovieImportDto
        {
            OriginalTitle = $"Movie {index}",
            Genres = index == 1 ? ["Action", "ACTION", " "] : ["action"],
            Tags = ["Classic"],
            Series = ["Series"],
            ProductionCompanies = ["Studio"],
            ExternalIds = entryPoint == "cli-update" ? [new() { Provider = ExternalProvider.Tmdb, ExternalId = index.ToString() }] : []
        }).ToList();

        var orchestrator = CreateOrchestrator();
        if (entryPoint == "register-api")
        {
            var result = await CreateImportService(orchestrator).ImportFromJsonAsync(movies, DuplicateHandlingMode.Skip, Ct);
            Assert.Equal(10, result.Value.SuccessCount);
        }
        else
        {
            var app = new MovieRegistrationApplication(orchestrator, NullLogger<MovieRegistrationApplication>.Instance);
            var path = Path.GetTempFileName();
            try
            {
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(movies), Ct);
                string[] args = entryPoint == "cli-update" ? ["--command", "update", "--json", path] : ["--json", path];
                Assert.Equal(0, await app.RunAsync(args, Ct));
            }
            finally
            {
                File.Delete(path);
            }
        }

        var counts = new[]
        {
            CountCalls(nameof(IMovieRegisterApiClient.GetGenresAsync), nameof(IMovieRegisterApiClient.CreateGenresAsync)),
            CountCalls(nameof(IMovieRegisterApiClient.GetTagsAsync), nameof(IMovieRegisterApiClient.CreateTagsAsync)),
            CountCalls(nameof(IMovieRegisterApiClient.GetSeriesAsync), nameof(IMovieRegisterApiClient.CreateSeriesAsync)),
            CountCalls(nameof(IMovieRegisterApiClient.GetProductionCompaniesAsync), nameof(IMovieRegisterApiClient.CreateProductionCompaniesAsync))
        };
        output.WriteLine($"{entryPoint} / 一覧・作成（ジャンル、タグ、シリーズ、制作会社）: {string.Join(", ", counts)}");
        Assert.All(counts, count => Assert.Equal((1, 1), count));

        if (entryPoint == "cli-update")
        {
            _catalog.Verify(api => api.UpdateMovieAsync(2, It.Is<MovieUpdateRequestDto>(movie =>
                HasMasterIds(movie.GenreIds, movie.TagIds, movie.SeriesIds, movie.ProductionCompanyIds)), Ct), Times.Exactly(10));
        }
        else
        {
            _catalog.Verify(api => api.CreateMovieAsync(It.Is<MovieCreateDto>(movie =>
                HasMasterIds(movie.GenreIds, movie.TagIds, movie.SeriesIds, movie.ProductionCompanyIds)), Ct), Times.Exactly(10));
        }
    }

    /// <summary>未指定と空白だけのカテゴリについて一覧 API を呼ばないことを検証する。</summary>
    [Fact]
    public async Task Import_EmptyMasterCategoriesDoNotFetchLists()
    {
        _catalog.Setup(api => api.CreateMovieAsync(It.IsAny<MovieCreateDto>(), Ct))
            .ReturnsAsync(new MovieDetailDto { Id = 1 });
        var service = CreateImportService(CreateOrchestrator());

        var result = await service.ImportFromJsonAsync(
            [new() { OriginalTitle = "Empty" }, new() { OriginalTitle = "Blank", Genres = [" "], Tags = [" "], Series = [" "], ProductionCompanies = [" "] }],
            DuplicateHandlingMode.Skip, Ct);

        Assert.Equal(2, result.Value.SuccessCount);
        Assert.All(_catalog.Invocations, call => Assert.Equal(nameof(IMovieRegisterApiClient.CreateMovieAsync), call.Method.Name));
    }

    /// <summary>並行するインポートが作ったシリーズを後続作品で解決し、別の実行に一覧を持ち越さないことを検証する。</summary>
    [Fact]
    public async Task Import_RefreshesUnseenSeriesAndKeepsConcurrentImportsIndependent()
    {
        List<SeriesDto> series = [new() { Name = "First", Id = 1 }];
        _catalog.Setup(api => api.GetSeriesAsync(Ct)).ReturnsAsync(() => series.ToList());
        _catalog.Setup(api => api.CreateSeriesAsync(It.IsAny<SeriesDto>(), Ct)).ReturnsAsync(() =>
        {
            var created = new SeriesDto { Name = "Second", Id = 2 };
            series.Add(created);
            return created;
        });
        var firstWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _catalog.Setup(api => api.CreateMovieAsync(It.Is<MovieCreateDto>(movie => movie.OriginalTitle == "First"), Ct))
            .Returns(async () =>
            {
                await firstWrite.Task;
                return new MovieDetailDto { Id = 1 };
            });
        _catalog.Setup(api => api.CreateMovieAsync(It.Is<MovieCreateDto>(movie => movie.OriginalTitle != "First"), Ct))
            .ReturnsAsync(new MovieDetailDto { Id = 2 });
        var service = CreateImportService(CreateOrchestrator());

        var firstImport = service.ImportFromJsonAsync(
            [new() { OriginalTitle = "First", Series = ["First"] }, new() { OriginalTitle = "Later", Series = ["Second"] }],
            DuplicateHandlingMode.Skip, Ct);
        try
        {
            var parallelImport = await service.ImportFromJsonAsync(
                [new() { OriginalTitle = "Parallel", Series = ["Second"] }], DuplicateHandlingMode.Skip, Ct);
            Assert.Equal(1, parallelImport.Value.SuccessCount);
        }
        finally
        {
            firstWrite.SetResult();
        }

        Assert.Equal(2, (await firstImport).Value.SuccessCount);
        _catalog.Verify(api => api.GetSeriesAsync(Ct), Times.Exactly(3));
        _catalog.Verify(api => api.CreateSeriesAsync(It.IsAny<SeriesDto>(), Ct), Times.Once);
        _catalog.Verify(api => api.CreateMovieAsync(It.Is<MovieCreateDto>(movie =>
            movie.OriginalTitle == "Later" && movie.SeriesIds.SequenceEqual(new[] { 2 })), Ct), Times.Once);
    }

    /// <summary>マスタ作成が競合した場合、後続作品は一覧を取り直して並行登録された ID を使うことを検証する。</summary>
    [Fact]
    public async Task Import_ReloadsMasterListAfterCreateConflict()
    {
        _catalog.SetupSequence(api => api.GetTagsAsync(Ct))
            .ReturnsAsync([])
            .ReturnsAsync([new TagDto { Name = "Classic", Id = 12 }]);
        _catalog.Setup(api => api.CreateTagsAsync(It.IsAny<IEnumerable<string>>(), Ct))
            .ThrowsAsync(new HttpRequestException("タグの登録が競合しました。", null, HttpStatusCode.Conflict));
        _catalog.Setup(api => api.CreateMovieAsync(It.IsAny<MovieCreateDto>(), Ct))
            .ReturnsAsync(new MovieDetailDto { Id = 1 });
        var service = CreateImportService(CreateOrchestrator());

        var result = await service.ImportFromJsonAsync(
            [new() { OriginalTitle = "Conflict", Tags = ["Classic"] }, new() { OriginalTitle = "Later", Tags = ["Classic"] }],
            DuplicateHandlingMode.Skip, Ct);

        Assert.Equal(1, result.Value.FailureCount);
        Assert.Equal(1, result.Value.SuccessCount);
        _catalog.Verify(api => api.GetTagsAsync(Ct), Times.Exactly(2));
        _catalog.Verify(api => api.CreateTagsAsync(It.IsAny<IEnumerable<string>>(), Ct), Times.Once);
        _catalog.Verify(api => api.CreateMovieAsync(It.Is<MovieCreateDto>(movie =>
            movie.OriginalTitle == "Later" && movie.TagIds.SequenceEqual(new[] { 12L })), Ct), Times.Once);
    }

    /// <summary>マスタ ID を再利用しても映画ごとの書き込みが実行され、認可の失敗で中断することを検証する。</summary>
    [Fact]
    public async Task Import_CachedMasterIdsDoNotBypassMovieWriteAuthorization()
    {
        _catalog.Setup(api => api.GetGenresAsync(Ct)).ReturnsAsync([new GenreDto { Name = "Action", Id = 1 }]);
        _catalog.SetupSequence(api => api.CreateMovieAsync(It.IsAny<MovieCreateDto>(), Ct))
            .ReturnsAsync(new MovieDetailDto { Id = 1 })
            .ThrowsAsync(new ImportAuthorizationException());
        var service = CreateImportService(CreateOrchestrator());
        var movies = Enumerable.Range(1, 3).Select(index => new MovieImportDto { OriginalTitle = $"Movie {index}", Genres = ["Action"] });

        await Assert.ThrowsAsync<ImportAuthorizationException>(() => service.ImportFromJsonAsync(movies, DuplicateHandlingMode.Skip, Ct));
        _catalog.Verify(api => api.GetGenresAsync(Ct), Times.Once);
        _catalog.Verify(api => api.CreateMovieAsync(It.IsAny<MovieCreateDto>(), Ct), Times.Exactly(2));
    }

    private (int List, int Create) CountCalls(string list, string create) =>
        (_catalog.Invocations.Count(call => call.Method.Name == list), _catalog.Invocations.Count(call => call.Method.Name == create));

    private static bool HasMasterIds(List<int> genres, List<long> tags, List<int> series, List<int> companies) =>
        genres.SequenceEqual([11]) && tags.SequenceEqual([12L]) && series.SequenceEqual([13]) && companies.SequenceEqual([14]);

    private MovieRegistrationOrchestrator CreateOrchestrator() => new(
        [], _catalog.Object, Mock.Of<IImageDownloader>(), OptionsFactory.Create(new ImageRegistrationOptions()),
        NullLogger<MovieRegistrationOrchestrator>.Instance);

    private static MovieImportApplicationService CreateImportService(IMovieRegistrationOrchestrator orchestrator) => new(
        orchestrator, Mock.Of<IImportTaskRepository>(), Mock.Of<IMovieImportQueue>(), NullLogger<MovieImportApplicationService>.Instance);
}
