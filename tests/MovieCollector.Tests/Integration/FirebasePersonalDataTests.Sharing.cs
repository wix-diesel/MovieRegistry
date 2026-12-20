using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MovieCollector.Shared.Authorization;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieCollector.Tests.Integration;

public sealed partial class FirebasePersonalDataTests
{
    private const string Sharing = Me + "/movie-sharing";

    /// <summary>機能無効時は共有設定の参照・変更・所有者と映画の照会をすべて遮断する。</summary>
    [Fact]
    public async Task SharingDefaultsToDisabled()
    {
        await using var factory = new FirebaseCollectorFactory(keys.First);
        using var client = CreateClient(factory);
        var token = Token(Owner.AppUserId);
        var (first, _, _, _) = await SeedAsync(factory);
        foreach (var path in new[] { Sharing, $"{Me}/movies/{first}/sharing",
                     $"{Me}/movies/{first}/friend-owners", $"{Me}/friends/{Other.AppUserId}/movies" })
        {
            using var response = await SendAsync(client, HttpMethod.Get, path, token);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        using var consent = await SendAsync(client, HttpMethod.Put, Sharing, token, new { enabled = true });
        using var hide = await SendAsync(client, HttpMethod.Put, $"{Me}/movies/{first}/sharing", token, new { excluded = true });
        Assert.Equal(HttpStatusCode.NotFound, consent.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hide.StatusCode);
    }

    /// <summary>共有は初期状態では無効で、作品別除外は所有解除や一括設定の変更後も本人にだけ残る。</summary>
    [Fact]
    public async Task SharingConsentIsPersonalAndPreservesExclusions()
    {
        await using var factory = new FirebaseCollectorFactory(keys.First);
        using var client = CreateClient(factory);
        factory.Services.GetRequiredService<IConfiguration>()["Friends:Enabled"] = "true";
        var (first, second, _, _) = await SeedAsync(factory);
        var token = Token(Owner.AppUserId);
        var other = Token(Other.AppUserId);
        var state = $"{Me}/movies/{first}/sharing";
        var ownership = $"{Me}/movies/{first}/ownership";

        Assert.False((await GetAsync<MovieSharingSetting>(client, Sharing, token)).Enabled);
        await PutSharingAsync(client, state, token, new { excluded = true, userId = Other.AppUserId });
        Assert.Equal(new MovieSharingState(false, true), await GetAsync<MovieSharingState>(client, state, token));
        await PutSharingAsync(client, Sharing, token, new { enabled = true, userId = Other.AppUserId });
        Assert.Equal(new MovieSharingState(false, false), await GetAsync<MovieSharingState>(client, state, other));
        Assert.Equal(new MovieSharingState(true, false),
            await GetAsync<MovieSharingState>(client, $"{Me}/movies/{second}/sharing", token));
        using var absent = await SendAsync(client, HttpMethod.Get, $"{Me}/movies/{second}/ownership", token);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);

        using var removed = await SendAsync(client, HttpMethod.Delete, ownership, token);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        await PutSharingAsync(client, Sharing, token, new { enabled = false });
        await PutSharingAsync(client, Sharing, token, new { enabled = true });
        await PutSharingAsync(client, ownership, token, new { });
        Assert.Equal(new MovieSharingState(true, true), await GetAsync<MovieSharingState>(client, state, token));
        using var missing = await SendAsync(client, HttpMethod.Put, state, token, new { });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    /// <summary>公開中かつ相互登録済みの所有者だけを返し、解除・共有停止・照会障害を即座に反映する。</summary>
    [Fact]
    public async Task SharingOwnersRecheckFriendshipAndConsent()
    {
        var token = Token(Owner.AppUserId);
        var other = Token(Other.AppUserId);
        var transport = new FriendTransport(token);
        await using var factory = SharingFactory(transport);
        using var client = CreateClient(factory);
        var (first, _, _, _) = await SeedAsync(factory);
        var owners = $"{Me}/movies/{first}/friend-owners";
        var state = $"{Me}/movies/{first}/sharing";

        using var anonymous = await client.GetAsync(owners, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        await PutSharingAsync(client, Sharing, token, new { enabled = true });
        Assert.Empty(await GetAsync<JsonElement[]>(client, owners, token));
        await PutSharingAsync(client, Sharing, other, new { enabled = true });
        using var result = await SendAsync(client, HttpMethod.Get, owners, token);
        Assert.True(result.Headers.CacheControl?.NoStore);
        var owner = Assert.Single(await ReadAsync<JsonElement[]>(result));
        Assert.Equal("友人", Assert.Single(owner.EnumerateObject()).Value.GetString());
        Assert.Equal("友人", owner.GetProperty("displayName").GetString());

        await PutSharingAsync(client, state, other, new { excluded = true });
        Assert.Empty(await GetAsync<JsonElement[]>(client, owners, token));
        await PutSharingAsync(client, state, other, new { excluded = false });
        await PutSharingAsync(client, Sharing, other, new { enabled = false });
        Assert.Empty(await GetAsync<JsonElement[]>(client, owners, token));
        await PutSharingAsync(client, Sharing, other, new { enabled = true });
        transport.Friends = [];
        Assert.Empty(await GetAsync<JsonElement[]>(client, owners, token));
        transport.Friends = [new(Other.AppUserId, "友人")];
        using var removed = await SendAsync(client, HttpMethod.Delete, $"{Me}/movies/{first}/ownership", other);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Empty(await GetAsync<JsonElement[]>(client, owners, token));
        transport.Friends = null;
        using var unavailable = await SendAsync(client, HttpMethod.Get, owners, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
    }

    /// <summary>一覧と詳細に同じ公開条件を適用し、未所有条件はページ分割前に評価する。</summary>
    [Fact]
    public async Task SharingPagesFilterBeforeCountingAndRejectIdSubstitution()
    {
        var token = Token(Owner.AppUserId);
        var other = Token(Other.AppUserId);
        var transport = new FriendTransport(token);
        await using var factory = SharingFactory(transport);
        using var client = CreateClient(factory);
        var (first, second, _, _) = await SeedAsync(factory);
        var list = $"{Me}/friends/{Other.AppUserId}/movies?pageSize=1";
        await PutSharingAsync(client, Sharing, other, new { enabled = true });
        var page = await GetAsync<SharedMoviePage>(client, list, token);
        Assert.Equal(2, page.TotalCount);
        Assert.True(Assert.Single(page.Items).Owned);
        Assert.Equal(second, Assert.Single((await GetAsync<SharedMoviePage>(client, list + "&page=2", token)).Items).Id);
        var unowned = await GetAsync<SharedMoviePage>(client, list + "&unownedOnly=true", token);
        Assert.Equal(1, unowned.TotalCount);
        Assert.Equal(second, Assert.Single(unowned.Items).Id);
        await PutSharingAsync(client, $"{Me}/movies/{first}/sharing", other, new { excluded = true });
        Assert.Equal(1, (await GetAsync<SharedMoviePage>(client, list, token)).TotalCount);
        using var denied = await SendAsync(client, HttpMethod.Get, $"{Me}/friends/{Guid.NewGuid()}/movies", token);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        transport.Friends = [];
        using var revoked = await SendAsync(client, HttpMethod.Get, list + "&page=2", token);
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
    }

    private FirebaseCollectorFactory SharingFactory(FriendTransport transport)
    {
        var factory = new FirebaseCollectorFactory(keys.First, configure: services =>
            services.AddHttpClient("UserAuthorization").ConfigurePrimaryHttpMessageHandler(() => transport));
        factory.Services.GetRequiredService<IConfiguration>()["Friends:Enabled"] = "true";
        return factory;
    }

    private static async Task PutSharingAsync(HttpClient client, string path, string token, object body)
    {
        using var response = await SendAsync(client, HttpMethod.Put, path, token, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class FriendTransport(string token) : HttpMessageHandler
    {
        internal FriendIdentity[]? Friends { get; set; } = [new(Owner.AppUserId, "本人"), new(Other.AppUserId, "友人")];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://authorization.test/internal/v1/authorization/friends", request.RequestUri!.AbsoluteUri);
            Assert.Equal("fixture-ccf", request.Headers.Authorization?.Parameter);
            var body = await request.Content!.ReadFromJsonAsync<AuthorizationCheckRequest>(ct);
            Assert.Equal("friends.read", body!.Action);
            Assert.True(body.UserToken == token, "ユーザートークンの不一致");
            return Friends is null
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Friends) };
        }
    }
}
