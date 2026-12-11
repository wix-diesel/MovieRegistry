using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// 各 API プロジェクトの起動処理で共通する構成を提供する拡張メソッド。
/// </summary>
public static partial class ApiStartupExtensions
{
    /// <summary>
    /// CORS の既定ポリシーを構成の Cors:AllowedOrigins から登録する。
    /// </summary>
    public static IServiceCollection AddConfiguredCors(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var allowedOrigins = configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>() ?? [];

        services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy.WithOrigins(allowedOrigins)
                      .AllowAnyHeader()
                      .AllowAnyMethod();
            });
        });

        return services;
    }

    /// <summary>
    /// NSwag の OpenAPI ドキュメントを Bearer 認証付きで登録する。
    /// </summary>
    /// <param name="title">OpenAPI ドキュメントのタイトル</param>
    public static IServiceCollection AddOpenApiDocumentWithBearer(
        this IServiceCollection services,
        string title)
    {
        services.AddOpenApiDocument(config =>
        {
            config.Title = title;
            config.AddSecurity("bearer", new NSwag.OpenApiSecurityScheme
            {
                Type = NSwag.OpenApiSecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "JWT Bearer トークンを入力してください"
            });
            config.OperationProcessors.Add(
                new NSwag.Generation.Processors.Security.AspNetCoreOperationSecurityScopeProcessor("bearer"));

            // すべての操作に bearer 要件を付与
            config.OperationProcessors.Add(
                new NSwag.Generation.Processors.Security.OperationSecurityScopeProcessor("bearer"));
        });

        return services;
    }

    /// <summary>
    /// OpenAPI ドキュメントと Swagger UI を公開し、ルート / を /swagger にリダイレクトする。
    /// 公開の可否は呼び出し側で判定する。
    /// </summary>
    public static WebApplication UseSwaggerUiWithRootRedirect(this WebApplication app)
    {
        // OpenAPI 3.0 ドキュメントの提供
        // 利用可能 URL: http://localhost:<port>/swagger/v1/swagger.json
        app.UseOpenApi();

        // Swagger UI の提供
        // 利用可能 URL: http://localhost:<port>/swagger
        app.UseSwaggerUi();

        // ルートへのアクセスを Swagger UI に転送する。
        // 副作用のあるメソッドを誤って転送しないよう GET / HEAD に限定する。
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/" &&
                (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
            {
                context.Response.Redirect("/swagger");
                return;
            }
            await next();
        });

        return app;
    }

    /// <summary>
    /// Migrations:RunOnStartup が有効な場合、起動時に未適用の EF Core マイグレーションを適用する。
    /// </summary>
    /// <typeparam name="TContext">対象の DbContext 型</typeparam>
    public static async Task ApplyPendingMigrationsAsync<TContext>(this WebApplication app)
        where TContext : DbContext
    {
        var runMigrations = app.Configuration.GetValue<bool>("Migrations:RunOnStartup");
        if (!runMigrations)
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<TContext>>();

        try
        {
            var pending = await db.Database.GetPendingMigrationsAsync();
            var pendingList = pending.ToList();
            if (pendingList.Count == 0)
            {
                LogNoMigrationsPending(logger);
                return;
            }

            LogApplyingMigrations(logger, pendingList.Count);
            await db.Database.MigrateAsync();
            LogMigrationsComplete(logger);
        }
        catch (Exception ex)
        {
            LogMigrationError(logger, ex);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "未適用のマイグレーションはありません。")]
    private static partial void LogNoMigrationsPending(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "未適用のマイグレーションを {Count} 件適用します。")]
    private static partial void LogApplyingMigrations(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "マイグレーションが完了しました。")]
    private static partial void LogMigrationsComplete(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "マイグレーションの適用中にエラーが発生しました。")]
    private static partial void LogMigrationError(ILogger logger, Exception ex);
}
