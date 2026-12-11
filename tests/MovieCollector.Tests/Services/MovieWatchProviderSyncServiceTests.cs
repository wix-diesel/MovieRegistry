using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieCollector.Tests.Services;

public class MovieWatchProviderSyncServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 16, 0, 0, 0, TimeSpan.Zero);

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

    /// <summary>
    /// 保存内容を検証しやすくするための、メモリ上のリポジトリ実装。
    /// 「取得失敗」と「配信 0 件」の区別を、実際の保存規則と同じ形で再現する。
    /// </summary>
    private sealed class FakeRepository : IMovieWatchProviderRepository
    {
        public List<WatchProviderTarget> Targets { get; } = new();
        public Dictionary<long, List<WatchProviderOffer>> Providers { get; } = new();
        public Dictionary<long, MovieWatchProviderState> States { get; } = new();
        public List<long> ProcessedOrder { get; } = new();
        public Func<long, bool>? ChangedOverride { get; set; }

        public Task<List<WatchProviderTarget>> GetStaleTargetsAsync(DateTime threshold, int limit, CancellationToken cancellationToken)
            => Task.FromResult(Targets.Take(limit).ToList());

        public Task<WatchProviderTarget?> GetTargetAsync(long movieId, CancellationToken cancellationToken)
            => Task.FromResult(Targets.FirstOrDefault(t => t.MovieId == movieId));

        public Task<bool> ReplaceAsync(
            long movieId,
            IReadOnlyList<WatchProviderOffer> offers,
            string? watchPageUrl,
            DateTime fetchedAt,
            CancellationToken cancellationToken)
        {
            ProcessedOrder.Add(movieId);

            var previous = Providers.TryGetValue(movieId, out var existing) ? existing : new List<WatchProviderOffer>();
            var previousUrl = States.TryGetValue(movieId, out var previousState) ? previousState.WatchPageUrl : null;
            var changed = ChangedOverride?.Invoke(movieId)
                ?? (!previous.SequenceEqual(offers) || previousUrl != watchPageUrl);

            Providers[movieId] = offers.ToList();
            States[movieId] = new MovieWatchProviderState
            {
                MovieId = movieId,
                FetchedAt = fetchedAt,
                AttemptedAt = fetchedAt,
                WatchPageUrl = watchPageUrl,
            };

            return Task.FromResult(changed);
        }

        public Task MarkAttemptedAsync(long movieId, DateTime attemptedAt, CancellationToken cancellationToken)
        {
            ProcessedOrder.Add(movieId);

            if (States.TryGetValue(movieId, out var state))
            {
                state.AttemptedAt = attemptedAt;
            }
            else
            {
                States[movieId] = new MovieWatchProviderState { MovieId = movieId, AttemptedAt = attemptedAt };
            }

            return Task.CompletedTask;
        }
    }

    private readonly FakeRepository _repository = new();
    private readonly Mock<IMovieWatchProviderApiClient> _apiClient = new();
    private readonly Mock<IMovieCacheService> _cache = new();
    private readonly Mock<ILogger<MovieWatchProviderSyncService>> _logger = new();

    private MovieWatchProviderSyncService CreateService(
        MovieWatchProviderOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _cache.Setup(c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(Task.CompletedTask);

        return new MovieWatchProviderSyncService(
            _logger.Object,
            _repository,
            _apiClient.Object,
            _cache.Object,
            Options.Create(options ?? new MovieWatchProviderOptions { RequestDelayMilliseconds = 0 }),
            timeProvider ?? new TestTimeProvider(Now));
    }

    private void SetupTargets(params (long MovieId, string ExternalId)[] targets)
    {
        foreach (var (movieId, externalId) in targets)
        {
            _repository.Targets.Add(new WatchProviderTarget(movieId, externalId));
        }
    }

    private void SetupApiResponse(string tmdbId, WatchProviderFetchResult? result)
    {
        _apiClient
            .Setup(c => c.GetWatchProvidersAsync(tmdbId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
    }

    private static WatchProviderOffer Offer(
        string offerType,
        int providerId,
        string name = "Netflix",
        string? logoPath = "/logo.jpg",
        int displayPriority = 0)
        => new(offerType, providerId, name, logoPath, displayPriority);

    private static readonly string WatchPageUrl = "https://www.themoviedb.org/movie/550/watch?locale=JP";

    [Fact]
    public async Task 対象が0件のときTMDBを呼ばない()
    {
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.TargetCount.Should().Be(0);
        _apiClient.Verify(c => c.GetWatchProvidersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task 取得成功で配信情報と両日時と視聴ページURLを保存する()
    {
        SetupTargets((1, "550"));
        SetupApiResponse("550", new WatchProviderFetchResult(WatchPageUrl, new[] { Offer("flatrate", 8) }));
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(1);
        _repository.Providers[1].Should().ContainSingle();
        _repository.States[1].FetchedAt.Should().Be(Now.UtcDateTime);
        _repository.States[1].AttemptedAt.Should().Be(Now.UtcDateTime);
        _repository.States[1].WatchPageUrl.Should().Be(WatchPageUrl);
    }

    [Fact]
    public async Task 取得成功で配信0件なら空に置き換えて両日時を更新する()
    {
        // 「取得成功・配信 0 件」は失敗ではない。既存の配信情報は消える
        SetupTargets((1, "550"));
        _repository.Providers[1] = new List<WatchProviderOffer> { Offer("flatrate", 8) };
        SetupApiResponse("550", new WatchProviderFetchResult(null, Array.Empty<WatchProviderOffer>()));
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.SuccessCount.Should().Be(1);
        result.Value.FailureCount.Should().Be(0);
        _repository.Providers[1].Should().BeEmpty();
        _repository.States[1].FetchedAt.Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public async Task 取得失敗なら配信情報と最終取得日時を保持し最終試行日時のみ更新する()
    {
        SetupTargets((1, "550"));
        _repository.Providers[1] = new List<WatchProviderOffer> { Offer("flatrate", 8) };
        _repository.States[1] = new MovieWatchProviderState
        {
            MovieId = 1,
            FetchedAt = Now.UtcDateTime.AddDays(-40),
            AttemptedAt = Now.UtcDateTime.AddDays(-40),
            WatchPageUrl = WatchPageUrl,
        };
        SetupApiResponse("550", null);
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.FailureCount.Should().Be(1);
        result.Value.SuccessCount.Should().Be(0);
        _repository.Providers[1].Should().ContainSingle();
        _repository.States[1].FetchedAt.Should().Be(Now.UtcDateTime.AddDays(-40));
        _repository.States[1].AttemptedAt.Should().Be(Now.UtcDateTime);
        _repository.States[1].WatchPageUrl.Should().Be(WatchPageUrl);
    }

    [Fact]
    public async Task 一件の失敗で処理を中断せず残りを継続する()
    {
        SetupTargets((1, "550"), (2, "551"));
        _apiClient
            .Setup(c => c.GetWatchProvidersAsync("550", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("通信エラー"));
        SetupApiResponse("551", new WatchProviderFetchResult(null, new[] { Offer("rent", 10) }));
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.FailureCount.Should().Be(1);
        result.Value.SuccessCount.Should().Be(1);
        _repository.Providers.Should().ContainKey(2);
    }

    [Fact]
    public async Task 全置換で応答から消えた配信サービスが残らない()
    {
        SetupTargets((1, "550"));
        _repository.Providers[1] = new List<WatchProviderOffer> { Offer("flatrate", 8, "Netflix"), Offer("flatrate", 84, "U-NEXT") };
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8, "Netflix") }));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Providers[1].Should().ContainSingle();
        _repository.Providers[1][0].TmdbProviderId.Should().Be(8);
    }

    [Fact]
    public async Task 同一サービスの複数提供形態は両方保存される()
    {
        SetupTargets((1, "550"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[]
        {
            Offer("rent", 10, "Amazon Video"),
            Offer("buy", 10, "Amazon Video"),
        }));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Providers[1].Should().HaveCount(2);
        _repository.Providers[1].Select(o => o.OfferType).Should().BeEquivalentTo(new[] { "rent", "buy" });
    }

    [Fact]
    public async Task 未知の提供形態キーも保存される()
    {
        SetupTargets((1, "550"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[] { Offer("flatrate_and_buy", 2, "その他") }));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Providers[1].Should().ContainSingle();
        _repository.Providers[1][0].OfferType.Should().Be("flatrate_and_buy");
    }

    [Fact]
    public async Task 名称や提供形態が空の要素はスキップし他の要素は保存する()
    {
        SetupTargets((1, "550"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[]
        {
            Offer("flatrate", 8, name: string.Empty),
            Offer(string.Empty, 9, "名前あり"),
            Offer("flatrate", 84, "U-NEXT"),
        }));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Providers[1].Should().ContainSingle();
        _repository.Providers[1][0].TmdbProviderId.Should().Be(84);
    }

    [Fact]
    public async Task 応答内で重複した提供形態とサービスの組み合わせは先頭のみ採用する()
    {
        SetupTargets((1, "550"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[]
        {
            Offer("flatrate", 8, "Netflix"),
            Offer("flatrate", 8, "Netflix（重複）"),
        }));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.Providers[1].Should().ContainSingle();
        _repository.Providers[1][0].ProviderName.Should().Be("Netflix");
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/watch")]
    [InlineData("not a url")]
    public async Task httpとhttps以外の視聴ページURLはnullとして保存する(string url)
    {
        SetupTargets((1, "550"));
        SetupApiResponse("550", new WatchProviderFetchResult(url, new[] { Offer("flatrate", 8) }));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.States[1].WatchPageUrl.Should().BeNull();
    }

    [Fact]
    public async Task 内容が変化した映画のみキャッシュを無効化する()
    {
        SetupTargets((1, "550"), (2, "551"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        SetupApiResponse("551", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        _repository.ChangedOverride = movieId => movieId == 1;
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.UpdatedCount.Should().Be(1);
        _cache.Verify(c => c.InvalidateAsync(1, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
        _cache.Verify(c => c.InvalidateAsync(2, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Never);
    }

    [Fact]
    public async Task 認証エラーでバッチ実行を中止する()
    {
        SetupTargets((1, "550"), (2, "551"));
        _apiClient
            .Setup(c => c.GetWatchProvidersAsync("550", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TmdbAuthenticationException("認証に失敗しました。"));
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeFalse();
        _apiClient.Verify(c => c.GetWatchProvidersAsync("551", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task 件数上限に達したら打ち切り処理済み分は保存される()
    {
        SetupTargets((1, "550"), (2, "551"), (3, "552"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        SetupApiResponse("551", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        var service = CreateService(new MovieWatchProviderOptions { MaxMoviesPerRun = 2, RequestDelayMilliseconds = 0 });

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.TargetCount.Should().Be(2);
        _repository.Providers.Keys.Should().BeEquivalentTo(new long[] { 1, 2 });
    }

    [Fact]
    public async Task 時間上限に達したら打ち切り処理済み分は保存される()
    {
        SetupTargets((1, "550"), (2, "551"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        SetupApiResponse("551", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        // 実行時間の上限を 0 に近づけると 1 件目の処理後に打ち切られる
        var service = CreateService(new MovieWatchProviderOptions
        {
            MaxRunDuration = TimeSpan.FromTicks(1),
            RequestDelayMilliseconds = 0,
        });

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.TargetCount.Should().Be(2);
        _repository.ProcessedOrder.Should().HaveCountLessThan(2);
    }

    [Fact]
    public async Task 対象はリポジトリが返した順に処理される()
    {
        // リポジトリは最終試行日時の昇順（未試行が先頭）で返す
        SetupTargets((3, "552"), (1, "550"), (2, "551"));
        SetupApiResponse("552", new WatchProviderFetchResult(null, Array.Empty<WatchProviderOffer>()));
        SetupApiResponse("550", new WatchProviderFetchResult(null, Array.Empty<WatchProviderOffer>()));
        SetupApiResponse("551", new WatchProviderFetchResult(null, Array.Empty<WatchProviderOffer>()));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        _repository.ProcessedOrder.Should().Equal(3, 1, 2);
    }

    [Fact]
    public async Task キャンセル時は中断された映画の最終試行日時を更新しない()
    {
        SetupTargets((1, "550"), (2, "551"));
        using var cts = new CancellationTokenSource();
        _apiClient
            .Setup(c => c.GetWatchProvidersAsync("550", It.IsAny<CancellationToken>()))
            .Callback(() => cts.Cancel())
            .ReturnsAsync(new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        var service = CreateService();

        var act = async () => await service.SyncAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _repository.States.Should().ContainKey(1);
        _repository.States.Should().NotContainKey(2);
    }

    [Fact]
    public async Task 開始と完了と件数がログに出力される()
    {
        SetupTargets((1, "550"));
        SetupApiResponse("550", new WatchProviderFetchResult(null, new[] { Offer("flatrate", 8) }));
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        VerifyInformationLogContains("配信情報の取り込みを開始します");
        VerifyInformationLogContains("配信情報の取り込みが完了しました");
    }

    [Fact]
    public async Task 対象がない場合はスキップのログを出力する()
    {
        var service = CreateService();

        await service.SyncAsync(TestContext.Current.CancellationToken);

        VerifyInformationLogContains("配信情報の取り込み対象がないためスキップしました");
    }

    [Fact]
    public async Task SyncMovieAsync_はTMDBの外部IDがない映画で取得を行わない()
    {
        var service = CreateService();

        var result = await service.SyncMovieAsync(99, TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.Should().BeFalse();
        _apiClient.Verify(c => c.GetWatchProvidersAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SyncMovieAsync_は1件だけ取得して保存する()
    {
        SetupTargets((1, "550"), (2, "551"));
        SetupApiResponse("550", new WatchProviderFetchResult(WatchPageUrl, new[] { Offer("flatrate", 8) }));
        var service = CreateService();

        var result = await service.SyncMovieAsync(1, TestContext.Current.CancellationToken);

        result.Value.Should().BeTrue();
        _repository.Providers.Keys.Should().Equal(1L);
        _apiClient.Verify(c => c.GetWatchProvidersAsync("551", It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SyncMovieAsync_は認証エラーを結果として返す()
    {
        SetupTargets((1, "550"));
        _apiClient
            .Setup(c => c.GetWatchProvidersAsync("550", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TmdbAuthenticationException("認証に失敗しました。"));
        var service = CreateService();

        var result = await service.SyncMovieAsync(1, TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeFalse();
    }

    private void VerifyInformationLogContains(string fragment)
    {
        _logger.Verify(
            l => l.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains(fragment)),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.AtLeastOnce);
    }
}
