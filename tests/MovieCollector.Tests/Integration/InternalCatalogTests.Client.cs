using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Moq;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.DTOs;
using MovieRegister.MovieRegisterApi;
using MovieRegister.Options;
using MovieRegister.Services;
using RegisterMovie = MovieRegister.MovieRegisterApi.Dto.MovieCreateDto;
using UpdateMovie = MovieRegister.MovieRegisterApi.Dto.MovieUpdateRequestDto;
using RegisterPerson = MovieRegister.MovieRegisterApi.Dto.PersonRegisterDto;
using RegisterExternalId = MovieRegister.MovieRegisterApi.Dto.ExternalServiceIdRegisterDto;
using RegisterImage = MovieRegister.MovieRegisterApi.Dto.RegisterImageDto;

namespace MovieCollector.Tests.Integration;

/// <summary>実際の Register クライアントから内部 API へ接続する結合テスト。</summary>
public sealed partial class InternalCatalogTests
{
    /// <summary>共通 DI と Bearer handler を経由し、参照・全マスタ登録・映画更新・画像登録を確認する。</summary>
    [Fact]
    public async Task RegisterClientCanUseInternalCatalogOverHttp()
    {
        var dispatcher = new Mock<IImageUploadDispatcher>(MockBehavior.Strict);
        dispatcher.Setup(value => value.StageAsync(It.IsAny<Stream>(), "image/png", It.IsAny<string>(),
            It.IsAny<long>(), It.IsAny<Image>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("https://images.example.test/generated.webp");
        using var host = CreateHost(services =>
        {
            services.RemoveAll<IImageUploadDispatcher>();
            services.AddSingleton(dispatcher.Object);
        });
        var services = ClientServices();
        var token = Token();
        var provider = new Mock<IEntraIdTokenProvider>();
        provider.Setup(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(token);
        services.AddKeyedSingleton<IEntraIdTokenProvider>("Catalog", provider.Object);
        services.AddHttpClient("Catalog").ConfigurePrimaryHttpMessageHandler(() => host.Factory.Server.CreateHandler());
        using var clientServices = services.BuildServiceProvider();
        var client = clientServices.GetRequiredService<IMovieRegisterApiClient>();

        Assert.Null(await client.GetMovieByExternalIdAsync("Tmdb", "575", Ct));
        Assert.Null(await client.GetMovieByIdAsync(long.MaxValue, Ct));
        var genre = await client.CreateGenreAsync("genre", Ct);
        Assert.Single(await client.CreateGenresAsync(["bulk-genre"], Ct));
        Assert.Equal(2, (await client.GetGenresAsync(Ct)).Count);
        var series = await client.CreateSeriesAsync(new SeriesDto { Name = "series", MovieCount = 999,
            Movies = [new MovieSummaryDto { Title = "送信しない" }] }, Ct);
        Assert.Single(await client.GetSeriesAsync(Ct));
        var company = await client.CreateProductionCompanyAsync("company", Ct);
        Assert.Single(await client.CreateProductionCompaniesAsync(["bulk-company"], Ct));
        Assert.Equal(2, (await client.GetProductionCompaniesAsync(Ct)).Count);
        var tag = await client.CreateTagAsync("tag", Ct);
        Assert.Single(await client.CreateTagsAsync(["bulk-tag"], Ct));
        Assert.Equal(2, (await client.GetTagsAsync(Ct)).Count);
        var person = await client.CreatePersonAsync(new RegisterPerson { Name = "person" }, Ct);
        Assert.Single(await client.CreatePersonsAsync([new RegisterPerson { Name = "bulk-person" }], Ct));
        Assert.Equal(Gender.Unknown, person.Gender);
        Assert.Equal(person.Id, (await client.SearchPersonAsync("person", Ct))!.Id);

        var movie = await client.CreateMovieAsync(new RegisterMovie
        {
            Title = "client-movie", GenreIds = [genre.Id], SeriesIds = [series.Id], TagIds = [tag.Id],
            ProductionCompanyIds = [company.Id], ExternalIds = [new RegisterExternalId { Provider = ExternalProvider.Tmdb, ExternalId = "575" }]
        }, Ct);
        Assert.Equal(movie.Id, (await client.GetMovieByExternalIdAsync("Tmdb", "575", Ct))!.Id);
        Assert.Equal(movie.Id, (await client.GetMovieByIdAsync(movie.Id, Ct))!.Id);
        Assert.Equal(movie.Id, Assert.Single((await client.SearchMoviesByTitleAsync("client-movie", Ct)).Results).Id);
        var updated = await client.UpdateMovieAsync(movie.Id, new UpdateMovie { Title = "updated-client-movie", Runtime = 95 }, Ct);
        Assert.Equal("updated-client-movie", updated.Title);
        Assert.Equal(95, updated.Runtime);

        var filled = await client.FillMissingMovieAsync(movie.Id, new UpdateMovie
        {
            Title = "別の邦題", Runtime = 100, Overview = "新しいあらすじ",
            ExternalIds = [new RegisterExternalId { Provider = ExternalProvider.Tmdb, ExternalId = "576" },
                new RegisterExternalId { Provider = ExternalProvider.Imdb, ExternalId = "tt1111111" }],
            Images = [new RegisterImage { Path = "https://image.tmdb.org/t/p/original/test.jpg", Description = "poster" }]
        }, Ct);
        Assert.Equal("updated-client-movie", filled.Title);
        Assert.Equal(95, filled.Runtime);
        Assert.Equal("新しいあらすじ", filled.Overview);
        Assert.Contains(filled.ExternalIds, id => id.Provider == ExternalProvider.Tmdb && id.ExternalId == "575");
        Assert.Contains(filled.ExternalIds, id => id.Provider == ExternalProvider.Imdb && id.ExternalId == "tt1111111");
        Assert.Single(filled.Images);
        var repeated = await client.FillMissingMovieAsync(movie.Id, new UpdateMovie
        {
            Title = "別の邦題", Overview = "上書きしないあらすじ",
            Images = [new RegisterImage { Path = "https://image.tmdb.org/t/p/original/other.jpg" }]
        }, Ct);
        Assert.Equal("新しいあらすじ", repeated.Overview);
        Assert.Equal(Assert.Single(filled.Images).Id, Assert.Single(repeated.Images).Id);

        byte[] image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a5l8AAAAASUVORK5CYII=");
        await client.UploadMovieImageAsync(movie.Id, image, "movie.png", "image/png", Ct);
        await client.UploadPersonImageAsync(person.Id, image, "person.png", "image/png", Ct);
        dispatcher.Verify(value => value.StageAsync(It.IsAny<Stream>(), "image/png", "movies",
            movie.Id, It.IsAny<Image>(), It.IsAny<CancellationToken>()), Times.Once);
        dispatcher.Verify(value => value.StageAsync(It.IsAny<Stream>(), "image/png", "persons",
            person.Id, It.IsAny<Image>(), It.IsAny<CancellationToken>()), Times.Once);
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal(3, await db.Images.CountAsync(Ct));
        Assert.Equal("updated-client-movie", (await db.Movies.SingleAsync(Ct)).Title);
        provider.Verify(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>()), Times.AtLeast(21));
    }

    /// <summary>複数の TMDB 人物 ID を照合し、旧データの名前照合では他の TMDB ID を持つ同姓同名の人物を除外する。</summary>
    [Fact]
    public async Task RegisterClientResolvesTmdbAndLegacyPersonIds()
    {
        using var host = CreateHost();
        var services = ClientServices();
        var provider = new Mock<IEntraIdTokenProvider>();
        provider.Setup(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Token());
        services.AddKeyedSingleton<IEntraIdTokenProvider>("Catalog", provider.Object);
        services.AddHttpClient("Catalog").ConfigurePrimaryHttpMessageHandler(() => host.Factory.Server.CreateHandler());
        using var clientServices = services.BuildServiceProvider();
        var client = clientServices.GetRequiredService<IMovieRegisterApiClient>();

        var people = await client.CreatePersonsAsync([
            new RegisterPerson { Name = "Same Name", ExternalIds = [new RegisterExternalId { Provider = ExternalProvider.Tmdb, ExternalId = "10" }] },
            new RegisterPerson { Name = "Another Name", ExternalIds = [new RegisterExternalId { Provider = ExternalProvider.Tmdb, ExternalId = "110" }] },
            new RegisterPerson { Name = "Same Name", ExternalIds = [new RegisterExternalId { Provider = ExternalProvider.Imdb, ExternalId = "12" }] }
        ], Ct);
        await client.CreateMovieAsync(new RegisterMovie
        {
            Title = "別の映画",
            ExternalIds = [new RegisterExternalId { Provider = ExternalProvider.Tmdb, ExternalId = "13" }]
        }, Ct);

        var ids = Enumerable.Range(10, 101).Select(id => id.ToString()).Append("10");
        var matches = await client.GetPersonIdsByTmdbIdsAsync(ids, Ct);
        Assert.Equal(2, matches.Count);
        Assert.Equal(people[0].Id, matches["10"]);
        Assert.Equal(people[1].Id, matches["110"]);
        Assert.Equal(people[2].Id, await client.FindPersonIdWithoutTmdbIdAsync("same name", Ct));
        Assert.Null(await client.FindPersonIdWithoutTmdbIdAsync("Another Name", Ct));
        Assert.Null(await client.FindPersonIdWithoutTmdbIdAsync("Same", Ct));
    }

    /// <summary>別 audience の token をサーバーが拒否し、公開 API への fallback や登録を行わない。</summary>
    [Fact]
    public async Task RegisterClientDoesNotFallbackAfterWrongAudience()
    {
        using var host = CreateHost();
        var services = ClientServices();
        var provider = new Mock<IEntraIdTokenProvider>();
        provider.Setup(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Token(audience: Caller));
        services.AddKeyedSingleton<IEntraIdTokenProvider>("Catalog", provider.Object);
        services.AddHttpClient("Catalog").ConfigurePrimaryHttpMessageHandler(() => host.Factory.Server.CreateHandler());
        using var clientServices = services.BuildServiceProvider();
        var client = clientServices.GetRequiredService<IMovieRegisterApiClient>();
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.CreateGenreAsync("rejected", Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        provider.Verify(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>()), Times.Once);
        using var scope = host.Factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<MovieDbContext>().Genres.ToListAsync(Ct));
    }

    private static ServiceCollection ClientServices()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MovieRegisterApi:UseInternalCatalog"] = "true",
            ["M2MClients:Catalog:BaseUrl"] = "https://localhost/internal/v1/catalog/",
            ["M2MClients:Catalog:TenantId"] = Tenant, ["M2MClients:Catalog:ClientId"] = Caller,
            ["M2MClients:Catalog:ClientSecret"] = "fixture", ["M2MClients:Catalog:Scope"] = $"api://{Resource}/.default"
        }).Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(value => value.EnvironmentName).Returns("Testing");
        var services = new ServiceCollection();
        services.AddMovieRegisterCatalogClient(configuration, environment.Object);
        return services;
    }

}
