using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DotNext;
using FirebaseAdmin;
using FirebaseAdmin.Auth;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Logging;
using UserManager.API.Application.Errors;
using UserManager.API.Infrastructure.Firebase;

namespace UserManager.Tests.Firebase;

/// <summary>本物の管理SDKをfake HTTPと独立した署名鍵で検証する。</summary>
[Collection("Firebase Admin environment")]
public sealed class FirebaseUserAdminTests
{
    /// <summary>読取り、Claims置換と全削除、停止、再開、失効のSDK要求を確認する。</summary>
    [Fact]
    public async Task SdkCallsUseExplicitProjectAndExpectedPayloads()
    {
        using var fixture = new SdkFixture();
        var ct = TestContext.Current.CancellationToken;
        var snapshot = (await fixture.Admin.GetUserAsync(SdkFixture.Uid, ct)).Value;
        Assert.Equal(SdkFixture.Uid, snapshot.Uid);
        Assert.Equal("synthetic@example.test", snapshot.Email);
        Assert.True(snapshot.EmailVerified);
        Assert.False(snapshot.Disabled);
        Assert.Equal("User", snapshot.CustomClaims["role"]);
        Assert.Equal(1L, Assert.IsType<long>(snapshot.CustomClaims["claims_version"]));
        Assert.Equal(DateTimeOffset.UnixEpoch, snapshot.TokensValidAfter);
        Assert.True((await fixture.Admin.SetCustomClaimsAsync(SdkFixture.Uid, new Dictionary<string, object>
        {
            ["role"] = "Writer", ["app_user_id"] = "11111111-1111-1111-1111-111111111111", ["claims_version"] = 2
        }, ct)).Value);
        Assert.True((await fixture.Admin.SetCustomClaimsAsync(SdkFixture.Uid, new Dictionary<string, object>(), ct)).Value);
        Assert.True((await fixture.Admin.SetDisabledAsync(SdkFixture.Uid, true, ct)).Value);
        Assert.True((await fixture.Admin.SetDisabledAsync(SdkFixture.Uid, false, ct)).Value);
        Assert.True((await fixture.Admin.RevokeRefreshTokensAsync(SdkFixture.Uid, ct)).Value);
        var requests = fixture.Requests;
        Assert.Equal(8, requests.Count);
        Assert.All(requests, request => Assert.StartsWith($"https://identitytoolkit.googleapis.com/v1/projects/{CredentialFile.Project}/accounts:", request.Url));
        Assert.All(requests, request => Assert.Equal("POST", request.Method));
        using var lookup = JsonDocument.Parse(requests[0].Body);
        Assert.Equal(SdkFixture.Uid, lookup.RootElement.GetProperty("localId")[0].GetString());
        var updates = requests.Where(r => r.Url.EndsWith("accounts:update", StringComparison.Ordinal)).ToArray();
        Assert.Equal(5, updates.Length);
        using var claims = JsonDocument.Parse(updates[0].Body);
        using var attributes = JsonDocument.Parse(claims.RootElement.GetProperty("customAttributes").GetString()!);
        Assert.Equal("Writer", attributes.RootElement.GetProperty("role").GetString());
        Assert.Equal(2, attributes.RootElement.GetProperty("claims_version").GetInt32());
        using var clear = JsonDocument.Parse(updates[1].Body);
        Assert.Equal("{}", clear.RootElement.GetProperty("customAttributes").GetString());
        using var disable = JsonDocument.Parse(updates[2].Body);
        Assert.True(disable.RootElement.GetProperty("disableUser").GetBoolean());
        using var enable = JsonDocument.Parse(updates[3].Body);
        Assert.False(enable.RootElement.GetProperty("disableUser").GetBoolean());
        using var revoke = JsonDocument.Parse(updates[4].Body);
        Assert.True(revoke.RootElement.GetProperty("validSince").GetInt64() > DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds());
    }

    /// <summary>有効な署名でもSDKの失効照会と停止照会を通過しなければ本人と認めない。</summary>
    [Theory]
    [InlineData("active", true, null)]
    [InlineData("revoked", false, FirebaseAdminFailure.TokenRevoked)]
    [InlineData("disabled", false, FirebaseAdminFailure.UserDisabled)]
    [InlineData("refreshed-after-revoke", false, FirebaseAdminFailure.TokenRevoked)]
    public async Task VerifyAlwaysChecksRevocationAndDisabledState(string state, bool success, FirebaseAdminFailure? failure)
    {
        using var fixture = new SdkFixture();
        fixture.Disabled = state == "disabled";
        fixture.ValidSince = state == "revoked" ? DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds() :
            state == "refreshed-after-revoke" ? DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds() : 0;
        var result = await fixture.Admin.VerifyIdTokenAsync(fixture.Token(state), TestContext.Current.CancellationToken);
        Assert.Equal(success, result.IsSuccessful);
        if (success)
        {
            Assert.Equal(SdkFixture.Uid, result.Value.Uid);
            var provider = Assert.Single(result.Value.Providers);
            Assert.Equal("google.com", provider.Provider);
            Assert.Equal("synthetic-provider-subject", provider.Subject);
        }
        else
        {
            Assert.Equal(failure, Failure(result));
        }
        Assert.Contains(fixture.Requests, r => r.Url.EndsWith("accounts:lookup", StringComparison.Ordinal));
    }

    /// <summary>署名、project、期限、unsigned、形式不正のトークンを拒否する。</summary>
    [Theory]
    [InlineData("wrong-project")]
    [InlineData("expired")]
    [InlineData("unsigned")]
    [InlineData("wrong-signature")]
    [InlineData("malformed")]
    public async Task InvalidTokensAreRejectedWithoutEchoingInput(string kind)
    {
        using var fixture = new SdkFixture();
        var token = kind == "malformed" ? "synthetic-raw-token-marker" : fixture.Token(kind);
        var result = await fixture.Admin.VerifyIdTokenAsync(token, TestContext.Current.CancellationToken);
        Assert.False(result.IsSuccessful);
        Assert.Contains(Failure(result), new[] { FirebaseAdminFailure.InvalidArgument, FirebaseAdminFailure.InvalidToken });
        Assert.DoesNotContain(token, result.Error!.ToString());
        Assert.DoesNotContain("synthetic-raw-token-marker", fixture.Logger.Text);
        Assert.DoesNotContain(fixture.Requests, r => r.Url.EndsWith("accounts:lookup", StringComparison.Ordinal));
    }

    /// <summary>SDKのエラー本文・例外・HTTP障害を固定種別に変換し秘密値を捨てる。</summary>
    [Theory]
    [InlineData(400, "USER_NOT_FOUND", FirebaseAdminFailure.UserNotFound)]
    [InlineData(403, "PERMISSION_DENIED", FirebaseAdminFailure.PermissionDenied)]
    [InlineData(400, "synthetic-secret-marker", FirebaseAdminFailure.Unavailable)]
    [InlineData(0, "synthetic-secret-marker", FirebaseAdminFailure.Unavailable)]
    public async Task SdkErrorsAreRedacted(int status, string message, FirebaseAdminFailure expected)
    {
        using var fixture = new SdkFixture();
        fixture.ErrorStatus = status;
        fixture.ErrorMessage = message;
        var result = await fixture.Admin.GetUserAsync(SdkFixture.Uid, TestContext.Current.CancellationToken);
        Assert.False(result.IsSuccessful);
        var error = Assert.IsType<FirebaseAdminOperationException>(result.Error);
        Assert.Equal(expected, error.Failure);
        Assert.Null(error.InnerException);
        Assert.Empty(error.Data);
        Assert.DoesNotContain("synthetic-secret-marker", error.ToString());
        Assert.DoesNotContain("synthetic-secret-marker", fixture.Logger.Text);
        Assert.DoesNotContain(SdkFixture.Uid, fixture.Logger.Text);
        Assert.DoesNotContain("synthetic-access-token", fixture.Logger.Text);
        Assert.All(fixture.Logger.Exceptions, ex => Assert.Null(ex));
    }

    /// <summary>全操作の障害を安全なResultへ変換する。書込みの自動補償はしない。</summary>
    [Theory]
    [InlineData("claims")]
    [InlineData("disable")]
    [InlineData("enable")]
    [InlineData("revoke")]
    [InlineData("verify")]
    public async Task EveryOperationSanitizesExternalFailure(string operation)
    {
        using var fixture = new SdkFixture { ErrorStatus = 403, ErrorMessage = "synthetic-secret-marker" };
        var ct = TestContext.Current.CancellationToken;
        Exception? error = operation switch
        {
            "claims" => (await fixture.Admin.SetCustomClaimsAsync(SdkFixture.Uid, new Dictionary<string, object>(), ct)).Error,
            "disable" => (await fixture.Admin.SetDisabledAsync(SdkFixture.Uid, true, ct)).Error,
            "enable" => (await fixture.Admin.SetDisabledAsync(SdkFixture.Uid, false, ct)).Error,
            "revoke" => (await fixture.Admin.RevokeRefreshTokensAsync(SdkFixture.Uid, ct)).Error,
            _ => (await fixture.Admin.VerifyIdTokenAsync(fixture.Token(), ct)).Error
        };
        Assert.IsType<FirebaseAdminOperationException>(error);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("synthetic-secret-marker", error.ToString());
        Assert.DoesNotContain("synthetic-secret-marker", fixture.Logger.Text);
    }

    /// <summary>空UID、長すぎるUID、予約Claimsと過大ClaimsをSDK境界で拒否する。</summary>
    [Theory]
    [InlineData("empty-uid")]
    [InlineData("long-uid")]
    [InlineData("reserved-claim")]
    [InlineData("large-claim")]
    public async Task InvalidArgumentsDoNotReachNetwork(string kind)
    {
        using var fixture = new SdkFixture();
        var result = await fixture.Admin.SetCustomClaimsAsync(kind == "empty-uid" ? "" : kind == "long-uid" ? new string('u', 129) : SdkFixture.Uid,
            kind == "reserved-claim" ? new Dictionary<string, object> { ["sub"] = "synthetic-uid" } :
            kind == "large-claim" ? new Dictionary<string, object> { ["data"] = new string('x', 1001) } : [], TestContext.Current.CancellationToken);
        Assert.Equal(FirebaseAdminFailure.InvalidArgument, Failure(result));
        Assert.Empty(fixture.Requests);
    }

    /// <summary>呼出し元のキャンセルは秘密を含まないキャンセルとして伝える。</summary>
    [Fact]
    public async Task CancellationIsPropagatedWithoutSdkException()
    {
        using var fixture = new SdkFixture();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.Admin.GetUserAsync(SdkFixture.Uid, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Null(error.InnerException);
        Assert.Empty(fixture.Requests);
    }

    /// <summary>更新の応答が不明でも SDK が同じリクエストを内部再送しない。</summary>
    [Fact]
    public async Task SdkDoesNotReplayAmbiguousWrite()
    {
        using var fixture = new SdkFixture { ErrorStatus = 503 };
        var result = await fixture.Admin.RevokeRefreshTokensAsync(SdkFixture.Uid, TestContext.Current.CancellationToken);

        Assert.Equal(FirebaseAdminFailure.Unavailable, Failure(result));
        Assert.Single(fixture.Requests);
    }

    private static FirebaseAdminFailure Failure<T>(Result<T> result)
        => Assert.IsType<FirebaseAdminOperationException>(result.Error).Failure;
}

internal sealed class SdkFixture : IDisposable
{
    internal const string Uid = "synthetic-firebase-user";
    private readonly RSA _key = RSA.Create(2048);
    private readonly X509Certificate2 _certificate;
    private readonly FirebaseApp _app;
    internal List<(string Url, string Method, string Body)> Requests { get; } = [];
    internal CapturingLogger<FirebaseUserAdmin> Logger { get; } = new();
    internal FirebaseUserAdmin Admin { get; }
    internal bool Disabled { get; set; }
    internal bool SigningKeysUnavailable { get; set; }
    internal long ValidSince { get; set; }
    internal int? ErrorStatus { get; set; }
    internal string ErrorMessage { get; set; } = "";
    internal Func<Task>? BeforeLookup { get; set; }

    internal SdkFixture()
    {
        _certificate = new CertificateRequest("CN=Firebase Admin Tests", _key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
        _app = FirebaseApp.Create(new AppOptions
        {
            ProjectId = CredentialFile.Project,
            Credential = GoogleCredential.FromAccessToken("synthetic-access-token"),
            HttpClientFactory = new FirebaseAdminHttpClientFactory(_ => CreateTransport())
        }, $"admin-tests-{Guid.NewGuid():N}");
        Admin = new FirebaseUserAdmin(FirebaseAuth.GetAuth(_app), Logger);
    }

    internal HttpMessageHandler CreateTransport() => new FakeHandler(this);

    internal string Token(string kind = "valid", Guid? appUserId = null, string? role = null,
        long? version = null, string uid = Uid, long? authTime = null, string provider = "google.com",
        DateTimeOffset? nowOverride = null, bool? emailVerified = null)
    {
        var now = (nowOverride ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var header = Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = kind == "unsigned" ? "none" : "RS256", kid = "test-key" }));
        var claims = new Dictionary<string, object>
        {
            ["aud"] = kind == "wrong-project" ? "other-project" : CredentialFile.Project,
            ["iss"] = $"https://securetoken.google.com/{CredentialFile.Project}",
            ["sub"] = uid,
            ["iat"] = now - 30,
            ["exp"] = kind == "expired" ? now - 600 : now + 1800,
            ["auth_time"] = authTime ?? (kind == "refreshed-after-revoke" ? now - 300 : now - 30),
            ["firebase"] = new { sign_in_provider = provider }
        };
        if (appUserId.HasValue) claims["app_user_id"] = appUserId.Value;
        if (role is not null) claims["role"] = role;
        if (version.HasValue) claims["claims_version"] = version.Value;
        if (emailVerified.HasValue) claims["email_verified"] = emailVerified.Value;
        var payload = Encode(JsonSerializer.SerializeToUtf8Bytes(claims));
        var bytes = Encoding.UTF8.GetBytes($"{header}.{payload}");
        using var wrongKey = kind == "wrong-signature" ? RSA.Create(2048) : null;
        var signature = kind == "unsigned" ? "" : Encode((wrongKey ?? _key).SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        return $"{header}.{payload}.{signature}";
    }

    private static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((url, request.Method.Method, body));
        if (url.StartsWith("https://www.googleapis.com/robot/v1/metadata/x509/", StringComparison.Ordinal))
        {
            if (SigningKeysUnavailable) return new(HttpStatusCode.ServiceUnavailable);
            var keys = Json(new Dictionary<string, string> { ["test-key"] = _certificate.ExportCertificatePem() });
            keys.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(1) };
            return keys;
        }
        if (url != $"https://identitytoolkit.googleapis.com/v1/projects/{CredentialFile.Project}/accounts:lookup" &&
            url != $"https://identitytoolkit.googleapis.com/v1/projects/{CredentialFile.Project}/accounts:update")
            throw new InvalidOperationException("想定外の外部接続をfakeが拒否しました。");
        if (ErrorStatus == 0) throw new HttpRequestException(ErrorMessage);
        if (ErrorStatus.HasValue) return Json(new { error = new { message = ErrorMessage } }, (HttpStatusCode)ErrorStatus.Value);
        if (url.EndsWith("accounts:lookup", StringComparison.Ordinal))
        {
            if (BeforeLookup is not null) await BeforeLookup();
            return Json(new
            {
                users = new[] { new { localId = Uid, disabled = Disabled, validSince = ValidSince.ToString(),
                    email = "synthetic@example.test", emailVerified = true,
                    providerUserInfo = new[] { new { providerId = "google.com", rawId = "synthetic-provider-subject", email = "synthetic@example.test" } },
                    customAttributes = "{\"role\":\"User\",\"claims_version\":1}" } }
            });
        }
        return Json(new { localId = Uid });
    }

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    /// <summary>試験専用のSDKと署名鍵を解放する。</summary>
    public void Dispose()
    {
        _app.Delete();
        _certificate.Dispose();
        _key.Dispose();
    }

    private sealed class FakeHandler(SdkFixture fixture) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fixture.RespondAsync(request, cancellationToken);
    }
}

internal sealed class CapturingLogger<T> : ILogger<T>
{
    internal List<Exception?> Exceptions { get; } = [];
    internal string Text { get; private set; } = "";
    /// <summary>試験用のログスコープ。</summary>
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    /// <summary>全レベルを記録して漏洩を検査する。</summary>
    public bool IsEnabled(LogLevel logLevel) => true;
    /// <summary>例外と表示文字列を検査用に保持する。</summary>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Exceptions.Add(exception);
        Text += formatter(state, exception);
    }
}
