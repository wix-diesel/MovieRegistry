using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.Hosting;

/// <summary>Firebase の人間用認証と認可の名前。</summary>
public static class FirebaseHumanDefaults
{
    /// <summary>Firebase ID トークンだけを検証するスキーム。</summary>
    public const string AuthenticationScheme = "FirebaseHuman";
    /// <summary>招待前を含む、許可プロバイダーでの認証を要求する。</summary>
    public const string SignedInPolicy = "FirebaseSignedIn";
    /// <summary>アプリ用のロールと内部 ID、バージョンを要求する。</summary>
    public const string ReaderPolicy = "HumanReader";
    /// <summary>内部 ID を持つ本人の単件編集に使用する。</summary>
    public const string PersonalWritePolicy = "HumanPersonalWrite";
    /// <summary>一般ユーザー以上の最新権限を要求する。</summary>
    public const string CurrentPolicy = "HumanCurrent";
    /// <summary>編集者以上の最新権限を要求する。</summary>
    public const string WriterCurrentPolicy = "HumanWriterCurrent";
    /// <summary>管理者の最新権限を要求する。</summary>
    public const string AdminCurrentPolicy = "HumanAdminCurrent";
}

/// <summary>既存の既定認証を変更せず FirebaseHuman を追加する。</summary>
public static class FirebaseHumanAuthenticationExtensions
{
    /// <summary>配布アプリでは Firebase Emulator 用の設定を拒否する。</summary>
    public static void RejectFirebaseEmulatorConfiguration(this IConfiguration configuration)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FIREBASE_AUTH_EMULATOR_HOST")) ||
            !string.IsNullOrEmpty(configuration["FIREBASE_AUTH_EMULATOR_HOST"]) ||
            !string.IsNullOrEmpty(configuration["Firebase:EmulatorHost"]) ||
            !string.IsNullOrEmpty(configuration["FirebaseAdmin:EmulatorHost"]))
            throw new InvalidOperationException("Firebase管理SDKのEmulator設定は許可されていません。");
    }

    /// <summary>明示的に選択する Firebase 認証と基本ポリシーを登録する。本番切替は呼出し側で管理する。</summary>
    public static IServiceCollection AddFirebaseHumanAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var settings = configuration.GetSection("Firebase").Get<FirebaseHumanSettings>() ?? new();
        settings.AllowedProviders = configuration.GetSection("Firebase:AllowedProviders").Get<string[]>()
            ?? ["google.com", "microsoft.com"];
        settings.Validate();
        settings.PasswordLoginEnabled = configuration["Firebase:EnablePasswordLogin"] == "true" &&
            configuration["Firebase:PasswordLoginProjectId"] == settings.ProjectId;
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(FirebaseSigningKeyCache.ClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
            client.MaxResponseContentBufferSize = FirebaseSigningKeyCache.MaximumResponseBytes;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.TryAddSingleton<FirebaseSigningKeyCache>();
        services.AddAuthentication().AddJwtBearer(FirebaseHumanDefaults.AuthenticationScheme);
        services.AddOptions<JwtBearerOptions>(FirebaseHumanDefaults.AuthenticationScheme)
            .Configure<FirebaseSigningKeyCache, TimeProvider>((options, keys, clock) =>
            {
                options.MapInboundClaims = false;
                options.UseSecurityTokenValidators = false;
                // 汎用 JwtBearer 設定からの自動ディスカバリーも使用しない。
                options.Authority = null;
                options.MetadataAddress = string.Empty;
                options.Configuration = null;
                options.ConfigurationManager = null!;
                options.SaveToken = false;
                options.IncludeErrorDetails = false;
                options.RefreshOnIssuerKeyNotFound = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    AuthenticationType = FirebaseHumanDefaults.AuthenticationScheme,
                    ValidateIssuer = true,
                    ValidIssuer = $"https://securetoken.google.com/{settings.ProjectId}",
                    ValidateAudience = true,
                    ValidAudience = settings.ProjectId,
                    IgnoreTrailingSlashWhenValidatingAudience = false,
                    RequireSignedTokens = true,
                    ValidateIssuerSigningKey = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    TryAllIssuerSigningKeys = false,
                    RequireExpirationTime = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = "sub",
                    RoleClaimType = "role",
                    IncludeTokenOnFailedValidation = false,
                    LogTokenId = false,
                    LogValidationExceptions = false,
                    LifetimeValidator = (notBefore, expires, _, _) =>
                        expires.HasValue && expires.Value > clock.GetUtcNow().UtcDateTime.AddSeconds(-30) &&
                        (!notBefore.HasValue || notBefore.Value <= expires.Value &&
                            notBefore.Value <= clock.GetUtcNow().UtcDateTime.AddSeconds(30))
                };
                options.TokenHandlers.Clear();
                options.TokenHandlers.Add(new FirebaseHumanTokenHandler(keys, settings, clock));
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = context =>
                    {
                        if (IsKeyFailure(context.AuthenticateFailure))
                        {
                            context.HandleResponse();
                            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                            context.Response.Headers.RetryAfter = "60";
                        }
                        return Task.CompletedTask;
                    }
                };
            });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, FirebaseHumanDocumentHandler>());
        services.AddAuthorization(options =>
        {
            options.AddPolicy(FirebaseHumanDefaults.SignedInPolicy, policy => RequireFirebaseHuman(policy));
            options.AddPolicy(FirebaseHumanDefaults.ReaderPolicy, RequireApplicationClaims);
            options.AddPolicy(FirebaseHumanDefaults.PersonalWritePolicy, RequireApplicationClaims);
            options.AddPolicy(FirebaseHumanDefaults.CurrentPolicy, policy => RequireFirebaseHuman(policy)
                .AddRequirements(new FirebaseHumanCurrentRequirement(AppRoles.User)));
            options.AddPolicy(FirebaseHumanDefaults.WriterCurrentPolicy, policy => RequireFirebaseHuman(policy)
                .AddRequirements(new FirebaseHumanCurrentRequirement(AppRoles.Writer)));
            options.AddPolicy(FirebaseHumanDefaults.AdminCurrentPolicy, policy => RequireFirebaseHuman(policy)
                .AddRequirements(new FirebaseHumanCurrentRequirement(AppRoles.Admin)));
        });
        return services;
    }

    /// <summary>HTTP Bearer と独立した Firebase ID トークンを、同じ署名・クレーム検証で判定する。</summary>
    public static async Task<TokenValidationResult> ValidateForwardedFirebaseTokenAsync(
        this IOptionsMonitor<JwtBearerOptions> options, string token, CancellationToken ct)
    {
        var firebase = options.Get(FirebaseHumanDefaults.AuthenticationScheme);
        var handler = firebase.TokenHandlers.OfType<FirebaseHumanTokenHandler>().Single();
        return await handler.ValidateTokenAsync(token, firebase.TokenValidationParameters).WaitAsync(ct);
    }

    /// <summary>Firebase の公開鍵を取得できなかったかを返す。</summary>
    public static bool FirebaseSigningKeysAreUnavailable(this TokenValidationResult result) =>
        IsKeyFailure(result.Exception);

    private static AuthorizationPolicyBuilder RequireFirebaseHuman(AuthorizationPolicyBuilder policy) => policy
        .AddAuthenticationSchemes(FirebaseHumanDefaults.AuthenticationScheme).RequireAuthenticatedUser()
        .AddRequirements(new SingleAuthenticationSchemeRequirement(FirebaseHumanDefaults.AuthenticationScheme));

    private static void RequireApplicationClaims(AuthorizationPolicyBuilder policy) => RequireFirebaseHuman(policy)
        .RequireRole(AppRoles.User, AppRoles.Writer, AppRoles.Admin)
        .RequireClaim("app_user_id").RequireClaim("claims_version");

    private static bool IsKeyFailure(Exception? exception) => exception is FirebaseSigningKeysUnavailableException ||
        exception is AggregateException aggregate && aggregate.InnerExceptions.Any(IsKeyFailure);
}

internal sealed class FirebaseHumanSettings
{
    /// <summary>固定の Firebase プロジェクト ID。</summary>
    public string ProjectId { get; set; } = "";
    /// <summary>許可する Google / Microsoft のサインイン元。</summary>
    public string[] AllowedProviders { get; set; } = [];
    internal bool PasswordLoginEnabled { get; set; }
    /// <summary>時計の許容差。採用設計の 30 秒に固定する。</summary>
    public int ClockSkewSeconds { get; set; } = 30;

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(ProjectId) || ProjectId.Length > 128 ||
            ProjectId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') || ClockSkewSeconds != 30 ||
            AllowedProviders is not { Length: > 0 } || AllowedProviders.Any(p => p is not ("google.com" or "microsoft.com")))
        {
            throw new InvalidOperationException("Firebase の ProjectId、AllowedProviders、ClockSkewSeconds を確認してください。");
        }
    }
}
