using UserManager.API.Application.Services;
using UserManager.API.Infrastructure.Firebase;

namespace UserManager.API.Cli;

/// <summary>HTTP ホストを起動せず、期限に達した Claims 同期予定を一度だけ処理する。</summary>
internal static class ClaimsSyncJob
{
    internal const string Command = "claims-sync";
    private const int BatchLimit = 50;
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(120);

    internal static async Task<int> RunAsync(string[] args, Action<HostApplicationBuilder>? configure = null,
        TimeSpan? timeout = null)
    {
        if (args is ["--help"])
        {
            Console.WriteLine("Usage: dotnet UserManager.API.dll claims-sync");
            return 0;
        }

        if (args.Length != 0)
        {
            Console.Error.WriteLine("Claims 同期ジョブの引数が不正です。claims-sync --help を参照してください。");
            return 1;
        }

        using var deadline = new CancellationTokenSource(timeout ?? RunTimeout);
        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                ContentRootPath = AppContext.BaseDirectory,
            });
            builder.Logging.ClearProviders();
            builder.Logging.AddSimpleConsole(options => options.SingleLine = true);
            // DB や SDK の診断ログを抑止し、同期側の安全なコードと集計だけを出力する。
            builder.Services.PostConfigure<LoggerFilterOptions>(options =>
            {
                options.Rules.Clear();
                options.Rules.Add(new LoggerFilterRule(null, typeof(ClaimsSyncJob).FullName, LogLevel.Information, null));
                options.Rules.Add(new LoggerFilterRule(null, typeof(ClaimsSyncService).FullName, LogLevel.Warning, null));
                options.MinLevel = LogLevel.None;
            });
            configure?.Invoke(builder);

            builder.Services.AddFirebaseUserAdmin(builder.Configuration, builder.Environment);
            if (!builder.Configuration.GetValue<bool>("FirebaseAdmin:Enabled"))
                throw new InvalidOperationException("Firebase 管理が無効です。");
            Program.AddCosmosDatabase(builder.Services, builder.Configuration, builder.Environment);

            using var host = builder.Build();
            await host.StartAsync(deadline.Token);
            var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
            using var run = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, stopping);
            try
            {
                await using var scope = host.Services.CreateAsyncScope();
                return await RunBatchAsync(scope.ServiceProvider, run.Token);
            }
            finally
            {
                await host.StopAsync();
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            Console.Error.WriteLine("Claims 同期ジョブは実行期限に達しました。");
            return 2;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Claims 同期ジョブの実行に失敗しました。設定、資格情報、DB 接続を確認してください。");
            return 1;
        }
    }

    private static async Task<int> RunBatchAsync(IServiceProvider services, CancellationToken ct)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ClaimsSyncJob).FullName!);
        var repository = services.GetRequiredService<IClaimsSyncStateRepository>();
        var sync = services.GetRequiredService<IClaimsSyncService>();
        var clock = services.GetRequiredService<TimeProvider>();
        var outcomes = new Dictionary<ClaimsSyncOutcome, int>();
        var selected = 0;
        var completed = 0;
        var dbFailures = 0;
        var interrupted = false;

        try
        {
            ct.ThrowIfCancellationRequested();
            var candidates = await repository.GetDueAsync(clock.GetUtcNow().UtcDateTime, BatchLimit, ct);
            selected = candidates.Count;
            foreach (var candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();
                // 選出時の状態は使わず、共通の同期処理で排他と最新の目標を確認する。
                var result = await sync.SyncAsync(candidate.UserId, ct: ct);
                if (result.IsSuccessful)
                    outcomes[result.Value] = outcomes.GetValueOrDefault(result.Value) + 1;
                else
                    dbFailures++;
                completed++;
            }
            return dbFailures == 0 ? 0 : 1;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            interrupted = true;
            return 2;
        }
        finally
        {
            logger.LogInformation(
                "Claims 同期ジョブ集計 Selected={Selected} Synced={Synced} NoWork={NoWork} Deferred={Deferred} " +
                "Busy={Busy} Superseded={Superseded} Error={Error} Unknown={Unknown} DbFailures={DbFailures} " +
                "Incomplete={Incomplete} Interrupted={Interrupted}",
                selected, outcomes.GetValueOrDefault(ClaimsSyncOutcome.Synced),
                outcomes.GetValueOrDefault(ClaimsSyncOutcome.NoWork), outcomes.GetValueOrDefault(ClaimsSyncOutcome.Deferred),
                outcomes.GetValueOrDefault(ClaimsSyncOutcome.Busy), outcomes.GetValueOrDefault(ClaimsSyncOutcome.Superseded),
                outcomes.GetValueOrDefault(ClaimsSyncOutcome.Error), outcomes.GetValueOrDefault(ClaimsSyncOutcome.Unknown),
                dbFailures, selected - completed, interrupted);
        }
    }
}
