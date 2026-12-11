using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace MovieRegistry.E2EHost;

internal static class EmulatorAuthentication
{
    internal const string ProjectId = "demo-movie-registry";

    internal static void UseEmulatorTokens(IServiceCollection services)
    {
        // 固定したデモプロジェクトの無署名トークンはループバックの E2E ホスト内だけで使用する。
        services.PostConfigure<JwtBearerOptions>(FirebaseHumanDefaults.AuthenticationScheme, options =>
        {
            options.TokenHandlers.Clear();
            options.TokenHandlers.Add(new JsonWebTokenHandler { MapInboundClaims = false });
            options.TokenValidationParameters.RequireSignedTokens = false;
            options.TokenValidationParameters.ValidateIssuerSigningKey = false;
            options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.None];
        });
    }
}
