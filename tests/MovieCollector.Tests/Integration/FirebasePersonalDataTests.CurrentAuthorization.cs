using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.DTOs;
using MovieRegister.Services;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace MovieCollector.Tests.Integration;

public sealed partial class FirebasePersonalDataTests
{
    private const string Bulk = Me + "/movies/ownership/bulk";

    /// <summary>許可済みと同じ JWT でも降格後は映画、画像、放送の更新と管理用閲覧を拒否する。</summary>
    [Theory]
    [InlineData(AppRoles.Writer)]
    [InlineData(AppRoles.Admin)]
    public async Task CatalogOperationsRecheckPreviouslyAllowedTokens(string role)
    {
        var token = Token(Owner.AppUserId, role);
        var authorization = new AuthorizationTransport(token, CatalogWrite);
        await using var factory = CurrentFactory(authorization);
        using var client = CreateClient(factory);
        var (movieId, _, _, _) = await SeedAsync(factory);
        var movie = $"/api/v1/movies/{movieId}";
        var start = DateTimeOffset.UtcNow.AddDays(1);
        object Broadcast(string channelName) => new { band = "BS", channelName, startsAt = start, endsAt = start.AddHours(2) };

        using var update = await SendAsync(client, HttpMethod.Patch, movie, token, new { title = "更新タイトル" });
        using var image = await SendAsync(client, HttpMethod.Post, movie + "/images/external", token,
            new { url = "https://images.test/allowed.png" });
        using var broadcast = await SendAsync(client, HttpMethod.Post, movie + "/broadcasts", token, Broadcast("登録チャンネル"));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal(HttpStatusCode.Created, broadcast.StatusCode);
        var broadcastId = (await ReadAsync<JsonElement>(broadcast)).GetProperty("id").GetInt64();
        var broadcastPath = $"{movie}/broadcasts/{broadcastId}";
        var management = movie + "/broadcasts/management";
        using var permitted = await SendAsync(client, HttpMethod.Get, management, token);
        Assert.Equal(HttpStatusCode.OK, permitted.StatusCode);

        authorization.Status = HttpStatusCode.Forbidden;
        using var deniedMovie = await SendAsync(client, HttpMethod.Patch, movie, token, new { title = "拒否タイトル" });
        using var deniedImage = await SendAsync(client, HttpMethod.Post, movie + "/images/external", token,
            new { url = "https://images.test/denied.png" });
        using var deniedBroadcast = await SendAsync(client, HttpMethod.Put, broadcastPath, token, Broadcast("拒否チャンネル"));
        using var deniedManagement = await SendAsync(client, HttpMethod.Get, management, token);
        Assert.All(new[] { deniedMovie, deniedImage, deniedBroadcast, deniedManagement },
            response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        Assert.Equal(8, authorization.Requests);

        var reader = Token(Owner.AppUserId);
        using var ordinaryBroadcasts = await SendAsync(client, HttpMethod.Get, movie + "/broadcasts", reader);
        using var readerManagement = await SendAsync(client, HttpMethod.Get, management, reader);
        Assert.Equal(HttpStatusCode.OK, ordinaryBroadcasts.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, readerManagement.StatusCode);
        Assert.Equal(8, authorization.Requests);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal("更新タイトル", await db.Movies.Where(m => m.Id == movieId).Select(m => m.Title).SingleAsync(Ct));
        Assert.Equal("https://images.test/allowed.png", await db.Images.Select(i => i.Path).SingleAsync(Ct));
        Assert.Equal("登録チャンネル", await db.MovieBroadcastSchedules.Select(b => b.ChannelName).SingleAsync(Ct));
    }

    /// <summary>三つの個人 bulk 書込みは毎回最新版を確認し、本人の旧保存キーだけを更新する。</summary>
    [Theory]
    [InlineData("")]
    [InlineData("/tmdb")]
    [InlineData("/add")]
    public async Task BulkWritesRequireCurrentVersionAndPreserveOwnership(string route)
    {
        var token = Token(Owner.AppUserId);
        var authorization = new AuthorizationTransport(token, PersonalBulk);
        await using var factory = CurrentFactory(authorization);
        using var client = CreateClient(factory);
        var (_, movieId, _, _) = await SeedAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        db.Add(new UserMovieMemo { MovieId = movieId, UserId = Owner.DataOwnerId, Memo = "所有前のメモ" });
        db.Add(new ExternalServiceId { MovieId = movieId, Provider = ExternalProvider.Tmdb, ExternalId = "12345" });
        await db.SaveChangesAsync(Ct);
        var path = Bulk + route;
        object body = route switch
        {
            "/add" => new { items = new[] { new { inputIndex = 0, source = "Registry", id = movieId.ToString() } } },
            "/tmdb" => new { items = new[] { new { tmdbId = "12345" } } },
            _ => new { items = new[] { new { movieId } } }
        };

        authorization.Version = 2;
        using var staleVersion = await SendAsync(client, HttpMethod.Post, path, token, body);
        Assert.Equal(HttpStatusCode.Forbidden, staleVersion.StatusCode);
        Assert.False(await db.UserMovieOwnerships.AnyAsync(o => o.MovieId == movieId && o.UserId == Owner.DataOwnerId, Ct));

        authorization.Version = 1;
        using var allowed = await SendAsync(client, HttpMethod.Post, path, token, body);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        if (route == "/add")
            Assert.Equal("Added", Assert.Single(await ReadAsync<OwnershipImportResultDto[]>(allowed)).Status);
        else
            Assert.Equal(Owner.AppUserId, Assert.Single((await ReadAsync<BulkUpsertMovieOwnershipResultDto>(allowed)).Succeeded).UserId);

        authorization.Status = HttpStatusCode.Forbidden;
        using var denied = await SendAsync(client, HttpMethod.Post, path, token, body);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(3, authorization.Requests);
        var ownerships = await db.UserMovieOwnerships.AsNoTracking().Where(o => o.MovieId == movieId).ToListAsync(Ct);
        Assert.Equal(new[] { Owner.DataOwnerId, Other.DataOwnerId }.Order(), ownerships.Select(o => o.UserId).Order());
        Assert.Equal("所有前のメモ", (await db.UserMovieMemos.AsNoTracking().SingleAsync(
            m => m.MovieId == movieId && m.UserId == Owner.DataOwnerId, Ct)).Memo);
    }

    /// <summary>照会停止・タイムアウトは 503、失効済みトークンは 401。通常閲覧と preview は照会なしで継続する。</summary>
    [Theory]
    [InlineData("stopped", HttpStatusCode.ServiceUnavailable)]
    [InlineData("timeout", HttpStatusCode.ServiceUnavailable)]
    [InlineData("revoked", HttpStatusCode.Unauthorized)]
    public async Task UnavailableOrRevokedChecksFailClosed(string scenario, HttpStatusCode expected)
    {
        var token = Token(Owner.AppUserId, AppRoles.Writer);
        var authorization = new AuthorizationTransport(token)
        {
            Status = expected,
            Timeout = scenario == "timeout"
        };
        await using var factory = CurrentFactory(authorization);
        using var client = CreateClient(factory);
        var (first, second, _, _) = await SeedAsync(factory);
        var edit = $"/api/v1/movies/{first}";
        var body = new { items = new[] { new { inputIndex = 0, source = "Registry", id = second.ToString() } } };
        using var shared = await SendAsync(client, HttpMethod.Patch, edit, token, new { title = "拒否タイトル" });
        using var bulk = await SendAsync(client, HttpMethod.Post, Bulk + "/add", token, body);
        foreach (var response in new[] { shared, bulk })
        {
            Assert.Equal(expected, response.StatusCode);
            if (expected == HttpStatusCode.ServiceUnavailable)
            {
                Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
                Assert.Equal("authorization_unavailable", (await ReadAsync<JsonElement>(response)).GetProperty("code").GetString());
            }
        }
        using var read = await SendAsync(client, HttpMethod.Get, edit, token);
        using var preview = await SendAsync(client, HttpMethod.Post, Bulk + "/preview", token, body);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("映画A", (await ReadAsync<JsonElement>(read)).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal("Ready", Assert.Single(await ReadAsync<OwnershipImportResultDto[]>(preview)).Status);
        Assert.Equal(new[] { CatalogWrite, PersonalBulk }, authorization.Actions);
    }

    /// <summary>施行後の文書未対応と判定障害を、各操作につき一度の最新権限照会で処理する。</summary>
    [Theory]
    [InlineData(AppRoles.Writer)]
    [InlineData(AppRoles.Admin)]
    public async Task CurrentChecksReuseDocumentDecisions(string role)
    {
        var token = Token(Owner.AppUserId, role);
        using var authorization = new AuthorizationTransport(token);
        await using var factory = CurrentFactory(authorization, enforceDocuments: true);
        using var client = CreateClient(factory);
        var (first, second, _, _) = await SeedAsync(factory);
        var movie = $"/api/v1/movies/{first}";
        var management = movie + "/broadcasts/management";
        object BulkItems(long movieId) => new { items = new[] { new { movieId } } };

        using var update = await SendAsync(client, HttpMethod.Patch, movie, token, new { title = "施行前のタイトル" });
        using var read = await SendAsync(client, HttpMethod.Get, management, token);
        using var bulk = await SendAsync(client, HttpMethod.Post, Bulk, token, BulkItems(first));
        Assert.All(new[] { update, read, bulk }, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));

        authorization.Status = HttpStatusCode.Forbidden;
        authorization.DocumentCode = DocumentActionRequired;
        await AssertBlockedAsync(HttpStatusCode.Forbidden, DocumentActionRequired, retryAfter: null);

        authorization.Status = HttpStatusCode.ServiceUnavailable;
        authorization.DocumentCode = DocumentsUnavailable;
        await AssertBlockedAsync(HttpStatusCode.ServiceUnavailable, DocumentsUnavailable, TimeSpan.FromSeconds(60));

        Assert.Equal(Enumerable.Repeat(new[] { CatalogWrite, CatalogWrite, PersonalBulk }, 3).SelectMany(actions => actions),
            authorization.Actions);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal("施行前のタイトル", await db.Movies.Where(m => m.Id == first).Select(m => m.Title).SingleAsync(Ct));
        Assert.Equal(Other.DataOwnerId, await db.UserMovieOwnerships.Where(o => o.MovieId == second)
            .Select(o => o.UserId).SingleAsync(Ct));

        async Task AssertBlockedAsync(HttpStatusCode status, string code, TimeSpan? retryAfter)
        {
            foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
            {
                (HttpMethod.Patch, movie, new { title = "拒否されるタイトル" }),
                (HttpMethod.Get, management, null),
                (HttpMethod.Post, Bulk, BulkItems(second)),
            })
            {
                using var response = await SendAsync(client, method, path, token, body);
                Assert.Equal(status, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);
                Assert.Equal(retryAfter, response.Headers.RetryAfter?.Delta);
                Assert.Equal(code, (await ReadAsync<JsonElement>(response)).GetProperty("code").GetString());
            }
        }
    }

    private FirebaseCollectorFactory CurrentFactory(AuthorizationTransport transport, bool enforceDocuments = false) =>
        new(keys.First, enforceDocuments: enforceDocuments, configure: services =>
        {
            services.AddKeyedSingleton<IEntraIdTokenProvider, FixedTokenProvider>("UserAuthorization");
            services.AddHttpClient("UserAuthorization", client =>
            {
                if (transport.Timeout) client.Timeout = TimeSpan.FromMilliseconds(250);
            }).ConfigurePrimaryHttpMessageHandler(() => transport);
        });

    private sealed class FixedTokenProvider : IEntraIdTokenProvider
    {
        /// <inheritdoc />
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult("fixture-ccf");
    }

    private sealed class AuthorizationTransport(string expectedUserToken, string? expectedAction = null) : HttpMessageHandler
    {
        internal HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        internal long Version { get; set; } = 1;
        internal string? DocumentCode { get; set; }
        internal bool Timeout { get; init; }
        internal List<string> Actions { get; } = [];
        internal int Requests => Actions.Count;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://authorization.test/internal/v1/authorization/check", request.RequestUri!.AbsoluteUri);
            Assert.True(request.Headers.Authorization is { Scheme: "Bearer", Parameter: "fixture-ccf" });
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            Assert.Equal(2, body.EnumerateObject().Count());
            Assert.True(body.GetProperty("userToken").GetString() == expectedUserToken, "転送した ID トークンが一致しません。");
            var action = body.GetProperty("action").GetString()!;
            if (expectedAction is not null) Assert.Equal(expectedAction, action);
            Actions.Add(action);

            if (Timeout) await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
            return Status switch
            {
                HttpStatusCode.OK => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new AuthorizationCheckDecision(true, Allowed, Version, Guid.NewGuid()))
                },
                HttpStatusCode.Forbidden => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new AuthorizationCheckDecision(false, DocumentCode ?? Denied, null, Guid.NewGuid()))
                },
                HttpStatusCode.ServiceUnavailable when DocumentCode is not null => new HttpResponseMessage(Status)
                {
                    Content = JsonContent.Create(new { code = DocumentCode }, mediaType: new("application/problem+json"))
                },
                HttpStatusCode.Unauthorized => new HttpResponseMessage(Status)
                {
                    Content = JsonContent.Create(new { code = InvalidUserToken }, mediaType: new("application/problem+json"))
                },
                _ => throw new HttpRequestException("テスト用 UserManager に接続できません。")
            };
        }
    }
}
