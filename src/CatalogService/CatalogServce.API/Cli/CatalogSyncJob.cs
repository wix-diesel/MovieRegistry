using MovieRegistry.Catalog.API.Application.Background;

namespace MovieRegistry.Catalog.API.Cli;

/// <summary>
/// カタログ API と同じ同期処理のうち、指定された 1 種類を単発で実行します。
/// </summary>
internal static class CatalogSyncJob
{
    internal const string Command = "sync";
    private const string Usage = "dotnet CatalogServce.API.dll sync <tmdb-review-score|imdb-review-score|wikidata-link|watch-provider>";

    internal static async Task<int> RunAsync(string[] args, Action<HostApplicationBuilder>? configure = null)
    {
        if (args is ["--help"] or ["-h"])
        {
            Console.WriteLine(Usage);
            return 0;
        }

        var workerType = args switch
        {
            ["tmdb-review-score"] => typeof(TmdbReviewScorePollingService),
            ["imdb-review-score"] => typeof(ImdbReviewScorePollingService),
            ["wikidata-link"] => typeof(WikidataLinkPollingService),
            ["watch-provider"] => typeof(MovieWatchProviderPollingService),
            _ => null
        };
        if (workerType is null)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                ContentRootPath = AppContext.BaseDirectory,
            });
            builder.AddServiceDefaults();
            Program.RegisterSyncServices(builder);
            builder.Services.AddSingleton(typeof(PollingBackgroundServiceBase), workerType);
            configure?.Invoke(builder);

            using var host = builder.Build();
            await host.StartAsync();
            var stoppingToken = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
            try
            {
                var worker = host.Services.GetRequiredService<PollingBackgroundServiceBase>();
                var success = await worker.RunSingleSyncAsync(stoppingToken);
                stoppingToken.ThrowIfCancellationRequested();
                return success ? 0 : 1;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return 130;
            }
            finally
            {
                await host.StopAsync();
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"カタログ同期ジョブの実行に失敗しました ({exception.GetType().Name})。設定とログを確認してください。");
            return 1;
        }
    }
}
