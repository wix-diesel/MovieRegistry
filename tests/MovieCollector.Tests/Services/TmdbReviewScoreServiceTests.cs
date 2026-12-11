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

public class TmdbReviewScoreServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 15, 0, 0, 0, TimeSpan.Zero);

    /// <summary>テスト用の固定時刻プロバイダー（必要に応じて時刻を進められる）</summary>
    private sealed class TestTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;
        private readonly TimeSpan _advancePerRead;

        public TestTimeProvider(DateTimeOffset utcNow, TimeSpan? advancePerRead = null)
        {
            _utcNow = utcNow;
            _advancePerRead = advancePerRead ?? TimeSpan.Zero;
        }

        public override DateTimeOffset GetUtcNow()
        {
            var current = _utcNow;
            _utcNow += _advancePerRead;
            return current;
        }
    }

    private readonly Mock<IMovieReviewScoreRepository> _repository = new();
    private readonly Mock<ITmdbReviewScoreApiClient> _apiClient = new();
    private readonly Mock<IMovieCacheService> _cache = new();

    private TmdbReviewScoreService CreateService(
        TmdbReviewScoreOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _cache.Setup(c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(Task.CompletedTask);

        return new TmdbReviewScoreService(
            NullLogger<TmdbReviewScoreService>.Instance,
            _repository.Object,
            _apiClient.Object,
            _cache.Object,
            Options.Create(options ?? new TmdbReviewScoreOptions { RequestDelayMilliseconds = 0 }),
            timeProvider ?? new TestTimeProvider(Now));
    }

    private void SetupTargets(params ReviewScoreTarget[] targets)
    {
        _repository
            .Setup(r => r.GetStaleTargetsAsync(ExternalProvider.Tmdb, It.IsAny<DateTime>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(targets.ToList());
    }

    private void SetupUpsert(bool changed = true)
    {
        _repository
            .Setup(r => r.UpsertAsync(It.IsAny<long>(), ExternalProvider.Tmdb, It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(changed);
    }

    private void SetupApiResponse(string tmdbId, decimal voteAverage, int voteCount)
    {
        _apiClient
            .Setup(c => c.GetReviewScoreAsync(tmdbId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TmdbReviewScoreResponse { VoteAverage = voteAverage, VoteCount = voteCount });
    }

    [Fact]
    public async Task 対象が0件のときTMDBを呼ばない()
    {
        SetupTargets();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.TargetCount.Should().Be(0);
        _apiClient.Verify(c => c.GetReviewScoreAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task 取得成功でスコアと投票数と取得日時が保存される()
    {
        SetupTargets(new ReviewScoreTarget(1, "550"));
        SetupApiResponse("550", 8.44m, 30234);
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.SuccessCount.Should().Be(1);
        _repository.Verify(
            r => r.UpsertAsync(1, ExternalProvider.Tmdb, 8.44m, 30234, Now.UtcDateTime, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task 投票数0でも行は保存される()
    {
        // 投票数 0 は「評価なし」だが行は保存し、DTO 公開時に null へ落とす
        SetupTargets(new ReviewScoreTarget(1, "550"));
        SetupApiResponse("550", 0m, 0);
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(1);
        _repository.Verify(
            r => r.UpsertAsync(1, ExternalProvider.Tmdb, 0m, 0, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(-0.1, 100)]
    [InlineData(10.1, 100)]
    [InlineData(8.0, -1)]
    public async Task 範囲外のスコアと負の投票数は保存しない(double voteAverage, int voteCount)
    {
        SetupTargets(new ReviewScoreTarget(1, "550"));
        SetupApiResponse("550", (decimal)voteAverage, voteCount);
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
    public async Task 取得失敗のときは既存値を保持し取得日時を更新しない()
    {
        SetupTargets(new ReviewScoreTarget(1, "550"));
        _apiClient
            .Setup(c => c.GetReviewScoreAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync((TmdbReviewScoreResponse?)null);
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.FailureCount.Should().Be(1);
        _repository.Verify(
            r => r.UpsertAsync(It.IsAny<long>(), It.IsAny<ExternalProvider>(), It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task 一件の失敗で処理を中断せず残りを継続する()
    {
        SetupTargets(new ReviewScoreTarget(1, "1"), new ReviewScoreTarget(2, "2"), new ReviewScoreTarget(3, "3"));
        _apiClient
            .Setup(c => c.GetReviewScoreAsync("1", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("network down"));
        SetupApiResponse("2", 7.5m, 100);
        SetupApiResponse("3", 8.5m, 200);
        SetupUpsert();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.SuccessCount.Should().Be(2);
        result.Value.FailureCount.Should().Be(1);
    }

    [Fact]
    public async Task 認証エラーのときは周期を中止する()
    {
        SetupTargets(new ReviewScoreTarget(1, "1"), new ReviewScoreTarget(2, "2"));
        _apiClient
            .Setup(c => c.GetReviewScoreAsync("1", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TmdbAuthenticationException("invalid api key"));
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<TmdbAuthenticationException>();
        // 2 件目は呼ばれない
        _apiClient.Verify(c => c.GetReviewScoreAsync("2", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task 値が変化した映画のみキャッシュを無効化する()
    {
        SetupTargets(new ReviewScoreTarget(1, "1"), new ReviewScoreTarget(2, "2"));
        SetupApiResponse("1", 8.0m, 100);
        SetupApiResponse("2", 7.0m, 50);
        _repository
            .Setup(r => r.UpsertAsync(1, ExternalProvider.Tmdb, It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _repository
            .Setup(r => r.UpsertAsync(2, ExternalProvider.Tmdb, It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(2);
        result.Value.UpdatedCount.Should().Be(1);
        _cache.Verify(c => c.InvalidateAsync(1L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
        _cache.Verify(c => c.InvalidateAsync(2L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Never);
    }

    [Fact]
    public async Task 件数上限はリポジトリへ渡される()
    {
        SetupTargets();
        var options = new TmdbReviewScoreOptions { MaxMoviesPerRun = 5, RequestDelayMilliseconds = 0 };
        var service = CreateService(options);

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Verify(
            r => r.GetStaleTargetsAsync(ExternalProvider.Tmdb, It.IsAny<DateTime>(), 5, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task 時間上限に達したら打ち切り処理済み分は保存される()
    {
        SetupTargets(new ReviewScoreTarget(1, "1"), new ReviewScoreTarget(2, "2"), new ReviewScoreTarget(3, "3"));
        SetupApiResponse("1", 8.0m, 100);
        SetupApiResponse("2", 7.0m, 50);
        SetupApiResponse("3", 6.0m, 20);
        SetupUpsert();

        // 実行時間上限を 0 に近づけ、1 件処理した時点で打ち切られるようにする
        var options = new TmdbReviewScoreOptions
        {
            MaxRunDuration = TimeSpan.FromTicks(1),
            RequestDelayMilliseconds = 0
        };
        var service = CreateService(options);

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.TargetCount.Should().Be(3);
        // 打ち切られても、それまでに処理した分の結果は残る
        (result.Value.SuccessCount + result.Value.FailureCount).Should().BeLessThan(3);
    }

    [Fact]
    public async Task キャンセルされたときはそれまでの保存が残る()
    {
        using var cts = new CancellationTokenSource();
        SetupTargets(new ReviewScoreTarget(1, "1"), new ReviewScoreTarget(2, "2"));
        _apiClient
            .Setup(c => c.GetReviewScoreAsync("1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TmdbReviewScoreResponse { VoteAverage = 8.0m, VoteCount = 100 })
            .Callback(() => cts.Cancel());
        SetupUpsert();
        var service = CreateService();

        // Act & Assert: キャンセルは例外として伝播する
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SyncAsync(cts.Token));

        // 1 件目の保存は完了しており、2 件目は取得されない
        _repository.Verify(
            r => r.UpsertAsync(1, ExternalProvider.Tmdb, 8.0m, 100, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _apiClient.Verify(c => c.GetReviewScoreAsync("2", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task 全件失敗しても保存済みスコアは削除されない()
    {
        SetupTargets(new ReviewScoreTarget(1, "1"), new ReviewScoreTarget(2, "2"));
        _apiClient
            .Setup(c => c.GetReviewScoreAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TmdbReviewScoreResponse?)null);
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.FailureCount.Should().Be(2);
        // 書き込みも削除も発生しない
        _repository.Verify(
            r => r.UpsertAsync(It.IsAny<long>(), It.IsAny<ExternalProvider>(), It.IsAny<decimal>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task 対象抽出のしきい値は取り込み周期から算出される()
    {
        SetupTargets();
        var options = new TmdbReviewScoreOptions
        {
            PollingInterval = TimeSpan.FromDays(7),
            RequestDelayMilliseconds = 0
        };
        var service = CreateService(options);

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Verify(
            r => r.GetStaleTargetsAsync(ExternalProvider.Tmdb, Now.UtcDateTime.AddDays(-7), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
