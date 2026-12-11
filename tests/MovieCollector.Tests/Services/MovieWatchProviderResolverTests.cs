using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieCollector.Tests.Services;

public class MovieWatchProviderResolverTests
{
    private const string ImageBaseUrl = "https://image.tmdb.org/t/p/original";

    private static MovieWatchProviderResolver CreateResolver(string? imageBaseUrl = ImageBaseUrl)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Tmdb:ImageBaseUrl"] = imageBaseUrl })
            .Build();

        return new MovieWatchProviderResolver(configuration);
    }

    private static MovieWatchProvider CreateProvider(
        string offerType,
        int providerId,
        string name = "サービス",
        string? logoPath = "/logo.jpg",
        int displayPriority = 0)
        => new()
        {
            OfferType = offerType,
            TmdbProviderId = providerId,
            ProviderName = name,
            LogoPath = logoPath,
            DisplayPriority = displayPriority,
        };

    private static Movie CreateMovie(params MovieWatchProvider[] providers)
        => new() { Title = "テスト", OriginalTitle = "Test", WatchProviders = providers.ToList() };

    [Fact]
    public void グループが既定の順序で並ぶ()
    {
        // 応答順に依存せず、追加費用の小さい順（flatrate → free → ads → rent → buy）になること
        var movie = CreateMovie(
            CreateProvider("buy", 10),
            CreateProvider("ads", 20),
            CreateProvider("flatrate", 8),
            CreateProvider("rent", 10),
            CreateProvider("free", 30));

        var (groups, _) = CreateResolver().Resolve(movie);

        groups.Select(g => g.OfferType).Should()
            .Equal("flatrate", "free", "ads", "rent", "buy");
        groups.Select(g => g.Label).Should()
            .Equal("定額見放題", "無料", "広告付き無料", "レンタル", "購入");
    }

    [Fact]
    public void 該当のない提供形態のグループは生成されない()
    {
        var movie = CreateMovie(CreateProvider("flatrate", 8));

        var (groups, _) = CreateResolver().Resolve(movie);

        groups.Should().ContainSingle();
        groups[0].OfferType.Should().Be("flatrate");
    }

    [Fact]
    public void 未知の提供形態は末尾にキー名の昇順で並びラベルはキー名になる()
    {
        var movie = CreateMovie(
            CreateProvider("zz_unknown", 1),
            CreateProvider("flatrate_and_buy", 2),
            CreateProvider("buy", 3));

        var (groups, _) = CreateResolver().Resolve(movie);

        groups.Select(g => g.OfferType).Should().Equal("buy", "flatrate_and_buy", "zz_unknown");
        groups[1].Label.Should().Be("flatrate_and_buy");
        groups[2].Label.Should().Be("zz_unknown");
    }

    [Fact]
    public void グループ内は表示順の昇順さらにプロバイダーIDの昇順で並ぶ()
    {
        var movie = CreateMovie(
            CreateProvider("flatrate", 84, displayPriority: 6),
            CreateProvider("flatrate", 15, displayPriority: 0),
            CreateProvider("flatrate", 8, displayPriority: 0));

        var (groups, _) = CreateResolver().Resolve(movie);

        groups[0].Providers.Select(p => p.ProviderId).Should().Equal(8, 15, 84);
    }

    [Fact]
    public void 同一サービスの複数提供形態はそれぞれのグループに現れる()
    {
        var movie = CreateMovie(
            CreateProvider("rent", 10, "Amazon Video"),
            CreateProvider("buy", 10, "Amazon Video"));

        var (groups, _) = CreateResolver().Resolve(movie);

        groups.Select(g => g.OfferType).Should().Equal("rent", "buy");
        groups.Should().OnlyContain(g => g.Providers.Count == 1 && g.Providers[0].ProviderId == 10);
    }

    [Fact]
    public void ロゴパスが未取得ならロゴURLもnullになる()
    {
        var movie = CreateMovie(CreateProvider("flatrate", 8, logoPath: null));

        var (groups, _) = CreateResolver().Resolve(movie);

        groups[0].Providers[0].LogoUrl.Should().BeNull();
    }

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/original", "/logo.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original/", "/logo.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original", "logo.jpg")]
    [InlineData("https://image.tmdb.org/t/p/original/", "logo.jpg")]
    public void ベースURLとロゴパスの連結でスラッシュが重複しない(string baseUrl, string logoPath)
    {
        var movie = CreateMovie(CreateProvider("flatrate", 8, logoPath: logoPath));

        var (groups, _) = CreateResolver(baseUrl).Resolve(movie);

        groups[0].Providers[0].LogoUrl.Should().Be("https://image.tmdb.org/t/p/original/logo.jpg");
    }

    [Fact]
    public void ベースURLが未設定なら既定値が使われる()
    {
        var movie = CreateMovie(CreateProvider("flatrate", 8, logoPath: "/logo.jpg"));

        var (groups, _) = CreateResolver(imageBaseUrl: null).Resolve(movie);

        groups[0].Providers[0].LogoUrl.Should().Be($"{MovieWatchProviderResolver.DefaultImageBaseUrl}/logo.jpg");
    }

    [Fact]
    public void 配信情報が未取得なら空リストとnullを返す()
    {
        var movie = new Movie { Title = "テスト", OriginalTitle = "Test" };

        var (groups, watchPageUrl) = CreateResolver().Resolve(movie);

        groups.Should().BeEmpty();
        watchPageUrl.Should().BeNull();
    }

    [Fact]
    public void 状態行の視聴ページURLがそのまま返る()
    {
        var movie = CreateMovie(CreateProvider("flatrate", 8));
        movie.WatchProviderState = new MovieWatchProviderState
        {
            AttemptedAt = DateTime.UtcNow,
            FetchedAt = DateTime.UtcNow,
            WatchPageUrl = "https://www.themoviedb.org/movie/550/watch?locale=JP",
        };

        var (_, watchPageUrl) = CreateResolver().Resolve(movie);

        watchPageUrl.Should().Be("https://www.themoviedb.org/movie/550/watch?locale=JP");
    }
}
