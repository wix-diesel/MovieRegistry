using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieCollector.Tests.Authorization;

namespace MovieCollector.Tests.Integration;

/// <summary>Firebase の署名検証と Collector の実サービス・SQLite で個人データの境界を検証する。</summary>
public sealed partial class FirebasePersonalDataTests(FirebaseTestKeys keys) : IClassFixture<FirebaseTestKeys>
{
    private const string Project = "collector-personal-tests";
    private const string KeyId = "personal-data-key";
    private const string Me = "/api/v1/users/me";
    private const string Search = "/api/v1/movies/search";
    private static readonly LegacyIdentityFixture Owner = LegacyIdentityFixture.Owner;
    private static readonly LegacyIdentityFixture Other = LegacyIdentityFixture.Other;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>旧キーで読み書きし、別人 GUID を入力しても同じ映画・人物の別人データを変更しない。</summary>
    [Theory]
    [InlineData("ownership", "google.com")]
    [InlineData("memo", "google.com")]
    [InlineData("review", "google.com")]
    [InlineData("wishlist", "google.com")]
    [InlineData("person-review", "google.com")]
    [InlineData("ownership", "password")]
    public async Task PersonalCrudUsesMappedOwnerAndReturnsInternalId(string kind, string provider)
    {
        await using var factory = new FirebaseCollectorFactory(keys.First);
        using var client = CreateClient(factory);
        var (first, _, person, _) = await SeedAsync(factory);
        var path = kind == "person-review" ? $"{Me}/persons/{person}/review" : $"{Me}/movies/{first}/{kind}";
        var ownToken = Token(Owner.AppUserId, provider: provider);
        var otherToken = Token(Other.AppUserId, provider: provider);
        var newUserId = Guid.NewGuid();
        var newToken = Token(newUserId, provider: provider);

        var otherBefore = await GetAsync<JsonElement>(client, path, otherToken);
        Assert.Equal(Other.AppUserId, otherBefore.GetProperty("userId").GetGuid());
        var own = await GetAsync<JsonElement>(client, path, ownToken);
        Assert.Equal(Owner.AppUserId, own.GetProperty("userId").GetGuid());
        if (kind is "review" or "person-review") Assert.Equal(2, own.GetProperty("rating").GetInt32());
        if (kind == "memo") Assert.Equal("本人", own.GetProperty("memo").GetString());

        using var newUserRead = await SendAsync(client, HttpMethod.Get, path, newToken);
        Assert.Equal(HttpStatusCode.NotFound, newUserRead.StatusCode);

        var body = new { userId = Other.DataOwnerId, rating = 5, memo = "更新", internalNote = "更新" };
        using var saved = await SendAsync(client, HttpMethod.Put, path, ownToken, body);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(Owner.AppUserId, (await ReadAsync<JsonElement>(saved)).GetProperty("userId").GetGuid());
        var ownAfter = await GetAsync<JsonElement>(client, path, ownToken);
        if (kind is "review" or "person-review") Assert.Equal(5, ownAfter.GetProperty("rating").GetInt32());
        if (kind == "memo") Assert.Equal("更新", ownAfter.GetProperty("memo").GetString());
        if (kind == "person-review") Assert.Equal("更新", ownAfter.GetProperty("internalNote").GetString());

        using var created = await SendAsync(client, HttpMethod.Put, path, newToken, body);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(newUserId, (await ReadAsync<JsonElement>(created)).GetProperty("userId").GetGuid());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        async Task<Guid[]> StoredOwnersAsync() => await (kind switch
        {
            "memo" => db.UserMovieMemos.Where(x => x.MovieId == first).Select(x => x.UserId),
            "ownership" => db.UserMovieOwnerships.Where(x => x.MovieId == first).Select(x => x.UserId),
            "review" => db.UserMovieReviews.Where(x => x.MovieId == first).Select(x => x.UserId),
            "wishlist" => db.UserMovieWishlists.Where(x => x.MovieId == first).Select(x => x.UserId),
            _ => db.UserPersonReviews.Where(x => x.PersonId == person).Select(x => x.UserId),
        }).OrderBy(id => id).ToArrayAsync(Ct);

        Assert.Equal(new[] { Owner.DataOwnerId, Other.DataOwnerId, newUserId }.Order(), await StoredOwnersAsync());
        using var deleted = await SendAsync(client, HttpMethod.Delete, path, ownToken);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var missing = await SendAsync(client, HttpMethod.Get, path, ownToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(new[] { Other.DataOwnerId, newUserId }.Order(), await StoredOwnersAsync());
        Assert.True(JsonElement.DeepEquals(otherBefore, await GetAsync<JsonElement>(client, path, otherToken)));
    }

    /// <summary>UserManager を起動せず、対応済みの所有・Wishlist・評価で本人別に検索・集計する。</summary>
    [Fact]
    public async Task SearchAndDashboardUseOnlyTheMappedOwnerWithoutUserManager()
    {
        await using var factory = new FirebaseCollectorFactory(keys.First);
        using var client = CreateClient(factory);
        var (first, second, person, otherPerson) = await SeedAsync(factory);
        var ownerToken = Token(Owner.AppUserId);
        var otherToken = Token(Other.AppUserId);

        var owned = await GetAsync<MoviesList>(client, Search + "?query=映画&ownedOnly=true", ownerToken);
        Assert.Equal(first, Assert.Single(owned.Results).Id);
        Assert.True(owned.Results[0].Owned);
        Assert.Equal(2, owned.Results[0].ReviewScore);

        var wishlist = await GetAsync<MoviesList>(client, Search + "?wishlistOnly=true&sortBy=id&sortOrder=asc", ownerToken);
        Assert.Equal(new[] { first, second }, wishlist.Results.Select(movie => movie.Id));
        Assert.False(wishlist.Results[1].Owned);
        Assert.Equal(first, Assert.Single((await GetAsync<MoviesList>(client, Search + "?wishlistOnly=true", otherToken)).Results).Id);

        foreach (var query in new[] { "", "&query=映画" })
        {
            var sorted = await GetAsync<MoviesList>(client, Search + "?sortBy=reviewScore&sortOrder=desc" + query, ownerToken);
            Assert.Equal(new[] { second, first }, sorted.Results.Select(movie => movie.Id));
            Assert.Equal(new int?[] { 9, 2 }, sorted.Results.Select(movie => movie.ReviewScore));
            var otherSorted = await GetAsync<MoviesList>(client, Search + "?sortBy=reviewScore&sortOrder=desc" + query, otherToken);
            Assert.Equal(new[] { first, second }, otherSorted.Results.Select(movie => movie.Id));
        }

        var persons = await GetAsync<PersonsListDto>(client, "/api/v1/persons/search?sortBy=reviewScore&sortOrder=desc", ownerToken);
        Assert.Equal(new[] { otherPerson, person }, persons.Results.Select(value => value.Id));
        var personMovies = await GetAsync<PersonMovieCreditsDto>(client, $"/api/v1/persons/{person}/movies", ownerToken);
        var credit = Assert.Single(personMovies.Cast);
        Assert.True(credit.Owned);
        Assert.Equal(2, credit.ReviewScore);

        var reviews = await GetAsync<Dictionary<long, int>>(client, $"{Me}/movies/reviews?movieIds={first}&movieIds={second}", ownerToken);
        Assert.Equal(2, reviews[first]);
        Assert.Equal(9, reviews[second]);
        var personReviews = await GetAsync<Dictionary<long, int>>(client, $"{Me}/persons/reviews?personIds={person}", ownerToken);
        Assert.Equal(2, personReviews[person]);

        var stats = await GetAsync<UserDashboardStatsDto>(client, Me + "/dashboard/stats", ownerToken);
        Assert.Equal((1, 2, 2), (stats.OwnedMovieCount, stats.WishlistCount, stats.ReviewCount));
        var otherStats = await GetAsync<UserDashboardStatsDto>(client, Me + "/dashboard/stats", otherToken);
        Assert.Equal(2, otherStats.OwnedMovieCount);

        var previewBody = new { items = new[] { new { inputIndex = 0, source = "Registry", id = second.ToString() } } };
        var previewPath = Me + "/movies/ownership/bulk/preview";
        using var ownerPreview = await SendAsync(client, HttpMethod.Post, previewPath, ownerToken, previewBody);
        using var otherPreview = await SendAsync(client, HttpMethod.Post, previewPath, otherToken, previewBody);
        Assert.Equal(HttpStatusCode.OK, ownerPreview.StatusCode);
        Assert.Equal(HttpStatusCode.OK, otherPreview.StatusCode);
        Assert.Equal("Ready", Assert.Single(await ReadAsync<OwnershipImportResultDto[]>(ownerPreview)).Status);
        Assert.Equal("AlreadyOwned", Assert.Single(await ReadAsync<OwnershipImportResultDto[]>(otherPreview)).Status);
    }

    /// <summary>内部 ID の欠落、別ユーザーの旧 OID との衝突、対応表の読取障害で個人データを返さない。</summary>
    [Fact]
    public async Task MissingClaimsAndCollisionsFailClosed()
    {
        await using var factory = new FirebaseCollectorFactory(keys.First);
        using var client = CreateClient(factory);
        var (first, _, _, _) = await SeedAsync(factory);
        var path = $"{Me}/movies/{first}/memo";

        using var noToken = await client.GetAsync(path, Ct);
        using var noClaim = await SendAsync(client, HttpMethod.Get, path, Token(null));
        using var collision = await SendAsync(client, HttpMethod.Get, path, Token(Other.DataOwnerId));
        using var collisionSearch = await SendAsync(client, HttpMethod.Get, Search, Token(Other.DataOwnerId));
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noClaim.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, collision.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, collisionSearch.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        await db.Database.ExecuteSqlRawAsync("DROP TABLE LegacyUserDataOwners", Ct);
        using var unavailable = await SendAsync(client, HttpMethod.Put, path, Token(Owner.AppUserId), new { memo = "更新" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal("本人", await db.UserMovieMemos.Where(x => x.MovieId == first && x.UserId == Owner.DataOwnerId)
            .Select(x => x.Memo).SingleAsync(Ct));
    }

    /// <summary>公開操作の実効スキーム・ポリシーと匿名例外を実行時ルートで照合する。</summary>
    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task FirebaseEndpointsMatchTheAuthorizationManifest(string environment)
    {
        await using var factory = new FirebaseCollectorFactory(keys.First, environment);
        using var client = CreateClient(factory);
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.Cast<RouteEndpoint>().ToArray();
        var anonymous = endpoints.Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null).ToArray();
        Assert.Equal(environment == "Development" ? ["/alive", "/health"] : [],
            anonymous.Select(e => e.RoutePattern.RawText).Order().ToArray());
        Assert.All(anonymous, endpoint => Assert.Empty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()));
        var provider = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var actual = new List<(string method, string path, string policy)>();
        foreach (var endpoint in endpoints.Except(anonymous))
        {
            Assert.False(endpoint.Metadata.GetMetadata<ISuppressMatchingMetadata>()?.SuppressMatching == true);
            var data = Assert.Single(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            Assert.True(string.IsNullOrEmpty(data.AuthenticationSchemes));
            Assert.True(string.IsNullOrEmpty(data.Roles));
            var policy = await provider.GetPolicyAsync(Assert.IsType<string>(data.Policy));
            Assert.Equal([FirebaseHumanDefaults.AuthenticationScheme], Assert.IsType<AuthorizationPolicy>(policy).AuthenticationSchemes);
            foreach (var method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods)
                actual.Add((method, "/" + endpoint.RoutePattern.RawText!.TrimStart('/'), data.Policy!));
        }
        var expected = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Authorization", "EndpointAuthorization.md"))
            .Where(line => line.StartsWith("| Collector |", StringComparison.Ordinal))
            .Select(line => line.Split('|').Select(cell => cell.Trim()).ToArray())
            .Select(cells => (method: cells[2], path: cells[3].Trim('`'), policy: cells[4]));
        Assert.Equal(expected.Order(), actual.Order());

        using var unknown = await SendAsync(client, HttpMethod.Get, "/api/TagDTO", Token(Owner.AppUserId));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    private string Token(Guid? appUserId, string role = AppRoles.User, long version = 1,
        string provider = "google.com")
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = new Dictionary<string, object>
        {
            ["iss"] = $"https://securetoken.google.com/{Project}",
            ["aud"] = Project,
            ["sub"] = Other.DataOwnerId.ToString(),
            ["oid"] = Other.DataOwnerId.ToString(),
            ["email"] = "other@example.invalid",
            ["iat"] = now,
            ["exp"] = now + 3600,
            ["auth_time"] = now,
            ["firebase"] = new { sign_in_provider = provider },
            ["email_verified"] = true,
            ["role"] = role,
            ["claims_version"] = version,
        };
        if (appUserId is Guid id) payload["app_user_id"] = id;
        return FirebaseHumanAuthenticationTests.SignJson(
            JsonSerializer.Serialize(new { alg = "RS256", kid = KeyId }), JsonSerializer.Serialize(payload), keys.First);
    }

    private static HttpClient CreateClient(FirebaseCollectorFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path, string token)
    {
        using var response = await SendAsync(client, HttpMethod.Get, path, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<T>(response);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(cancellationToken: Ct))!;

    private static async Task<(long FirstMovie, long SecondMovie, long Person, long OtherPerson)> SeedAsync(FirebaseCollectorFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        await db.Database.EnsureCreatedAsync(Ct);
        var first = new Movie { Title = "映画A" };
        var second = new Movie { Title = "映画B" };
        var person = new Person { Name = "人物A" };
        var otherPerson = new Person { Name = "人物B" };
        db.AddRange(first, second, person, otherPerson);
        db.AddRange(new LegacyUserDataOwner(Owner.AppUserId, Owner.DataOwnerId),
            new LegacyUserDataOwner(Other.AppUserId, Other.DataOwnerId));
        await db.SaveChangesAsync(Ct);
        db.Add(new MovieCredit { MovieId = first.Id, PersonId = person.Id, Role = CreditRole.Cast });
        db.UserMovieMemos.AddRange(
            new UserMovieMemo { MovieId = first.Id, UserId = Owner.DataOwnerId, Memo = "本人" },
            new UserMovieMemo { MovieId = first.Id, UserId = Other.DataOwnerId, Memo = "別人" });
        db.UserMovieOwnerships.AddRange(
            new UserMovieOwnership { MovieId = first.Id, UserId = Owner.DataOwnerId },
            new UserMovieOwnership { MovieId = first.Id, UserId = Other.DataOwnerId },
            new UserMovieOwnership { MovieId = second.Id, UserId = Other.DataOwnerId });
        db.UserMovieWishlists.AddRange(
            new UserMovieWishlist { MovieId = first.Id, UserId = Owner.DataOwnerId },
            new UserMovieWishlist { MovieId = first.Id, UserId = Other.DataOwnerId },
            new UserMovieWishlist { MovieId = second.Id, UserId = Owner.DataOwnerId });
        db.UserMovieReviews.AddRange(
            new UserMovieReview { MovieId = first.Id, UserId = Owner.DataOwnerId, Rating = 2 },
            new UserMovieReview { MovieId = second.Id, UserId = Owner.DataOwnerId, Rating = 9 },
            new UserMovieReview { MovieId = first.Id, UserId = Other.DataOwnerId, Rating = 8 },
            new UserMovieReview { MovieId = second.Id, UserId = Other.DataOwnerId, Rating = 1 });
        db.UserPersonReviews.AddRange(
            new UserPersonReview { PersonId = person.Id, UserId = Owner.DataOwnerId, Rating = 2 },
            new UserPersonReview { PersonId = otherPerson.Id, UserId = Owner.DataOwnerId, Rating = 9 },
            new UserPersonReview { PersonId = person.Id, UserId = Other.DataOwnerId, Rating = 8 });
        await db.SaveChangesAsync(Ct);
        return (first.Id, second.Id, person.Id, otherPerson.Id);
    }

    private sealed class FirebaseCollectorFactory(RSA key, string environment = "Testing",
        Action<IServiceCollection>? configure = null, bool enforceDocuments = false) : MovieCollectorApiFactory
    {
        protected override string FirebaseProjectId => Project;

        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Firebase:EnablePasswordLogin"] = "true",
                ["Firebase:PasswordLoginProjectId"] = Project
            }));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment(environment);
            if (enforceDocuments)
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["Documents:EnforcementEnabled"] = "true" }));
            builder.ConfigureServices(services =>
            {
                services.AddHttpClient("FirebaseSigningKeys").ConfigurePrimaryHttpMessageHandler(() => new KeyTransport(key));
                configure?.Invoke(services);
            });
        }
    }

    private sealed class KeyTransport(RSA key) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(FirebaseHumanAuthenticationTests.KeyResponse(key, KeyId));
    }
}
