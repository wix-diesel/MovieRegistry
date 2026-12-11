using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Services;

public class ImdbReviewScoreServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 16, 0, 0, 0, TimeSpan.Zero);

    /// <summary>テスト用の固定時刻プロバイダー</summary>
    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private readonly Mock<IMovieReviewScoreRepository> _repository = new();
    private readonly Mock<IImdbRatingsDatasetClient> _datasetClient = new();
    private readonly Mock<IMovieCacheService> _cache = new();

    private ImdbReviewScoreService CreateService(ImdbReviewScoreOptions? options = null)
    {
        _cache.Setup(c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(Task.CompletedTask);

        return new ImdbReviewScoreService(
            NullLogger<ImdbReviewScoreService>.Instance,
            _repository.Object,
            _datasetClient.Object,
            _cache.Object,
            Options.Create(options ?? new ImdbReviewScoreOptions()),
            new TestTimeProvider(Now));
    }

    private void SetupTargets(params ReviewScoreTarget[] targets)
    {
        _repository
            .Setup(r => r.GetStaleTargetsAsync(ExternalProvider.Imdb, It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(targets.ToList());
    }

    private void SetupUpsert(bool changed = true)
    {
        _repository
            .Setup(r => r.UpsertAsync(It.IsAny<long>(), ExternalProvider.Imdb, It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(changed);
    }

    private void SetupDataset(params (string ImdbId, decimal Score, int VoteCount)[] ratings)
    {
        var dictionary = ratings.ToDictionary(
            r => r.ImdbId,
            r => new ReviewScoreFetchResult(r.Score, r.VoteCount),
            StringComparer.OrdinalIgnoreCase);

        _datasetClient
            .Setup(c => c.GetRatingsAsync(It.IsAny<IReadOnlySet<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dictionary);
    }

    [Fact]
    public async Task 対象が0件のときデータセットを取得しない()
    {
        SetupTargets();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.Provider.Should().Be(ExternalProvider.Imdb);
        result.Value.TargetCount.Should().Be(0);
        _datasetClient.Verify(c => c.GetRatingsAsync(It.IsAny<IReadOnlySet<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task データセットの取得は1周期につき1回だけ行う()
    {
        // 1 件ごとに API を呼ぶ TMDB と異なり、ダウンロードは 1 回にまとめる
        SetupTargets(
            new ReviewScoreTarget(1, "tt0111161"),
            new ReviewScoreTarget(2, "tt0137523"),
            new ReviewScoreTarget(3, "tt0068646"));
        SetupDataset(("tt0111161", 9.3m, 2845123), ("tt0137523", 8.8m, 2360000), ("tt0068646", 9.2m, 1950000));
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.SuccessCount.Should().Be(3);
        _datasetClient.Verify(c => c.GetRatingsAsync(It.IsAny<IReadOnlySet<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task 取得成功でIMDbのスコアと投票数が保存される()
    {
        SetupTargets(new ReviewScoreTarget(1, "tt0111161"));
        SetupDataset(("tt0111161", 9.3m, 2845123));
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(1);
        _repository.Verify(
            r => r.UpsertAsync(1, ExternalProvider.Imdb, 9.3m, 2845123, Now.UtcDateTime, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task 対象のIMDbIDだけをデータセットへ問い合わせる()
    {
        SetupTargets(new ReviewScoreTarget(1, "tt0111161"), new ReviewScoreTarget(2, "tt0137523"));
        SetupDataset(("tt0111161", 9.3m, 2845123), ("tt0137523", 8.8m, 2360000));
        SetupUpsert();
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _datasetClient.Verify(
            c => c.GetRatingsAsync(
                It.Is<IReadOnlySet<string>>(ids =>
                    ids.Count == 2 && ids.Contains("tt0111161") && ids.Contains("tt0137523")),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task データセットに無い作品は評価なしとして保存する()
    {
        // title.ratings には評価が 1 件もない作品は収録されないため、毎回再取得しないよう行を保存する
        SetupTargets(new ReviewScoreTarget(1, "tt5555555"));
        SetupDataset();
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(1);
        _repository.Verify(
            r => r.UpsertAsync(1, ExternalProvider.Imdb, 0m, 0, Now.UtcDateTime, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task データセットを取得できないときは何も保存せず失敗を返す()
    {
        // 部分的な結果で既存スコアを「評価なし」に上書きしないこと
        SetupTargets(new ReviewScoreTarget(1, "tt0111161"), new ReviewScoreTarget(2, "tt0137523"));
        _datasetClient
            .Setup(c => c.GetRatingsAsync(It.IsAny<IReadOnlySet<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyDictionary<string, ReviewScoreFetchResult>?)null);
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeFalse();
        _repository.Verify(
            r => r.UpsertAsync(It.IsAny<long>(), It.IsAny<ExternalProvider>(), It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task IMDbIDの大文字小文字が異なっても照合できる()
    {
        SetupTargets(new ReviewScoreTarget(1, "TT0111161"));
        SetupDataset(("tt0111161", 9.3m, 2845123));
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(1);
        _repository.Verify(
            r => r.UpsertAsync(1, ExternalProvider.Imdb, 9.3m, 2845123, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task 値が変化した映画のみキャッシュを無効化する()
    {
        SetupTargets(new ReviewScoreTarget(1, "tt1"), new ReviewScoreTarget(2, "tt2"));
        SetupDataset(("tt1", 8.0m, 100), ("tt2", 7.0m, 50));
        _repository
            .Setup(r => r.UpsertAsync(1, ExternalProvider.Imdb, It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _repository
            .Setup(r => r.UpsertAsync(2, ExternalProvider.Imdb, It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.UpdatedCount.Should().Be(1);
        _cache.Verify(c => c.InvalidateAsync(1L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
        _cache.Verify(c => c.InvalidateAsync(2L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Never);
    }

    [Fact]
    public async Task 範囲外のスコアは保存しない()
    {
        SetupTargets(new ReviewScoreTarget(1, "tt1"));
        SetupDataset(("tt1", 10.5m, 100));
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(0);
        result.Value.FailureCount.Should().Be(1);
        _repository.Verify(
            r => r.UpsertAsync(It.IsAny<long>(), It.IsAny<ExternalProvider>(), It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task 対象抽出のしきい値は取り込み周期から算出される()
    {
        // 取り込み周期の扱いは TMDB と同一仕様
        SetupTargets();
        var options = new ImdbReviewScoreOptions
        {
            PollingInterval = TimeSpan.FromDays(7),
            MaxMoviesPerRun = 500
        };
        var service = CreateService(options);

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Verify(
            r => r.GetStaleTargetsAsync(ExternalProvider.Imdb, Now.UtcDateTime.AddDays(-7), 500, It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
