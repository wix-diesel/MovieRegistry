using Azure.Core;
using Azure.Identity;
using MovieRegistry.Import.API.Application.Background;

namespace MovieRegistry.Import.API.Application.Services;

internal static class ImportJobRegistration
{
    internal static void AddImportJobLaunching(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment, bool executionEnabled)
    {
        var mode = configuration["ImportJob:ExecutionMode"];
        if (mode is null && (environment.IsDevelopment() || environment.IsEnvironment("Testing")))
            mode = "Local";

        switch (mode)
        {
            case "Local":
                services.AddSingleton<IImportJobLauncher, LocalImportJobLauncher>();
                if (configuration.GetValue("ImportJob:RunLocalWorker", true))
                {
                    services.AddSingleton<IMovieImportQueue, MovieImportQueue>();
                    if (executionEnabled)
                        services.AddHostedService<MovieImportBackgroundService>();
                }
                services.AddHostedService(provider => provider.GetRequiredService<ImportPayloadCleanupService>());
                break;
            case "AzureContainerAppsJob" when executionEnabled:
                services.AddSingleton(ImportJobAzureSettings.FromConfiguration(configuration));
                services.AddSingleton<TokenCredential>(_ => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));
#pragma warning disable EXTEXP0001
                services.AddHttpClient("ArmImportJob", client =>
                    client.BaseAddress = new Uri("https://management.azure.com"))
                    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                    .RemoveAllResilienceHandlers()
#pragma warning restore EXTEXP0001
                    .RemoveAllLoggers();
                services.AddTransient<IImportJobLauncher>(provider => new AzureImportJobLauncher(
                    provider.GetRequiredService<IHttpClientFactory>().CreateClient("ArmImportJob"),
                    provider.GetRequiredService<TokenCredential>(), provider.GetRequiredService<ImportJobAzureSettings>()));
                break;
            case "AzureContainerAppsJob":
                throw new InvalidOperationException("Azure ジョブには内部カタログと実行時認可の設定が必要です。");
            default:
                throw new InvalidOperationException("ImportJob:ExecutionMode に Local または AzureContainerAppsJob を明示してください。");
        }

        services.AddScoped<ImportJobDispatch>();
    }
}
