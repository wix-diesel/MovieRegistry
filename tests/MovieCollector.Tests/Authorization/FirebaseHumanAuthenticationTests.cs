using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace MovieCollector.Tests.Authorization;

/// <summary>本番 JwtBearer と独立した署名鍵で Firebase 認証を検証する。</summary>
public sealed partial class FirebaseHumanAuthenticationTests(FirebaseTestKeys keys) : IClassFixture<FirebaseTestKeys>
{
    private const string Project = "firebase-auth-tests";
    private const string PublicKeysUrl = "https://www.googleapis.com/robot/v1/metadata/x509/securetoken@system.gserviceaccount.com";
    private static readonly DateTimeOffset InitialTime = new(2026, 11, 17, 0, 0, 0, TimeSpan.Zero);

    /// <summary>標準・アプリ用クレームの欠落、値、JSON 型の拒否条件。</summary>
    public static TheoryData<string, string?> InvalidClaims => new()
    {
        { "iss", "\"https://securetoken.google.com/other-project\"" },
        { "iss", "\"https://securetoken.google.com/firebase-auth-tests/\"" },
        { "aud", "\"other-project\"" }, { "aud", "\"firebase-auth-tests/\"" },
        { "aud", "[\"firebase-auth-tests\"]" }, { "aud", "[\"firebase-auth-tests\",\"other\"]" },
        { "exp", null }, { "iat", null }, { "auth_time", null }, { "sub", null },
        { "exp", (InitialTime.ToUnixTimeSeconds() - 31).ToString() },
        { "iat", (InitialTime.ToUnixTimeSeconds() + 31).ToString() },
        { "auth_time", (InitialTime.ToUnixTimeSeconds() + 31).ToString() },
        { "nbf", (InitialTime.ToUnixTimeSeconds() + 31).ToString() },
        { "exp", "\"9999999999\"" }, { "iat", "\"1\"" }, { "auth_time", "\"1\"" }, { "nbf", "\"1\"" },
        { "sub", "\"\"" }, { "sub", "123" }, { "sub", JsonSerializer.Serialize(new string('a', 129)) },
        { "role", "[\"User\",\"Admin\"]" }, { "role", "123" }, { "role", "null" }, { "role", "\"Owner\"" },
        { "app_user_id", "\"00000000-0000-0000-0000-000000000000\"" },
        { "app_user_id", "\"not-a-guid\"" }, { "app_user_id", "123" },
        { "claims_version", "\"1\"" }, { "claims_version", "0" }, { "claims_version", "-1" },
        { "claims_version", "1.5" }, { "claims_version", "9007199254740992" },
        { "claims_version", "[1]" }, { "claims_version", "null" },
        { "firebase", null }, { "firebase", "[]" },
        { "firebase.sign_in_provider", "\"password\"" }, { "firebase.sign_in_provider", "\"custom\"" },
        { "firebase.sign_in_provider", "123" }, { "firebase.sign_in_provider", null }
    };

    /// <summary>許可プロバイダーの署名を検証し、一つの本人 identity と未変換のロールを生成する。</summary>
    [Theory]
    [InlineData("google.com", "User")]
    [InlineData("google.com", "Writer")]
    [InlineData("google.com", "Admin")]
    [InlineData("password", "User")]
    [InlineData("password", "Writer")]
    [InlineData("password", "Admin")]
    public async Task ValidTokenUsesFirebaseIdentityAndRole(string provider, string role)
    {
        await using var host = await CreateHostAsync(new()
        {
            ["Firebase:EnablePasswordLogin"] = "true",
            ["Firebase:PasswordLoginProjectId"] = Project
        });
        var payload = Payload(host.Clock);
        payload["firebase"]!["sign_in_provider"] = provider;
        payload["email_verified"] = true;
        payload["role"] = role;
        using var response = await SendAsync(host, Sign(payload), "/reader");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var identity = await response.Content.ReadFromJsonAsync<IdentityResponse>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(identity);
        Assert.Equal("test-firebase-uid", identity.Subject);
        Assert.Equal(role, identity.Role);
        Assert.Equal(FirebaseHumanDefaults.AuthenticationScheme, identity.AuthenticationType);
        Assert.Equal(1, identity.IdentityCount);
        Assert.Equal("role", identity.RoleClaimType);
        Assert.False(identity.TokenSaved);
        Assert.Equal(1, host.Transport.RequestCount);
    }

    /// <summary>アプリ用クレームの欠落は認証で許し、閲覧ポリシーで拒否する。</summary>
    [Theory]
    [InlineData("all")]
    [InlineData("role")]
    [InlineData("app_user_id")]
    [InlineData("claims_version")]
    public async Task MissingApplicationClaimsAreSeparatedFromAuthorization(string missing)
    {
        await using var host = await CreateHostAsync();
        var payload = Payload(host.Clock);
        foreach (var name in new[] { "role", "app_user_id", "claims_version" })
            if (missing == "all" || missing == name) payload.Remove(name);
        var token = Sign(payload);
        using var signedIn = await SendAsync(host, token);
        using var reader = await SendAsync(host, token, "/reader");
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reader.StatusCode);
    }

    /// <summary>署名が正しくても不正なクレームを拒否し、生トークンや本人情報をログへ残さない。</summary>
    [Theory]
    [MemberData(nameof(InvalidClaims))]
    public async Task InvalidClaimsAreRejected(string path, string? json)
    {
        await using var host = await CreateHostAsync();
        var payload = Payload(host.Clock);
        var names = path.Split('.');
        var parent = names.Length == 1 ? payload : payload[names[0]]!.AsObject();
        if (json is null) parent.Remove(names[^1]); else parent[names[^1]] = JsonNode.Parse(json);
        var token = Sign(payload);
        using var response = await SendAsync(host, token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().ToString());
        AssertRedacted(host, token);
    }

    /// <summary>改ざん、無署名、別アルゴリズム、custom token、重複クレームを受け入れない。</summary>
    [Theory]
    [InlineData("tampered")]
    [InlineData("wrong-key")]
    [InlineData("none")]
    [InlineData("hs256")]
    [InlineData("missing-kid")]
    [InlineData("empty-kid")]
    [InlineData("unknown-kid")]
    [InlineData("duplicate-kid")]
    [InlineData("duplicate-role")]
    [InlineData("duplicate-sub")]
    [InlineData("duplicate-provider")]
    [InlineData("custom-token")]
    [InlineData("malformed")]
    [InlineData("invalid-base64")]
    [InlineData("oversized")]
    [InlineData("jwe")]
    [InlineData("crit")]
    public async Task InvalidFormatsAndSignaturesAreRejected(string scenario)
    {
        await using var host = await CreateHostAsync();
        var payload = Payload(host.Clock).ToJsonString();
        var header = "{\"alg\":\"RS256\",\"kid\":\"key-a\",\"typ\":\"JWT\"}";
        switch (scenario)
        {
            case "none": header = "{\"alg\":\"none\",\"kid\":\"key-a\"}"; break;
            case "hs256": header = "{\"alg\":\"HS256\",\"kid\":\"key-a\"}"; break;
            case "missing-kid": header = "{\"alg\":\"RS256\"}"; break;
            case "empty-kid": header = "{\"alg\":\"RS256\",\"kid\":\"\"}"; break;
            case "unknown-kid": header = "{\"alg\":\"RS256\",\"kid\":\"unknown\"}"; break;
            case "duplicate-kid": header = "{\"alg\":\"RS256\",\"kid\":\"key-b\",\"kid\":\"key-a\"}"; break;
            case "crit": header = "{\"alg\":\"RS256\",\"kid\":\"key-a\",\"crit\":[\"unknown\"]}"; break;
            case "duplicate-role": payload = payload[..^1] + ",\"role\":\"Admin\"}"; break;
            case "duplicate-sub": payload = payload[..^1] + ",\"sub\":\"another-uid\"}"; break;
            case "duplicate-provider": payload = payload.Replace("\"sign_in_provider\":\"google.com\"", "\"sign_in_provider\":\"password\",\"sign_in_provider\":\"google.com\""); break;
            case "custom-token": payload = JsonSerializer.Serialize(new
                { iss = "test@project.iam.gserviceaccount.com", sub = "test@project.iam.gserviceaccount.com",
                    aud = "https://identitytoolkit.googleapis.com/google.identity.identitytoolkit.v1.IdentityToolkit",
                    uid = "test-firebase-uid", iat = host.Clock.GetUtcNow().ToUnixTimeSeconds(), exp = host.Clock.GetUtcNow().ToUnixTimeSeconds() + 3600 }); break;
        }
        var token = SignJson(header, payload, scenario == "wrong-key" ? keys.Second : keys.First);
        if (scenario == "tampered")
        {
            var parts = token.Split('.');
            token = parts[0] + "." + Base64UrlEncoder.Encode(payload.Replace("test-firebase-uid", "tampered-uid")) + "." + parts[2];
        }
        if (scenario == "none") token = token[..(token.LastIndexOf('.') + 1)];
        if (scenario == "malformed") token = "not.a-token.signature";
        if (scenario == "invalid-base64") token = "a.a.a";
        if (scenario == "oversized") token = new string('a', 17 * 1024) + ".a.a";
        if (scenario == "jwe") token = "e30.a.a.a.a";
        using var response = await SendAsync(host, token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertRedacted(host, token);
    }

    /// <summary>未認証は 401 とし、既存の既定スキームや handler の安全な設定を維持する。</summary>
    [Fact]
    public async Task RegistrationPreservesLegacyDefaults()
    {
        await using var host = await CreateHostAsync();
        using var response = await host.Client.GetAsync("/signed-in", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Legacy", host.App.Services.GetRequiredService<IOptions<AuthenticationOptions>>().Value.DefaultScheme);
        var options = host.App.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(FirebaseHumanDefaults.AuthenticationScheme);
        Assert.False(options.UseSecurityTokenValidators);
        Assert.False(options.MapInboundClaims);
        Assert.False(options.SaveToken);
        Assert.False(options.IncludeErrorDetails);
        Assert.Equal(TimeSpan.FromSeconds(30), options.TokenValidationParameters.ClockSkew);
    }

    /// <summary>汎用 JwtBearer 設定でも metadata 取得先や旧検証 handler を上書きさせない。</summary>
    [Fact]
    public async Task GenericSchemeConfigurationCannotEnableDiscoveryOrLegacyValidator()
    {
        await using var host = await CreateHostAsync(new()
        {
            ["Authentication:Schemes:FirebaseHuman:Authority"] = "https://attacker.invalid",
            ["Authentication:Schemes:FirebaseHuman:MetadataAddress"] = "https://attacker.invalid/metadata",
            ["Authentication:Schemes:FirebaseHuman:UseSecurityTokenValidators"] = "true"
        });
        using var response = await SendAsync(host, Sign(Payload(host.Clock)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var options = host.App.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(FirebaseHumanDefaults.AuthenticationScheme);
        Assert.Null(options.Authority);
        Assert.Empty(options.MetadataAddress);
        Assert.Null(options.ConfigurationManager);
        Assert.False(options.UseSecurityTokenValidators);
        Assert.All(host.Transport.Urls, uri => Assert.Equal(PublicKeysUrl, uri.ToString()));
    }

    /// <summary>30 秒以内の時計差だけを許可し、nbf と exp の逆転も拒否する。</summary>
    [Fact]
    public async Task LifetimeChecksUseThirtySecondsAndOrderedBounds()
    {
        await using var host = await CreateHostAsync();
        var payload = Payload(host.Clock);
        var now = host.Clock.GetUtcNow().ToUnixTimeSeconds();
        payload["iat"] = now - 3600; payload["auth_time"] = now - 3600; payload["exp"] = now - 29;
        using var accepted = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        payload["exp"] = now - 30;
        using var rejected = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        payload["exp"] = now + 10; payload["nbf"] = now + 20;
        using var reversed = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.Unauthorized, reversed.StatusCode);
    }

    /// <summary>トークンの鍵 URL を無視し、固定 URL だけへアクセスする。</summary>
    [Fact]
    public async Task TokenKeyUrlsNeverControlNetworkAccess()
    {
        await using var host = await CreateHostAsync();
        var header = "{\"alg\":\"RS256\",\"kid\":\"key-a\",\"jku\":\"https://attacker.invalid/jwks\",\"x5u\":\"http://169.254.169.254/metadata\"}";
        using var response = await SendAsync(host, SignJson(header, Payload(host.Clock).ToJsonString(), keys.First));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.All(host.Transport.Urls, uri => Assert.Equal(PublicKeysUrl, uri.ToString()));
    }

    /// <summary>未知 kid の並列更新を一回にまとめ、全 kid 共通の更新制限と鍵交代を検査する。</summary>
    [Fact]
    public async Task UnknownKidsUseSingleFlightAndGlobalRefreshLimit()
    {
        await using var host = await CreateHostAsync();
        using var warmup = await SendAsync(host, Sign(Payload(host.Clock)));
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Transport.Respond = async () => { entered.TrySetResult(); await release.Task; return KeyResponse(keys.First, "key-a"); };
        var pending = Enumerable.Range(0, 16).Select(i => SendAsync(host, Sign(Payload(host.Clock), "unknown-" + i))).ToArray();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        release.SetResult();
        foreach (var response in await Task.WhenAll(pending))
            using (response) Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(2, host.Transport.RequestCount);
        using var again = await SendAsync(host, Sign(Payload(host.Clock), "different-unknown"));
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
        Assert.Equal(2, host.Transport.RequestCount);
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        host.Transport.Respond = () => Task.FromResult(KeyResponse(keys.Second, "key-b"));
        using var rotated = await SendAsync(host, Sign(Payload(host.Clock), "key-b", keys.Second));
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        Assert.Equal(3, host.Transport.RequestCount);
    }

    /// <summary>公開鍵更新を停止しても、有効な既知鍵の並列認証は更新完了を待たない。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidCachedKeysDoNotWaitForInFlightRefresh(bool refreshFails)
    {
        await using var host = await CreateHostAsync();
        using var warmup = await SendAsync(host, Sign(Payload(host.Clock)));
        Assert.Equal(HttpStatusCode.OK, warmup.StatusCode);
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Transport.Respond = async () =>
        {
            entered.TrySetResult();
            await release.Task;
            return refreshFails ? new HttpResponseMessage(HttpStatusCode.BadGateway) : KeyResponse(keys.Second, "key-b");
        };
        var refresh = SendAsync(host, Sign(Payload(host.Clock), "key-b", keys.Second));
        Task<HttpResponseMessage>[] knownRequests = [];
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            knownRequests = Enumerable.Range(0, 8).Select(_ => SendAsync(host, Sign(Payload(host.Clock)))).ToArray();
            var responses = await Task.WhenAll(knownRequests).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            Assert.False(release.Task.IsCompleted);
            Assert.Equal(2, host.Transport.RequestCount);
        }
        finally
        {
            release.TrySetResult();
            using var updated = await refresh;
            foreach (var response in await Task.WhenAll(knownRequests)) response.Dispose();
            Assert.Equal(refreshFails ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, updated.StatusCode);
        }
        using var next = await SendAsync(host, Sign(Payload(host.Clock), refreshFails ? "key-a" : "key-b", refreshFails ? keys.First : keys.Second));
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.Equal(2, host.Transport.RequestCount);
    }

    /// <summary>更新中にキャッシュが期限切れになった場合は既知鍵でも拒否する。</summary>
    [Fact]
    public async Task CachedKeysExpiringDuringRefreshAreNotAccepted()
    {
        await using var host = await CreateHostAsync();
        host.Transport.Respond = () => Task.FromResult(KeyResponse(keys.First, "key-a", 120));
        using var warmup = await SendAsync(host, Sign(Payload(host.Clock)));
        Assert.Equal(HttpStatusCode.OK, warmup.StatusCode);
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Transport.Respond = async () =>
        {
            entered.TrySetResult();
            await release.Task;
            return new HttpResponseMessage(HttpStatusCode.BadGateway);
        };
        var refresh = SendAsync(host, Sign(Payload(host.Clock), "unknown"));
        Task<HttpResponseMessage>? known = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            host.Clock.Advance(TimeSpan.FromSeconds(60));
            known = SendAsync(host, Sign(Payload(host.Clock)));
        }
        finally
        {
            release.TrySetResult();
            using var updated = await refresh;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, updated.StatusCode);
            if (known is not null)
            {
                using var rejected = await known;
                Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
            }
        }
    }

    /// <summary>鍵取得障害は 503 とし、並列再試行を抑制して復旧後に認証できる。</summary>
    [Theory]
    [InlineData("http")]
    [InlineData("timeout")]
    [InlineData("invalid-json")]
    [InlineData("invalid-certificate")]
    [InlineData("no-cache-control")]
    [InlineData("empty-keys")]
    [InlineData("oversized")]
    [InlineData("redirect")]
    [InlineData("no-store")]
    [InlineData("zero-max-age")]
    public async Task KeyInfrastructureFailureReturnsServiceUnavailable(string scenario)
    {
        await using var host = await CreateHostAsync();
        host.Transport.Respond = () => scenario switch
        {
            "http" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)),
            "timeout" => throw new TaskCanceledException(),
            "invalid-json" => Task.FromResult(RawKeyResponse("not json")),
            "invalid-certificate" => Task.FromResult(RawKeyResponse("{\"key-a\":\"not a certificate\"}")),
            "no-cache-control" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") }),
            "empty-keys" => Task.FromResult(RawKeyResponse("{}")),
            "oversized" => Task.FromResult(RawKeyResponse(new string('a', 129 * 1024))),
            "redirect" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://attacker.invalid") } }),
            "no-store" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}"), Headers = { CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(1), NoStore = true } } }),
            "zero-max-age" => Task.FromResult(RawKeyResponse("{}", 0)),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        var token = Sign(Payload(host.Clock));
        foreach (var response in await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => SendAsync(host, token))))
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
                Assert.Equal("60", response.Headers.RetryAfter!.ToString());
                Assert.Empty(response.Headers.WwwAuthenticate);
                Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            }
        }
        Assert.Equal(1, host.Transport.RequestCount);
        AssertRedacted(host, token);
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        host.Transport.Respond = () => Task.FromResult(KeyResponse(keys.First, "key-a"));
        using var recovered = await SendAsync(host, token);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    /// <summary>有効期限内の既知鍵だけを障害時に使用し、期限切れや未知鍵を拒否する。</summary>
    [Fact]
    public async Task CachedKeysFailClosedAtExpiry()
    {
        await using var host = await CreateHostAsync();
        using var warmup = await SendAsync(host, Sign(Payload(host.Clock)));
        host.Clock.Advance(TimeSpan.FromSeconds(61));
        host.Transport.Respond = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        using var unknown = await SendAsync(host, Sign(Payload(host.Clock), "unknown"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unknown.StatusCode);
        using var known = await SendAsync(host, Sign(Payload(host.Clock)));
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        host.Clock.Advance(TimeSpan.FromHours(1));
        using var expired = await SendAsync(host, Sign(Payload(host.Clock)));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, expired.StatusCode);
    }

    /// <summary>Cache-Control、Age、Date に従い、短い正常期限の更新を未知 kid 用制限で遅らせない。</summary>
    [Theory]
    [InlineData(120, 30, false)]
    [InlineData(120, 30, true)]
    [InlineData(10, 0, false)]
    public async Task CacheLifetimeHonorsResponseHeaders(int maxAge, int age, bool useDate)
    {
        await using var host = await CreateHostAsync();
        host.Transport.Respond = () =>
        {
            var response = KeyResponse(keys.First, "key-a", maxAge);
            if (useDate) response.Headers.Date = host.Clock.GetUtcNow().AddSeconds(-age);
            else response.Headers.Age = TimeSpan.FromSeconds(age);
            return Task.FromResult(response);
        };
        using var first = await SendAsync(host, Sign(Payload(host.Clock)));
        host.Clock.Advance(TimeSpan.FromSeconds(maxAge - age - 1));
        using var cached = await SendAsync(host, Sign(Payload(host.Clock)));
        Assert.Equal(1, host.Transport.RequestCount);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        using var refreshed = await SendAsync(host, Sign(Payload(host.Clock)));
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Equal(2, host.Transport.RequestCount);
    }

    /// <summary>既定設定で Microsoft のトークンを拒否し、Google のトークンを受け入れる。</summary>
    [Fact]
    public async Task DefaultProvidersRejectMicrosoft()
    {
        await using var host = await CreateHostAsync();
        var payload = Payload(host.Clock);
        payload["firebase"]!["sign_in_provider"] = "microsoft.com";
        using var rejected = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        payload["firebase"]!["sign_in_provider"] = "google.com";
        using var accepted = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    /// <summary>Only a verified password token for the explicitly enabled project can authenticate.</summary>
    [Theory]
    [InlineData(null, Project, "true", false)]
    [InlineData("false", Project, "true", false)]
    [InlineData("TRUE", Project, "true", false)]
    [InlineData("true", null, "true", false)]
    [InlineData("true", "another-project", "true", false)]
    [InlineData("true", Project, null, false)]
    [InlineData("true", Project, "false", false)]
    [InlineData("true", Project, "\"true\"", false)]
    [InlineData("true", Project, "true", true)]
    public async Task PasswordRequiresExplicitProjectOptInAndVerifiedEmail(
        string? flag, string? project, string? verified, bool allowed)
    {
        await using var host = await CreateHostAsync(new()
        {
            ["Firebase:AllowedProviders:0"] = "google.com",
            ["Firebase:EnablePasswordLogin"] = flag,
            ["Firebase:PasswordLoginProjectId"] = project
        });
        var payload = Payload(host.Clock);
        using var google = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.OK, google.StatusCode);

        payload["firebase"]!["sign_in_provider"] = "password";
        if (verified is not null) payload["email_verified"] = JsonNode.Parse(verified);
        var token = Sign(payload);
        using var response = await SendAsync(host, token, "/reader");
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, response.StatusCode);
        AssertRedacted(host, token);
    }

    /// <summary>A valid DEV password token keeps the same signature, project, lifetime and authorization boundaries.</summary>
    [Theory]
    [InlineData("cross-project")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("signature")]
    [InlineData("uninvited")]
    public async Task PasswordLoginEnforcesExistingTokenAndReaderBoundaries(string scenario)
    {
        const string other = "other-firebase-project";
        await using var host = await CreateHostAsync(new()
        {
            ["Firebase:ProjectId"] = scenario == "cross-project" ? other : Project,
            ["Firebase:AllowedProviders:0"] = "google.com",
            ["Firebase:EnablePasswordLogin"] = "true",
            ["Firebase:PasswordLoginProjectId"] = scenario == "cross-project" ? other : Project
        });
        var payload = Payload(host.Clock);
        payload["firebase"]!["sign_in_provider"] = "password";
        payload["email_verified"] = true;
        if (scenario == "issuer") payload["iss"] = $"https://securetoken.google.com/{other}";
        if (scenario == "audience") payload["aud"] = other;
        if (scenario == "expired") payload["exp"] = host.Clock.GetUtcNow().ToUnixTimeSeconds() - 31;
        if (scenario == "uninvited")
        {
            payload.Remove("role");
            payload.Remove("app_user_id");
            payload.Remove("claims_version");
        }

        using var response = await SendAsync(host, Sign(payload, key: scenario == "signature" ? keys.Second : keys.First), "/reader");
        Assert.Equal(scenario == "uninvited" ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>登録時に空設定、URL、許可外プロバイダー、時計猶予の緩和を拒否する。</summary>
    [Theory]
    [InlineData("Firebase:ProjectId", "")]
    [InlineData("Firebase:ProjectId", "https://attacker.invalid")]
    [InlineData("Firebase:AllowedProviders:0", "microsoft.com")]
    [InlineData("Firebase:AllowedProviders:0", "password")]
    [InlineData("Firebase:ClockSkewSeconds", "300")]
    public void InvalidConfigurationIsRejected(string key, string value)
    {
        var values = new Dictionary<string, string?> { ["Firebase:ProjectId"] = Project, [key] = value };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddFirebaseHumanAuthentication(configuration));
    }

    private async Task<TestHost> CreateHostAsync(Dictionary<string, string?>? overrides = null,
        Action<WebApplicationBuilder>? configure = null, Action<WebApplication>? map = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        var logs = new CapturedLogs();
        builder.Logging.ClearProviders(); builder.Logging.AddProvider(logs);
        var clock = new TestClock();
        var transport = new KeyTransport { Respond = () => Task.FromResult(KeyResponse(keys.First, "key-a")) };
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Firebase:ProjectId"] = Project });
        if (overrides is not null) builder.Configuration.AddInMemoryCollection(overrides);
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddAuthentication("Legacy").AddJwtBearer("Legacy");
        builder.Services.AddFirebaseHumanAuthentication(builder.Configuration);
        builder.Services.AddHttpClient("FirebaseSigningKeys").ConfigurePrimaryHttpMessageHandler(() => transport);
        configure?.Invoke(builder);
        var app = builder.Build();
        app.UseAuthentication(); app.UseAuthorization();
        app.MapGet("/signed-in", (Func<HttpContext, Task<IResult>>)DescribeIdentityAsync).RequireAuthorization(FirebaseHumanDefaults.SignedInPolicy);
        app.MapGet("/reader", (Func<HttpContext, Task<IResult>>)DescribeIdentityAsync).RequireAuthorization(FirebaseHumanDefaults.ReaderPolicy);
        map?.Invoke(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new(app, app.GetTestClient(), clock, transport, logs);
    }

    private static async Task<IResult> DescribeIdentityAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync(FirebaseHumanDefaults.AuthenticationScheme);
        var identity = (System.Security.Claims.ClaimsIdentity)context.User.Identity!;
        return Results.Json(new IdentityResponse(context.User.FindFirst("sub")?.Value, context.User.FindFirst("role")?.Value,
            identity.AuthenticationType, context.User.Identities.Count(), identity.RoleClaimType,
            result.Properties?.GetTokenValue("access_token") is not null));
    }

    private static JsonObject Payload(TestClock clock) => new()
    {
        ["iss"] = $"https://securetoken.google.com/{Project}", ["aud"] = Project, ["sub"] = "test-firebase-uid",
        ["exp"] = clock.GetUtcNow().ToUnixTimeSeconds() + 3600, ["iat"] = clock.GetUtcNow().ToUnixTimeSeconds(),
        ["auth_time"] = clock.GetUtcNow().ToUnixTimeSeconds(), ["firebase"] = new JsonObject { ["sign_in_provider"] = "google.com" },
        ["role"] = "User", ["app_user_id"] = "a232b9ec-5524-483b-8d16-9c6cb388bd1f", ["claims_version"] = 1
    };

    private string Sign(JsonObject payload, string kid = "key-a", RSA? key = null) =>
        SignJson(JsonSerializer.Serialize(new { alg = "RS256", kid, typ = "JWT" }), payload.ToJsonString(), key ?? keys.First);

    internal static string SignJson(string header, string payload, RSA key)
    {
        var input = Base64UrlEncoder.Encode(header) + "." + Base64UrlEncoder.Encode(payload);
        return input + "." + Base64UrlEncoder.Encode(key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    private static async Task<HttpResponseMessage> SendAsync(TestHost host, string token, string path = "/signed-in")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    internal static HttpResponseMessage KeyResponse(RSA key, string kid, int maxAge = 3600)
    {
        var request = new CertificateRequest("CN=Firebase integration test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return RawKeyResponse(JsonSerializer.Serialize(new Dictionary<string, string> { [kid] = certificate.ExportCertificatePem() }), maxAge);
    }

    private static HttpResponseMessage RawKeyResponse(string json, int maxAge = 3600) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
        Headers = { CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromSeconds(maxAge) } }
    };

    private static void AssertRedacted(TestHost host, string token) => Assert.DoesNotContain(host.Logs.Messages,
        message => message.Contains(token, StringComparison.Ordinal) || message.Contains("test-firebase-uid", StringComparison.Ordinal));

    private sealed record IdentityResponse(string? Subject, string? Role, string? AuthenticationType, int IdentityCount, string RoleClaimType, bool TokenSaved);
    private sealed record TestHost(WebApplication App, HttpClient Client, TestClock Clock, KeyTransport Transport, CapturedLogs Logs) : IAsyncDisposable
    {
        /// <summary>テスト用ホストと HTTP クライアントを解放する。</summary>
        public async ValueTask DisposeAsync() { Client.Dispose(); await App.DisposeAsync(); }
    }
    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = InitialTime;
        /// <summary>テストの固定時刻を返す。</summary>
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan duration) => _now += duration;
    }
    private sealed class KeyTransport : HttpMessageHandler
    {
        private int _requestCount;
        internal int RequestCount => _requestCount;
        internal ConcurrentBag<Uri> Urls { get; } = [];
        internal required Func<Task<HttpResponseMessage>> Respond { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount); Urls.Add(request.RequestUri!); return Respond();
        }
    }
    private sealed class CapturedLogs : ILoggerProvider
    {
        internal ConcurrentBag<string> Messages { get; } = [];
        /// <summary>検査用 logger を生成する。</summary>
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(Messages);
        /// <summary>外部リソースは保持しない。</summary>
        public void Dispose() { }
        private sealed class CaptureLogger(ConcurrentBag<string> messages) : ILogger
        {
            /// <summary>スコープ情報は記録しない。</summary>
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            /// <summary>すべてのレベルを検査する。</summary>
            public bool IsEnabled(LogLevel logLevel) => true;
            /// <summary>メッセージと例外を検査用に保持する。</summary>
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                messages.Add(formatter(state, exception) + exception);
        }
    }
}

/// <summary>本番と無関係な二つの RSA 鍵をテスト中だけ保持する。</summary>
public sealed class FirebaseTestKeys : IDisposable
{
    /// <summary>通常の署名用鍵。</summary>
    public RSA First { get; } = RSA.Create(2048);
    /// <summary>鍵交代と異なる署名の検証用鍵。</summary>
    public RSA Second { get; } = RSA.Create(2048);
    /// <summary>秘密鍵を破棄する。</summary>
    public void Dispose() { First.Dispose(); Second.Dispose(); }
}
