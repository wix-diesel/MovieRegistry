using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using MovieCollector.Shared.Authorization;
using UserManager.API.Domain.Entities;

namespace UserManager.Tests.Firebase;

public sealed partial class CurrentAuthorizationHttpTests
{
    private const string Friends = "/api/v1/users/me/friends";
    private const string Code = "/api/v1/users/me/friend-code";
    private const string PeerCode = "AABBCCDDEEFF1234";

    /// <summary>無効時には認証済みでもフレンド機能を利用できない。</summary>
    [Fact]
    public async Task FriendsRequireExplicitEnablement()
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true);
        var token = host.Token(AppRoles.Admin);
        // 内部認可が有効な場合、存在しない公開ルートには M2M のフォールバックポリシーが適用される。
        await host.ExpectAsync(Code, token, HttpStatusCode.Unauthorized);
        await host.ExpectAsync(Friends, token, HttpStatusCode.Unauthorized);
        using var response = await SendAsync(host, "friends", ServiceToken(Collector),
            new { userToken = token, action = "friends.read" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>内部認可が無効な場合もフレンド機能を明示しない限りルートは存在しない。</summary>
    [Fact]
    public async Task PublicFriendRoutesAreAbsentByDefault()
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: false);
        var token = host.Token(AppRoles.Admin);
        await host.ExpectAsync(Code, token, HttpStatusCode.NotFound);
        await host.ExpectAsync(Friends, token, HttpStatusCode.NotFound);
    }

    /// <summary>再発行後は旧コードを無効化し、本人による登録と認証なしの照会を拒否する。</summary>
    [Fact]
    public async Task FriendCodeIsPrivateAndCanBeRotated()
    {
        await using var host = await TestHost.StartAsync(AppRoles.User, internalAuthorization: true, friends: true);
        await host.ExpectAsync(Code, null, HttpStatusCode.Unauthorized);
        host.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token(AppRoles.User));

        var original = (await host.Http.GetFromJsonAsync<JsonElement>(Code, Ct)).GetProperty("code").GetString();
        Assert.Matches("^[0-9A-F]{16}$", original);
        Assert.Equal(original, (await host.Http.GetFromJsonAsync<JsonElement>(Code, Ct)).GetProperty("code").GetString());
        using var self = await host.Http.PostAsJsonAsync(Friends, new { code = original }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);

        using var replacement = await host.Http.PostAsync(Code + "/regenerate", null, Ct);
        Assert.True(replacement.Headers.CacheControl?.NoStore);
        Assert.NotEqual(original, (await replacement.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        await host.ChangeFriendsAsync(async db => Assert.False(await db.FriendCodes.AnyAsync(c => c.Code == original, Ct)));
    }

    /// <summary>一方向の登録を非公開とし、成立後のみ表示して解除後は双方の再登録を必要とする。</summary>
    [Fact]
    public async Task FriendsRequireReciprocalRegistrationAndRemoveBothDirections()
    {
        await using var host = await TestHost.StartAsync(AppRoles.User, internalAuthorization: true, friends: true);
        var peer = await AddPeerAsync(host);
        host.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token(AppRoles.User));
        using var pending = await host.Http.PostAsJsonAsync(Friends, new { code = PeerCode }, Ct);
        Assert.False((await pending.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("mutual").GetBoolean());
        Assert.Empty((await host.Http.GetFromJsonAsync<FriendIdentity[]>(Friends, Ct))!);

        await AddReverseAsync(host, peer);
        using var retry = await host.Http.PostAsJsonAsync(Friends, new { code = PeerCode }, Ct);
        Assert.True((await retry.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("mutual").GetBoolean());
        Assert.Equal(new FriendIdentity(peer, "友人"), Assert.Single((await host.Http.GetFromJsonAsync<FriendIdentity[]>(Friends, Ct))!));
        using var rotate = await host.Http.PostAsync(Code + "/regenerate", null, Ct);
        Assert.Single((await host.Http.GetFromJsonAsync<FriendIdentity[]>(Friends, Ct))!);
        using var removed = await host.Http.DeleteAsync($"{Friends}/{peer}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Empty((await host.Http.GetFromJsonAsync<FriendIdentity[]>(Friends, Ct))!);
        await host.ChangeFriendsAsync(async db => Assert.Empty(await db.FriendRegistrations.ToListAsync(Ct)));
    }

    /// <summary>Catalog の正しいサービス資格情報と転送トークンを必須とし、最新の相互登録だけを返す。</summary>
    [Fact]
    public async Task InternalFriendsRequireCollectorAndLatestActivePair()
    {
        await using var host = await TestHost.StartAsync(AppRoles.User, internalAuthorization: true, friends: true);
        var peer = await AddPeerAsync(host);
        await AddReverseAsync(host, peer);
        var token = host.Token(AppRoles.User);
        var body = new { userToken = token, action = "friends.read" };
        foreach (var caller in new[] { ServiceToken(Register), ServiceToken(Cli), token })
        {
            using var denied = await SendAsync(host, "friends", caller, body);
            Assert.True(denied.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
        }
        using var invalid = await SendAsync(host, "friends", ServiceToken(Collector), new { userToken = "", body.action });
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        using var pending = await SendAsync(host, "friends", ServiceToken(Collector), body);
        Assert.Empty((await pending.Content.ReadFromJsonAsync<FriendIdentity[]>(Ct))!);

        await host.ChangeFriendsAsync(async db =>
        {
            db.FriendRegistrations.Add(new FriendRegistration { UserId = host.UserId, FriendId = peer });
            (await db.Users.SingleAsync(u => u.UserId == peer, Ct)).UserName = "private@example.test";
        });
        using var mutual = await SendAsync(host, "friends", ServiceToken(Collector), body);
        Assert.True(mutual.Headers.CacheControl?.NoStore);
        Assert.Equal(new FriendIdentity(peer, "フレンド"), Assert.Single((await mutual.Content.ReadFromJsonAsync<FriendIdentity[]>(Ct))!));
        await host.ChangeFriendsAsync(async db =>
            (await db.Users.SingleAsync(u => u.UserId == peer, Ct)).Status = UserStatuses.Suspended);
        using var suspended = await SendAsync(host, "friends", ServiceToken(Collector), body);
        Assert.Empty((await suspended.Content.ReadFromJsonAsync<FriendIdentity[]>(Ct))!);
    }

    /// <summary>フレンドコードの登録試行回数を本人ごとに制限する。</summary>
    [Fact]
    public async Task FriendRegistrationRejectsExcessiveAttempts()
    {
        await using var host = await TestHost.StartAsync(AppRoles.User, internalAuthorization: true, friends: true);
        host.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token(AppRoles.User));
        for (var i = 0; i <= 10; i++)
        {
            using var response = await host.Http.PostAsJsonAsync(Friends, new { code = PeerCode }, Ct);
            Assert.Equal(i < 10 ? HttpStatusCode.BadRequest : HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

    private static async Task<Guid> AddPeerAsync(TestHost host)
    {
        var id = Guid.NewGuid();
        await host.ChangeFriendsAsync(db =>
        {
            db.Users.Add(new User { UserId = id, Email = "peer@example.test", UserName = "友人" });
            db.FriendCodes.Add(new FriendCode { UserId = id, Code = PeerCode });
            return Task.CompletedTask;
        });
        return id;
    }

    private static Task AddReverseAsync(TestHost host, Guid peer) => host.ChangeFriendsAsync(db =>
    {
        db.FriendRegistrations.Add(new FriendRegistration { UserId = peer, FriendId = host.UserId });
        return Task.CompletedTask;
    });
}
