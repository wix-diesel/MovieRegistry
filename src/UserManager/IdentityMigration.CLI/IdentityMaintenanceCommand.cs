using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Services;
using UserManager.API.Infrastructure.Firebase;
using UserManager.API.Infrastructures.Repository;

namespace IdentityMigration.CLI;

/// <summary>HTTP ホストを起動せず、明示した開発・テスト構成で保守操作を実行する。</summary>
internal static class IdentityMaintenanceCommand
{
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static async Task<int> ExecuteAsync(string[] args, TextWriter output, TextWriter error)
    {
        var runId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            var ct = cancellation.Token;
            var values = Parse(args);
            var mode = args[0] switch
            {
                "bootstrap-admin" => IdentityMaintenanceMode.Bootstrap,
                "bind-legacy-uid" => IdentityMaintenanceMode.Migrate,
                _ => IdentityMaintenanceMode.Recover
            };
            var request = JsonSerializer.Deserialize<IdentityMaintenanceRequest>(
                await ReadPrivateAsync(values["--request"], ct), Json);

            var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
            if (environment != Environments.Development && environment != "Testing")
                throw new ArgumentException();
            var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                DisableDefaults = true,
                EnvironmentName = environment
            });
            host.Configuration.AddEnvironmentVariables();
            var connection = host.Configuration["IDENTITY_MIGRATION_USERMANAGER"];
            var project = host.Configuration["Firebase:ProjectId"];
            if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(project) || request is null ||
                !IdentityMaintenanceService.IsValid(mode, request, project))
                throw new ArgumentException();
            host.Services.AddDbContext<UserDbContext>(builder => builder.UseSqlServer(connection));
            host.Services.AddFirebaseUserAdmin(host.Configuration, host.Environment);

            await using var services = host.Services.BuildServiceProvider();
            await using var scope = services.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            var service = new IdentityMaintenanceService(sp.GetRequiredService<UserDbContext>(),
                sp.GetRequiredService<DbContextOptions<UserDbContext>>(), sp.GetRequiredService<IFirebaseUserAdmin>(),
                sp.GetRequiredService<IClaimsSyncService>(), TimeProvider.System, project);
            var idToken = (await ReadPrivateAsync(values["--id-token-file"], ct)).Trim();

            // 標準出力へ UID や内部 ID を出さず、書き込み前に保守記録を確保する。
            await using var report = Program.OpenPrivateFile(values["--report"]);
            async Task RecordAsync(string state)
            {
                await JsonSerializer.SerializeAsync(report, new
                {
                    RunId = runId, request.OperationId, Mode = args[0], request.ProjectId, request.Uid,
                    request.OldUid, request.UserId, State = state, At = DateTimeOffset.UtcNow
                }, Json, ct);
                report.WriteByte((byte)'\n');
                report.Flush(flushToDisk: true);
            }

            await RecordAsync("Started");
            var result = await service.ExecuteAsync(mode, request, idToken, ct);
            var state = result.IsSuccessful ? result.Value.ToString()
                : (result.Error as FirebaseAdminUserError)?.Code ?? "sync_or_commit_unknown";
            await RecordAsync(state);
            if (!result.IsSuccessful)
            {
                await error.WriteLineAsync($"MaintenanceFailed RunId={runId} State={state}。保守記録と DB の受付を確認してください。");
                return 3;
            }
            await output.WriteLineAsync($"Maintenance RunId={runId} State={state}");
            return result.Value == ClaimsSyncOutcome.Synced ? 0 : 2;
        }
        catch
        {
            await error.WriteLineAsync($"MaintenanceFailed RunId={runId}。引数・構成・保守記録を確認してください。");
            return 3;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    private static async Task<string> ReadPrivateAsync(string path, CancellationToken ct)
    {
        const int maximumChars = 16 * 1024;
        using var file = File.OpenRead(path);
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(file.SafeFileHandle) &
            (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
             UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new ArgumentException();
        using var reader = new StreamReader(file);
        var chars = new char[maximumChars + 1];
        var count = await reader.ReadBlockAsync(chars, ct);
        if (count == 0 || count > maximumChars)
            throw new ArgumentException();
        return new string(chars, 0, count);
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (args.Length != 8 || args[^1] != "--apply")
            throw new ArgumentException();
        for (var i = 1; i < args.Length - 1; i += 2)
        {
            if (args[i] is not ("--request" or "--id-token-file" or "--report") ||
                string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException();
            values.Add(args[i], args[i + 1]);
        }
        return values;
    }
}
