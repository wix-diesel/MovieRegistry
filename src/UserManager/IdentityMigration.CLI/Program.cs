using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using UserManager.API.Infrastructures.Repository;

namespace IdentityMigration.CLI;

/// <summary>既存認証を起動せず、保守用接続だけで移行CLIを実行する。</summary>
internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    private static async Task<int> Main(string[] args) => await ExecuteAsync(args, Console.Out, Console.Error);

    internal static async Task<int> ExecuteAsync(string[] args, TextWriter output, TextWriter error)
    {
        if (args.SequenceEqual(new[] { "--help" }))
        {
            await output.WriteLineAsync("IdentityMigration --report <new-file> [--new-users <json-file>] [--apply --expect <fingerprint> --journal <new-file>]\n接続: IDENTITY_MIGRATION_USERMANAGER / IDENTITY_MIGRATION_COLLECTOR 環境変数。既定dry-run。apply時は全writerを保守停止してください。");
            await output.WriteLineAsync("IdentityMigration <bootstrap-admin|bind-legacy-uid|recover-uid> --request <private-json> --id-token-file <private-file> --report <new-private-file> --apply");
            return 0;
        }
        if (args.FirstOrDefault() is "bootstrap-admin" or "bind-legacy-uid" or "recover-uid")
            return await IdentityMaintenanceCommand.ExecuteAsync(args, output, error);

        FileStream? journal = null;
        var runId = Guid.NewGuid();
        try
        {
            var options = Parse(args);
            var apply = options.ContainsKey("--apply");
            if (!options.TryGetValue("--report", out var reportPath) ||
                apply != options.ContainsKey("--expect") || apply != options.ContainsKey("--journal"))
                throw new ArgumentException();
            if (apply && (options["--expect"] is not { Length: 64 } fingerprint || fingerprint.Any(c => !Uri.IsHexDigit(c))))
                throw new ArgumentException();
            var newUsers = options.TryGetValue("--new-users", out var path)
                ? JsonSerializer.Deserialize<Guid[]>(await File.ReadAllTextAsync(path!), Json) ?? throw new ArgumentException()
                : [];
            var userConnection = Environment.GetEnvironmentVariable("IDENTITY_MIGRATION_USERMANAGER");
            var collectorConnection = Environment.GetEnvironmentVariable("IDENTITY_MIGRATION_COLLECTOR");
            if (string.IsNullOrWhiteSpace(userConnection) || string.IsNullOrWhiteSpace(collectorConnection)) throw new ArgumentException();
            // 出力先を先に排他的に確保し、上書きや権限エラーがある状態でDBを更新しない。
            await using var report = OpenPrivateFile(reportPath!);
            if (apply) journal = OpenPrivateFile(options["--journal"]!);
            void Audit(string state)
            {
                var line = JsonSerializer.Serialize(new { RunId = runId, At = DateTimeOffset.UtcNow, State = state, Fingerprint = options.GetValueOrDefault("--expect") });
                journal!.Write(Encoding.UTF8.GetBytes(line + "\n"));
                journal.Flush(flushToDisk: true);
            }
            if (apply) Audit("Started");
            using var cancellation = new CancellationTokenSource();
            ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
            Console.CancelKeyPress += cancel;
            try
            {
                await using var users = new UserDbContext(new DbContextOptionsBuilder<UserDbContext>().UseSqlServer(userConnection).Options);
                await using var collector = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>().UseSqlServer(collectorConnection).Options);
                var result = await new IdentityMigrationService(users, collector).RunAsync(newUsers,
                    options.GetValueOrDefault("--expect"), apply ? Audit : null, cancellation.Token);
                if (!result.IsSuccessful)
                {
                    if (apply) Audit("FailedOrCommitUnknown");
                    await error.WriteLineAsync($"MigrationFailed RunId={runId}。接続・保守停止・照合結果を確認しdry-runで再照合してください。");
                    return 3;
                }
                await JsonSerializer.SerializeAsync(report, result.Value, Json, cancellation.Token);
                report.Flush(flushToDisk: true);
                await output.WriteLineAsync(JsonSerializer.Serialize(new { RunId = runId, Mode = apply ? "apply" : "dry-run", result.Value.Fingerprint, result.Value.UserCount, result.Value.MissingMappings, ProblemCount = result.Value.Problems.Length, result.Value.CanApply, result.Value.CutoverReady }));
                return result.Value.CanApply ? 0 : 2;
            }
            finally { Console.CancelKeyPress -= cancel; }
        }
        catch
        {
            // 接続文字列・パス・SQL値・例外本文は標準出力へ出さない。
            await error.WriteLineAsync($"CommandFailed RunId={runId}。引数・環境変数・出力先を確認してください。詳細: --help");
            return 3;
        }
        finally { if (journal is not null) await journal.DisposeAsync(); }
    }

    internal static FileStream OpenPrivateFile(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    private static Dictionary<string, string?> Parse(string[] args)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var key = args[i];
            if (key == "--apply") { result.Add(key, null); continue; }
            if (key is not ("--report" or "--new-users" or "--expect" or "--journal") || ++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException();
            result.Add(key, args[i]);
        }
        return result;
    }
}
