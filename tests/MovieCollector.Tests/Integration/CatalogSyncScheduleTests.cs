using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Threading.Channels;
using DotNext;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MovieCollector.Shared.DTOs;
using MovieRegistry.Catalog.API.Application.Background;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Cli;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>実際のカタログホストで同期の起動条件と保存済みの表示を検証する。</summary>
public sealed class CatalogSyncScheduleTests
{
    private static readonly string[] Sections = ["TmdbReviewScore", "ImdbReviewScore", "WikidataLink", "MovieWatchProvider"];

    /// <summary>各同期が設定どおり起動時に実行され、最初の周期では全種が実行される。</summary>
    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, false, true)]
    public async Task StartupSettingAppliesIndependentlyAndAllEnabledWorkersPoll(
        bool tmdb, bool imdb, bool wikidata, bool watch)
    {
        bool[] startup = [tmdb, imdb, wikidata, watch];
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new CatalogSyncFactory(startup);
        using var client = factory.CreateTestClient();
        var timers = new List<TimerCallback>();
        foreach (var _ in Sections)
        {
            timers.Add(await factory.Clock.Timers.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct));
        }

        Assert.Equal(startup.Select(value => value ? 1 : 0), Sections.Select(factory.Probe.Count));

        foreach (var tick in timers)
        {
            tick(null);
        }

        foreach (var _ in Sections)
        {
            await factory.Probe.Polls.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct);
        }

        foreach (var _ in startup.Where(value => value))
        {
            await factory.Probe.Polls.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct);
        }

        Assert.Equal(startup.Select(value => value ? 2 : 1), Sections.Select(factory.Probe.Count));
    }

    /// <summary>周期同期を無効にしても保存済みの評価・リンク・配信情報を取得でき、登録時のキューは処理される。</summary>
    [Fact]
    public async Task DisabledPollingPreservesStoredDetailsAndRegistrationFetch()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new CatalogSyncFactory([true, true, true, true], polling: false);
        using var client = factory.CreateTestClient("User");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        await db.Database.EnsureCreatedAsync(ct);
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var movie = new Movie { Title = "同期の検証", OriginalTitle = "Sync fixture" };
        db.AddRange(movie,
            new MovieReviewScore { Movie = movie, Provider = ExternalProvider.Tmdb, Score = 8, VoteCount = 10, FetchedAt = now },
            new MovieReviewScore { Movie = movie, Provider = ExternalProvider.Imdb, Score = 7, VoteCount = 20, FetchedAt = now },
            new ExternalServiceId { Movie = movie, Provider = ExternalProvider.Wikidata, ExternalId = "Q123" },
            new MovieWatchProvider { Movie = movie, OfferType = "flatrate", TmdbProviderId = 1, ProviderName = "Fixture" },
            new MovieWatchProviderState { Movie = movie, FetchedAt = now, AttemptedAt = now });
        await db.SaveChangesAsync(ct);

        var path = $"/api/v1/movies/{movie.Id}";
        var detail = await client.GetFromJsonAsync<MovieDetailDto>(path, ct);
        Assert.NotNull(detail);
        Assert.Equal(8m, detail.TmdbReviewScore);
        Assert.Equal(7m, detail.ImdbReviewScore);
        Assert.Contains(detail.ExternalIds, link => link.ExternalId == "Q123");
        var providers = await client.GetStringAsync($"{path}/watch-providers", ct);
        Assert.Contains("Fixture", providers);

        var workers = factory.Services.GetServices<IHostedService>().OfType<PollingBackgroundServiceBase>();
        foreach (var worker in workers)
        {
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }

        Assert.All(Sections, section => Assert.Equal(0, factory.Probe.Count(section)));
        Assert.False(factory.Clock.Timers.Reader.TryRead(out _));
        Assert.True(factory.Services.GetRequiredService<IMovieWatchProviderQueue>().TryEnqueue(movie.Id));
        Assert.Equal(movie.Id, await factory.Probe.Registered.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct));
    }

    /// <summary>単発ジョブは API の起動・周期設定に従わず、指定した同期だけを一度実行して終了する。</summary>
    [Theory]
    [InlineData("tmdb-review-score", "TmdbReviewScore")]
    [InlineData("imdb-review-score", "ImdbReviewScore")]
    [InlineData("wikidata-link", "WikidataLink")]
    [InlineData("watch-provider", "MovieWatchProvider")]
    public async Task SingleJobRunsOnlySelectedSync(string command, string selectedSection)
    {
        var probe = new SyncProbe();
        var clock = new ManualTimerClock();
        var settings = new Dictionary<string, string?> { ["Tmdb:ApiKey"] = "fixture-only" };
        foreach (var section in Sections)
        {
            settings[$"{section}:Enabled"] = "true";
            settings[$"{section}:PollingEnabled"] = "false";
            settings[$"{section}:RunOnStartup"] = "false";
        }

        var exitCode = await CatalogSyncJob.RunAsync([command], builder =>
        {
            builder.Configuration.AddInMemoryCollection(settings);
            ConfigureProbes(builder.Services, probe, clock);
        }).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(0, exitCode);
        Assert.Equal(Sections.Select(section => section == selectedSection ? 1 : 0), Sections.Select(probe.Count));
        Assert.False(clock.Timers.Reader.TryRead(out _));
        Assert.False(probe.Registered.Reader.TryRead(out _));
    }

    private static void ConfigureProbes(IServiceCollection services, SyncProbe probe, ManualTimerClock clock)
    {
        services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
        services.Replace(ServiceDescriptor.Singleton<ITmdbReviewScoreService>(new TmdbProbe(probe)));
        services.Replace(ServiceDescriptor.Singleton<IImdbReviewScoreService>(new ImdbProbe(probe)));
        services.Replace(ServiceDescriptor.Singleton<IWikidataLinkSyncService>(probe));
        services.Replace(ServiceDescriptor.Singleton<IMovieWatchProviderSyncService>(probe));
    }

    private sealed class CatalogSyncFactory(bool[] startup, bool polling = true) : MovieCollectorApiFactory
    {
        internal SyncProbe Probe { get; } = new();
        internal ManualTimerClock Clock { get; } = new();

        protected override bool StartCatalogBackgroundServices => true;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            var settings = new Dictionary<string, string?> { ["Tmdb:ApiKey"] = "fixture-only" };
            for (var i = 0; i < Sections.Length; i++)
            {
                settings[$"{Sections[i]}:PollingEnabled"] = polling.ToString();
                settings[$"{Sections[i]}:RunOnStartup"] = startup[i].ToString();
            }

            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings));
            builder.ConfigureServices(services => ConfigureProbes(services, Probe, Clock));
        }
    }

    private sealed class TmdbProbe(SyncProbe probe) : ITmdbReviewScoreService
    {
        /// <inheritdoc />
        public Task<Result<ReviewScoreSyncResultDto>> SyncAsync(CancellationToken cancellationToken)
            => probe.Record("TmdbReviewScore", new ReviewScoreSyncResultDto());
    }

    private sealed class ImdbProbe(SyncProbe probe) : IImdbReviewScoreService
    {
        /// <inheritdoc />
        public Task<Result<ReviewScoreSyncResultDto>> SyncAsync(CancellationToken cancellationToken)
            => probe.Record("ImdbReviewScore", new ReviewScoreSyncResultDto());
    }

    private sealed class SyncProbe : IWikidataLinkSyncService, IMovieWatchProviderSyncService
    {
        private readonly ConcurrentDictionary<string, int> _counts = new();
        internal Channel<string> Polls { get; } = Channel.CreateUnbounded<string>();
        internal Channel<long> Registered { get; } = Channel.CreateUnbounded<long>();
        internal int Count(string section) => _counts.GetValueOrDefault(section);

        internal Task<Result<T>> Record<T>(string section, T result)
        {
            _counts.AddOrUpdate(section, 1, (_, count) => count + 1);
            Polls.Writer.TryWrite(section);
            return Task.FromResult(new Result<T>(result));
        }

        Task<Result<WikidataLinkSyncResultDto>> IWikidataLinkSyncService.SyncAsync(CancellationToken cancellationToken)
            => Record("WikidataLink", new WikidataLinkSyncResultDto());

        Task<Result<WatchProviderSyncResultDto>> IMovieWatchProviderSyncService.SyncAsync(CancellationToken cancellationToken)
            => Record("MovieWatchProvider", new WatchProviderSyncResultDto());

        /// <inheritdoc />
        public Task<Result<bool>> SyncMovieAsync(long movieId, CancellationToken cancellationToken)
        {
            Registered.Writer.TryWrite(movieId);
            return Task.FromResult(new Result<bool>(true));
        }
    }

    private sealed class ManualTimerClock : TimeProvider
    {
        internal Channel<TimerCallback> Timers { get; } = Channel.CreateUnbounded<TimerCallback>();

        /// <inheritdoc />
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Timers.Writer.TryWrite(_ => callback(state));
            return new ManualTimer();
        }

        private sealed class ManualTimer : ITimer
        {
            /// <inheritdoc />
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            /// <inheritdoc />
            public void Dispose() { }
            /// <inheritdoc />
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
