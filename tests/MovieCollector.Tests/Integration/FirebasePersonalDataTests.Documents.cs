using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.DTOs;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace MovieCollector.Tests.Integration;

public sealed partial class FirebasePersonalDataTests
{
    /// <summary>一覧・検索の照会回数を切替前後で計測し、照会先への接続失敗と復旧を同じ JWT で検証する。</summary>
    [Fact]
    public async Task DocumentCheckLoadAndRecoveryOnListAndSearch()
    {
        var token = Token(Owner.AppUserId, AppRoles.User);
        using var transport = new DocumentTransport(token);
        await using var baseline = new FirebaseCollectorFactory(keys.First, enforceDocuments: false,
            configure: services => services.AddHttpClient("UserAuthorization")
                .ConfigurePrimaryHttpMessageHandler(() => transport));
        await using var enforced = new FirebaseCollectorFactory(keys.First, enforceDocuments: true,
            configure: services => services.AddHttpClient("UserAuthorization")
                .ConfigurePrimaryHttpMessageHandler(() => transport));
        using var before = CreateClient(baseline);
        using var after = CreateClient(enforced);
        await SeedAsync(baseline);
        await SeedAsync(enforced);

        foreach (var (kind, path) in new[] { ("list", Search + "?take=20"), ("search", Search + "?take=20&query=fixture") })
        {
            await AssertReadAsync(before, path, HttpStatusCode.OK);
            await AssertReadAsync(after, path, HttpStatusCode.OK);
            await MeasureAsync(before, path, kind, "baseline", expectedChecks: 0);
            await MeasureAsync(after, path, kind, "enforced", expectedChecks: 40);

            transport.ActionRequired = true;
            await AssertReadAsync(after, path, HttpStatusCode.Forbidden, DocumentActionRequired);
            transport.Offline = true;
            await AssertReadAsync(after, path, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
            transport.Offline = false;
            transport.ActionRequired = false;
            await AssertReadAsync(after, path, HttpStatusCode.OK);
        }

        async Task MeasureAsync(HttpClient client, string path, string kind, string phase, int expectedChecks)
        {
            const int sampleCount = 40;
            var callsBefore = transport.Requests;
            var duration = new double[sampleCount];
            for (var index = 0; index < duration.Length; index++)
            {
                var start = Stopwatch.GetTimestamp();
                await AssertReadAsync(client, path, HttpStatusCode.OK);
                duration[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            var checks = transport.Requests - callsBefore;
            Assert.Equal(expectedChecks, checks);
            Array.Sort(duration);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{kind} {phase}: {sampleCount} 件、照会 {checks} 回、" +
                $"p50 {duration[19]:F1} ms、p95 {duration[37]:F1} ms、p99 {duration[39]:F1} ms");
        }

        async Task AssertReadAsync(HttpClient client, string path, HttpStatusCode status, string? code = null)
        {
            using var response = await SendAsync(client, HttpMethod.Get, path, token);
            Assert.Equal(status, response.StatusCode);
            if (code is null)
                return;
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal(code, (await ReadAsync<JsonElement>(response)).GetProperty("code").GetString());
        }
    }

    /// <summary>施行前に使えた同じ JWT を施行後に拒否し、照会障害時も閲覧・単件更新・preview を止める。</summary>
    [Theory]
    [InlineData(AppRoles.User)]
    [InlineData(AppRoles.Admin)]
    public async Task DocumentDecisionsApplyToPreviouslyAllowedTokens(string role)
    {
        var token = Token(Owner.AppUserId, role);
        using var transport = new DocumentTransport(token);
        await using var factory = new FirebaseCollectorFactory(keys.First, enforceDocuments: true,
            configure: services => services.AddHttpClient("UserAuthorization")
                .ConfigurePrimaryHttpMessageHandler(() => transport));
        using var client = CreateClient(factory);
        var (first, second, _, _) = await SeedAsync(factory);
        var read = $"/api/v1/movies/{first}";
        var memo = $"{Me}/movies/{first}/memo";
        var preview = Bulk + "/preview";
        var previewBody = new { items = new[] { new { inputIndex = 0, source = "Registry", id = second.ToString() } } };

        using var allowedRead = await SendAsync(client, HttpMethod.Get, read, token);
        Assert.Equal(HttpStatusCode.OK, allowedRead.StatusCode);
        using var allowedWrite = await SendAsync(client, HttpMethod.Put, memo, token, new { memo = "許可された更新", userId = Other.DataOwnerId });
        Assert.Equal(HttpStatusCode.OK, allowedWrite.StatusCode);
        Assert.Equal(Owner.AppUserId, (await ReadAsync<JsonElement>(allowedWrite)).GetProperty("userId").GetGuid());
        using var allowedPreview = await SendAsync(client, HttpMethod.Post, preview, token, previewBody);
        Assert.Equal(HttpStatusCode.OK, allowedPreview.StatusCode);
        Assert.Equal("Ready", Assert.Single(await ReadAsync<OwnershipImportResultDto[]>(allowedPreview)).Status);

        transport.ActionRequired = true;
        await AssertBlockedAsync(HttpStatusCode.Forbidden, DocumentActionRequired, retryAfter: null);

        transport.Unavailable = true;
        await AssertBlockedAsync(HttpStatusCode.ServiceUnavailable, DocumentsUnavailable, retryAfter: TimeSpan.FromSeconds(60));
        Assert.Equal(9, transport.Requests);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        var memos = await db.UserMovieMemos.Where(x => x.MovieId == first).ToDictionaryAsync(x => x.UserId, x => x.Memo, Ct);
        Assert.Equal("許可された更新", memos[Owner.DataOwnerId]);
        Assert.Equal("別人", memos[Other.DataOwnerId]);
        Assert.Equal(Other.DataOwnerId, await db.UserMovieOwnerships.Where(x => x.MovieId == second)
            .Select(x => x.UserId).SingleAsync(Ct));

        async Task AssertBlockedAsync(HttpStatusCode status, string code, TimeSpan? retryAfter)
        {
            foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
            {
                (HttpMethod.Get, read, null),
                (HttpMethod.Put, memo, new { memo = "拒否される更新" }),
                (HttpMethod.Post, preview, previewBody),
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

    private sealed class DocumentTransport(string token) : HttpMessageHandler
    {
        private int _requests;
        internal bool ActionRequired { get; set; }
        internal bool Unavailable { get; set; }
        internal bool Offline { get; set; }
        internal int Requests => Volatile.Read(ref _requests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://authorization.test" + Route + "/" + CheckDocumentsPath, request.RequestUri!.AbsoluteUri);
            Assert.True(request.Headers.Authorization is { Scheme: "Bearer", Parameter: "fixture-ccf" });
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var property = Assert.Single(body.EnumerateObject());
            Assert.Equal("userToken", property.Name);
            Assert.True(property.Value.GetString() == token, "転送した ID トークンが一致しません。");
            Interlocked.Increment(ref _requests);
            if (Offline)
                throw new HttpRequestException("検証用の接続障害です。");

            return Unavailable
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new DocumentAuthorizationCheckDecision(
                        !ActionRequired, ActionRequired ? DocumentActionRequired : Allowed)),
                };
        }
    }
}
