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

public class WikidataLinkSyncServiceTests
{
    private readonly Mock<IExternalLinkRepository> _repository = new();
    private readonly Mock<IWikidataSparqlClient> _client = new();
    private readonly Mock<IMovieCacheService> _movieCache = new();
    private readonly Mock<IPersonCacheService> _personCache = new();

    private WikidataLinkSyncService CreateService(WikidataLinkOptions? options = null)
    {
        _movieCache.Setup(c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(Task.CompletedTask);
        _personCache.Setup(c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(Task.CompletedTask);

        return new WikidataLinkSyncService(
            NullLogger<WikidataLinkSyncService>.Instance,
            _repository.Object,
            _client.Object,
            _movieCache.Object,
            _personCache.Object,
            Options.Create(options ?? new WikidataLinkOptions { RequestDelayMilliseconds = 0 }));
    }

    private void SetupTargets(
        IReadOnlyList<WikidataLinkTarget>? movies = null,
        IReadOnlyList<WikidataLinkTarget>? persons = null)
    {
        _repository
            .Setup(r => r.GetUnresolvedTargetsAsync(WikidataTargetKind.Movie, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((movies ?? Array.Empty<WikidataLinkTarget>()).ToList());
        _repository
            .Setup(r => r.GetUnresolvedTargetsAsync(WikidataTargetKind.Person, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((persons ?? Array.Empty<WikidataLinkTarget>()).ToList());
    }

    private void SetupUpsert(int savedCount = 1)
    {
        _repository
            .Setup(r => r.UpsertLinksAsync(
                It.IsAny<WikidataTargetKind>(),
                It.IsAny<long>(),
                It.IsAny<IReadOnlyList<ResolvedExternalLink>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExternalLinkUpsertResult(savedCount, Array.Empty<ExternalServiceId>()));
    }

    private static WikidataLookupResult CreateLookup(string imdbId, params ResolvedExternalLink[] links)
        => new(imdbId, links.Length > 0
            ? links
            : new[] { new ResolvedExternalLink(ExternalProvider.Wikidata, "Q1", "https://www.wikidata.org/wiki/Q1") });

    [Fact]
    public async Task SyncAsync_は対象がない場合に問い合わせを行わない()
    {
        SetupTargets();
        var service = CreateService();

        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.IsSuccessful.Should().BeTrue();
        result.Value.TargetCount.Should().Be(0);
        _client.Verify(
            c => c.LookupAsync(It.IsAny<WikidataTargetKind>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SyncAsync_は解決できたリンクを保存する()
    {
        SetupTargets(movies: new[] { new WikidataLinkTarget(10, "tt0111161") });
        SetupUpsert(savedCount: 3);

        var links = new[]
        {
            new ResolvedExternalLink(ExternalProvider.Wikidata, "Q172241", "https://www.wikidata.org/wiki/Q172241"),
            new ResolvedExternalLink(ExternalProvider.Wikipedia, "ショーシャンクの空に", "https://ja.wikipedia.org/wiki/x"),
            new ResolvedExternalLink(ExternalProvider.Allcinema, "10909", "https://www.allcinema.net/cinema/10909")
        };

        _client
            .Setup(c => c.LookupAsync(WikidataTargetKind.Movie, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new WikidataLookupResult("tt0111161", links) });

        var service = CreateService();
        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.ResolvedCount.Should().Be(1);
        result.Value.SavedLinkCount.Should().Be(3);
        _repository.Verify(
            r => r.UpsertLinksAsync(WikidataTargetKind.Movie, 10, links, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SyncAsync_は対象をバッチサイズごとに分割して問い合わせる()
    {
        var targets = Enumerable.Range(1, 5)
            .Select(i => new WikidataLinkTarget(i, $"tt000000{i}"))
            .ToArray();

        SetupTargets(movies: targets);
        SetupUpsert();
        _client
            .Setup(c => c.LookupAsync(WikidataTargetKind.Movie, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WikidataLookupResult>());

        var service = CreateService(new WikidataLinkOptions { BatchSize = 2, RequestDelayMilliseconds = 0 });
        await service.SyncAsync(TestContext.Current.CancellationToken);

        // 5 件をバッチサイズ 2 で分割すると 3 回
        _client.Verify(
            c => c.LookupAsync(WikidataTargetKind.Movie, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    [Fact]
    public async Task SyncAsync_は問い合わせに失敗したバッチを失敗件数に数え保存しない()
    {
        SetupTargets(movies: new[] { new WikidataLinkTarget(10, "tt0111161") });
        SetupUpsert();
        _client
            .Setup(c => c.LookupAsync(WikidataTargetKind.Movie, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<WikidataLookupResult>?)null);

        var service = CreateService();
        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.FailedBatchCount.Should().Be(1);
        result.Value.ResolvedCount.Should().Be(0);
        _repository.Verify(
            r => r.UpsertLinksAsync(
                It.IsAny<WikidataTargetKind>(),
                It.IsAny<long>(),
                It.IsAny<IReadOnlyList<ResolvedExternalLink>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SyncAsync_はリンクが増えた人物の詳細キャッシュを無効化する()
    {
        SetupTargets(persons: new[] { new WikidataLinkTarget(20, "nm0000151") });
        SetupUpsert(savedCount: 1);
        _client
            .Setup(c => c.LookupAsync(WikidataTargetKind.Person, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { CreateLookup("nm0000151") });

        var service = CreateService();
        var result = await service.SyncAsync(TestContext.Current.CancellationToken);

        result.Value.ResolvedCount.Should().Be(1);
        _personCache.Verify(c => c.InvalidateAsync(20, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
        // 人物の更新で映画詳細キャッシュには触れない
        _movieCache.Verify(
            c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()),
            Times.Never);
    }

    [Fact]
    public async Task SyncAsync_はリンクが増えた映画の詳細キャッシュを無効化する()
    {
        SetupTargets(movies: new[] { new WikidataLinkTarget(10, "tt0111161") });
        SetupUpsert(savedCount: 1);
        _client
            .Setup(c => c.LookupAsync(WikidataTargetKind.Movie, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { CreateLookup("tt0111161") });

        var service = CreateService();
        await service.SyncAsync(TestContext.Current.CancellationToken);

        _movieCache.Verify(c => c.InvalidateAsync(10, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task SyncAsync_は保存対象がない場合に映画詳細キャッシュを無効化しない()
    {
        SetupTargets(movies: new[] { new WikidataLinkTarget(10, "tt0111161") });
        SetupUpsert(savedCount: 0);
        _client
            .Setup(c => c.LookupAsync(WikidataTargetKind.Movie, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { CreateLookup("tt0111161") });

        var service = CreateService();
        await service.SyncAsync(TestContext.Current.CancellationToken);

        _movieCache.Verify(
            c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()),
            Times.Never);
    }
}
