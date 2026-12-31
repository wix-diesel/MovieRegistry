using MovieCollector.Shared.Authorization;
using MovieRegistry.Import.API.Application.Background;

namespace MovieRegistry.Import.API.Cli;

internal static class ImportJobCommand
{
    internal const string Command = "import";
    private const string Usage = "dotnet MovieRegistry.Import.API.dll import --task-id <TaskId>";

    internal static bool TryParse(string[] args, out Guid taskId)
    {
        taskId = default;
        return args is ["--task-id", var id] && Guid.TryParseExact(id, "D", out taskId) && taskId != Guid.Empty;
    }

    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is ["--help"] or ["-h"])
        {
            Console.WriteLine(Usage);
            return 0;
        }
        if (!TryParse(args, out var taskId))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                ContentRootPath = AppContext.BaseDirectory
            });
            builder.Configuration.RejectFirebaseEmulatorConfiguration();
            Program.AddImportPersistence(builder.Services, builder.Configuration);
            Program.AddImportExecution(builder.Services, builder.Configuration, builder.Environment);
            builder.Services.AddUserAuthorizationClient(builder.Configuration, builder.Environment);
            using var host = builder.Build();
            await host.StartAsync();
            var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
            try
            {
                var executor = host.Services.GetRequiredService<ImportJobExecutor>();
                var time = host.Services.GetRequiredService<TimeProvider>();
                var started = time.GetTimestamp();
                var delay = TimeSpan.FromSeconds(5);
                while (true)
                {
                    var result = await executor.ExecuteAsync(taskId, stopping);
                    stopping.ThrowIfCancellationRequested();
                    if (result is not ImportJobOutcome.Busy || time.GetElapsedTime(started) >= TimeSpan.FromMinutes(15))
                        return result switch
                        {
                            ImportJobOutcome.Completed => 0,
                            ImportJobOutcome.PermanentFailure => 2,
                            _ => 1
                        };

                    await Task.Delay(delay, time, stopping);
                    delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
                }
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return 130;
            }
            finally
            {
                await host.StopAsync();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"インポートジョブを開始できませんでした ({ex.GetType().Name})。");
            return 2;
        }
    }
}
