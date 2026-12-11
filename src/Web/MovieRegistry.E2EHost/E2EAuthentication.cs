using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace MovieRegistry.E2EHost;

internal sealed class E2EAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string SchemeName = "E2E";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var parts = Request.Headers.Authorization.ToString().Split(' ');
        if (parts.Length != 2 || parts[0] != "Bearer")
            return Task.FromResult(AuthenticateResult.NoResult());
        if (parts[1] == "e2e-catalog")
            return Success(new ClaimsIdentity(
                [new("azp", Scenario.RegisterCaller), new("roles", ApplicationPermissions.CatalogImport)],
                EntraM2MDefaults.AuthenticationScheme, "azp", "unused"));

        var identity = parts[1].Split(':');
        if (identity.Length != 3 || !Guid.TryParse(identity[1], out _) ||
            identity[2] is not ("User" or "Writer" or "Admin" or "None"))
            return Task.FromResult(AuthenticateResult.Fail("テスト用トークンが不正です。"));
        List<Claim> claims =
        [
            new("sub", identity[1]), new("iss", Scenario.FirebaseIssuer),
            new("auth_time", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture))
        ];
        if (identity[2] != "None")
        {
            claims.Add(new("role", identity[2]));
            claims.Add(new("app_user_id", identity[1]));
            claims.Add(new("claims_version", "1"));
        }
        return Success(new ClaimsIdentity(claims, FirebaseHumanDefaults.AuthenticationScheme, "sub", "role"));
    }

    private static Task<AuthenticateResult> Success(ClaimsIdentity identity) =>
        Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
}
