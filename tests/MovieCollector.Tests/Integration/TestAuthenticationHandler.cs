using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MovieCollector.Tests.Integration;

/// <summary>
/// HTTP 結合テストのホストだけで使用する認証ハンドラー。
/// </summary>
public sealed class TestAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    /// <summary>テスト専用の認証スキーム名。</summary>
    public const string SchemeName = "Test";

    /// <summary>テスト用認証ハンドラーを生成する。</summary>
    public TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : base(options, logger, encoder)
    {
    }

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(authorization))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var user = authorization switch
        {
            "Bearer User" or "Bearer MigratedUser" => (Oid: "00000000-0000-0000-0000-000000000001", Role: "User"),
            "Bearer OtherUser" or "Bearer MigratedOtherUser" => (Oid: "00000000-0000-0000-0000-000000000002", Role: "User"),
            "Bearer Writer" => (Oid: "00000000-0000-0000-0000-000000000003", Role: "Writer"),
            "Bearer Admin" => (Oid: "00000000-0000-0000-0000-000000000004", Role: "Admin"),
            "Bearer NoRole" => (Oid: "00000000-0000-0000-0000-000000000005", Role: ""),
            _ => default,
        };

        if (user.Oid is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("不明なテスト用認証情報です。"));
        }

        var identity = new ClaimsIdentity(Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme, "sub", "role");
        var appUserId = authorization switch
        {
            "Bearer MigratedUser" => LegacyIdentityFixture.Owner.AppUserId.ToString(),
            "Bearer MigratedOtherUser" => LegacyIdentityFixture.Other.AppUserId.ToString(),
            _ => user.Oid
        };
        identity.AddClaim(new Claim("app_user_id", appUserId));
        identity.AddClaim(new Claim("sub", user.Oid));
        identity.AddClaim(new Claim("claims_version", "1"));
        if (!string.IsNullOrEmpty(user.Role))
            identity.AddClaim(new Claim("role", user.Role));

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
