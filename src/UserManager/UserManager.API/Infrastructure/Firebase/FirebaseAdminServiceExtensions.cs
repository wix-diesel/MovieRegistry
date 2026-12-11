using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UserManager.API.Application.Services;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Infrastructure.Firebase;

/// <summary>UserManagerに限定したFirebase管理SDKの登録。</summary>
public static class FirebaseAdminServiceExtensions
{
    /// <summary>既定無効の管理SDKを明示構成で登録する。</summary>
    public static IServiceCollection AddFirebaseUserAdmin(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var settings = FirebaseAdminSettings.Read(configuration);
        if (!settings.Enabled) return services;

        services.AddSingleton(settings);
        services.AddSingleton(sp => new FirebaseAdminApp(sp.GetRequiredService<FirebaseAdminSettings>()));
        services.TryAddSingleton<IFirebaseUserAdmin>(sp => new FirebaseUserAdmin(
            sp.GetRequiredService<FirebaseAdminApp>().Auth,
            sp.GetRequiredService<ILogger<FirebaseUserAdmin>>()));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IClaimsSyncService>(sp => new ClaimsSyncService(
            new ClaimsSyncExecutionRepository(sp.GetRequiredService<DbContextOptions<UserDbContext>>()),
            sp.GetRequiredService<IFirebaseUserAdmin>(),
            $"https://securetoken.google.com/{settings.ProjectId}",
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<ClaimsSyncService>>()));
        services.AddHostedService<FirebaseAdminStartup>();
        return services;
    }

    private sealed class FirebaseAdminStartup(IServiceProvider services) : IHostedService
    {
        /// <summary>最初のリクエスト前に資格情報を検証する。テストでは公開境界をfakeへ差し替えられる。</summary>
        public Task StartAsync(CancellationToken cancellationToken)
        {
            _ = services.GetRequiredService<IFirebaseUserAdmin>();
            return Task.CompletedTask;
        }

        /// <summary>リソース解放はDIのsingleton所有者に任せる。</summary>
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
