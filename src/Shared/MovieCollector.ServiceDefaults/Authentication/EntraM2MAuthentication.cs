using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Web;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.Hosting;

/// <summary>Entra のサービス専用認証と認可の名前。</summary>
public static class EntraM2MDefaults
{
    internal const string DisabledRoleClaimType = "urn:movieregistry:unused-m2m-role";
    /// <summary>Client Credentials のアクセストークン専用スキーム。</summary>
    public const string AuthenticationScheme = "EntraM2M";
    /// <summary>限定したカタログ入出力のポリシー。</summary>
    public const string CatalogImportPolicy = "M2MCatalogImport";
    /// <summary>最新権限照会のポリシー。</summary>
    public const string AccessCheckPolicy = "M2MAccessCheck";
    /// <summary>Register 専用の保存済みタスク照会ポリシー。</summary>
    public const string TaskAccessCheckPolicy = "M2MTaskAccessCheck";
    /// <summary>Collector から Register へ処理中のタスクを照会するポリシー。</summary>
    public const string ImportTaskVerifyPolicy = "M2MImportTaskVerify";
    /// <summary>DB の所望値を再同期する保守ポリシー。</summary>
    public const string ClaimsReconcilePolicy = "M2MClaimsReconcile";
}

/// <summary>人間用ロールと独立した Application permission。</summary>
public static class ApplicationPermissions
{
    /// <summary>限定したカタログ入出力。</summary>
    public const string CatalogImport = "Catalog.Import";
    /// <summary>最新権限の照会。</summary>
    public const string UserAuthorizationCheck = "UserAuthorization.Check";
    /// <summary>処理中のインポートタスクの照会。</summary>
    public const string ImportTaskVerify = "ImportTask.Verify";
    /// <summary>DB の所望値の再同期。</summary>
    public const string ClaimsReconcile = "Claims.Reconcile";
}

/// <summary>既存 CCF を変更せず、明示的に利用する M2M 境界を登録する。</summary>
public static class EntraM2MAuthenticationExtensions
{
    /// <summary>固定 tenant/resource の認証と専用ポリシーを追加する。API の有効化は呼出し側で行う。</summary>
    public static IServiceCollection AddEntraM2MAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var settings = configuration.GetSection("EntraM2M").Get<EntraM2MSettings>() ?? new();
        settings.Validate();
        services.AddAuthentication().AddMicrosoftIdentityWebApi(
            options => options.MetadataAddress = settings.MetadataAddress,
            options =>
            {
                options.Instance = settings.Instance;
                options.TenantId = settings.TenantId;
                options.ClientId = settings.ResourceClientId;
            }, EntraM2MDefaults.AuthenticationScheme);
        services.PostConfigure<JwtBearerOptions>(EntraM2MDefaults.AuthenticationScheme, options =>
        {
            options.MapInboundClaims = false;
            options.SaveToken = false;
            options.IncludeErrorDetails = false;
            options.RequireHttpsMetadata = true;
            options.Authority = settings.Authority;
            options.MetadataAddress = settings.MetadataAddress;
            options.ForwardDefault = options.ForwardAuthenticate = options.ForwardChallenge = options.ForwardForbid = null;
            options.ForwardDefaultSelector = null;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                AuthenticationType = EntraM2MDefaults.AuthenticationScheme,
                ValidateIssuer = true,
                ValidIssuer = settings.ValidIssuer,
                ValidateAudience = true,
                ValidAudience = settings.Audience,
                IgnoreTrailingSlashWhenValidatingAudience = false,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                RequireExpirationTime = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = settings.CallerClaim,
                // roles は専用 handler だけが参照し、IsInRole へ公開しない。
                RoleClaimType = EntraM2MDefaults.DisabledRoleClaimType,
                IncludeTokenOnFailedValidation = false,
                LogTokenId = false,
                LogValidationExceptions = false
            };
            var previous = options.Events.OnTokenValidated;
            options.Events.OnTokenValidated = async context =>
            {
                if (!EntraM2MClaims.IsValid(context.SecurityToken, settings))
                {
                    context.Fail("M2M アクセストークンが無効です。");
                    return;
                }
                await previous(context);
            };
        });
        services.AddSingleton<IAuthorizationHandler>(new ApplicationPermissionHandler(settings));
        services.AddAuthorization(options =>
        {
            // 明示ポリシーの付け忘れは、正常な CCF でも許可しない。
            options.DefaultPolicy = options.FallbackPolicy = new AuthorizationPolicyBuilder(EntraM2MDefaults.AuthenticationScheme)
                .RequireAssertion(_ => false).Build();
            AddPolicy(options, EntraM2MDefaults.CatalogImportPolicy, ApplicationPermissions.CatalogImport);
            AddPolicy(options, EntraM2MDefaults.AccessCheckPolicy, ApplicationPermissions.UserAuthorizationCheck);
            AddPolicy(options, EntraM2MDefaults.TaskAccessCheckPolicy, ApplicationPermissions.UserAuthorizationCheck, registerOnly: true);
            AddPolicy(options, EntraM2MDefaults.ImportTaskVerifyPolicy, ApplicationPermissions.ImportTaskVerify);
            AddPolicy(options, EntraM2MDefaults.ClaimsReconcilePolicy, ApplicationPermissions.ClaimsReconcile);
        });
        return services;
    }

    private static void AddPolicy(AuthorizationOptions options, string policy, string permission, bool registerOnly = false) => options.AddPolicy(policy,
        builder => builder.AddAuthenticationSchemes(EntraM2MDefaults.AuthenticationScheme).RequireAuthenticatedUser()
            .AddRequirements(new SingleAuthenticationSchemeRequirement(EntraM2MDefaults.AuthenticationScheme),
                new ApplicationPermissionRequirement(permission, registerOnly)));
}
