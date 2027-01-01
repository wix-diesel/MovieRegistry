using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UserManager.API.Cli;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    /// <summary>API を起動せずに期限到来分だけを最大50件処理し、残りは次回に回す。</summary>
    [SqlServerFact]
    public async Task ClaimsSyncJob_ProcessesAtMostFiftyDueRowsWithoutApi()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var fixture = new ApiHost(db.Database.GetConnectionString());
        for (var i = 0; i < 51; i++)
        {
            var actor = await fixture.SeedAsync(db, $"due-{i}");
            await SetDueAsync(db, actor, DateTime.UtcNow.AddHours(i - 52));
        }
        var future = await fixture.SeedAsync(db, "future");
        await SetDueAsync(db, future, DateTime.UtcNow.AddHours(1));
        var synced = await fixture.SeedAsync(db, "synced");
        using var logs = new InvitationLogCapture();

        Assert.Equal(0, await RunClaimsJobAsync(db, fixture, logs));
        Assert.Equal(50, fixture.Writes.Count);
        Assert.Contains(logs.Messages, line => line.Contains("Selected=50 Synced=50"));
        Assert.Equal(2, await db.ClaimsSyncStates.CountAsync(row => row.Status == ClaimsSyncStatuses.Pending, Ct));

        Assert.Equal(0, await RunClaimsJobAsync(db, fixture, logs));
        Assert.Equal(51, fixture.Writes.Count);
        Assert.Equal(future.Id, (await db.ClaimsSyncStates.AsNoTracking()
            .SingleAsync(row => row.Status == ClaimsSyncStatuses.Pending, Ct)).UserId);
        Assert.Equal(2L, fixture.Claims[synced.Uid]["claims_version"]);
        Assert.DoesNotContain(logs.Messages, line => line.Contains(future.Uid) || line.Contains(future.Id.ToString("D")));
    }

    /// <summary>二重 Job と手動同期を同一 UID で排他し、HTTP で確定した新版を次回 Job が取得する。</summary>
    [SqlServerFact]
    public async Task ClaimsSyncJob_ContendsWithAnotherJobAndManualSyncWithoutConfirmingOldVersion()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var readEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var logs = new InvitationLogCapture();
        await using var host = new ApiHost(db.Database.GetConnectionString())
        {
            BeforeUserRead = async (uid, ct) =>
            {
                if (uid == "target" && readEntered.TrySetResult())
                    await releaseRead.Task.WaitAsync(ct);
            },
            BeforeClaimsWrite = async uid =>
            {
                if (uid == "target" && writeEntered.TrySetResult())
                    await releaseWrite.Task;
            },
        };
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        await SetDueAsync(db, target, null);
        using var client = CreateClient(host);

        var first = RunClaimsJobAsync(db, host, logs);
        try
        {
            await readEntered.Task.WaitAsync(TimeSpan.FromSeconds(8), Ct);
            Assert.Equal(0, await RunClaimsJobAsync(db, host, logs));
            Assert.Contains(logs.Messages, line => line.Contains("Busy=1"));

            releaseRead.TrySetResult();
            await writeEntered.Task.WaitAsync(TimeSpan.FromSeconds(8), Ct);
            using var manual = await SendAsync(client, HttpMethod.Post, SyncPath(target.Id), admin.Token, key: "manual");
            Assert.Equal(HttpStatusCode.Accepted, manual.StatusCode);
            Assert.Empty(host.Writes);

            using var changed = await SendAsync(client, HttpMethod.Put, RolePath(target.Id), admin.Token,
                key: "demote", etag: target.ETag, body: new { role = AppRoles.User });
            Assert.Equal(HttpStatusCode.Accepted, changed.StatusCode);
        }
        finally
        {
            releaseRead.TrySetResult();
            releaseWrite.TrySetResult();
        }

        Assert.Equal(0, await first);
        Assert.Contains(logs.Messages, line => line.Contains("Superseded=1"));
        var state = await db.ClaimsSyncStates.AsNoTracking().SingleAsync(row => row.UserId == target.Id, Ct);
        Assert.Equal(4L, state.DesiredVersion);
        Assert.Equal(2L, state.SyncedVersion);

        Assert.Equal(0, await RunClaimsJobAsync(db, host, logs));
        Assert.Equal(AppRoles.User, host.Claims[target.Uid]["role"]);
        Assert.Equal(4L, host.Claims[target.Uid]["claims_version"]);
        Assert.Equal(4L, await db.ClaimsSyncStates.Where(row => row.UserId == target.Id)
            .Select(row => row.SyncedVersion).SingleAsync(Ct));
    }

    /// <summary>期限切れで処理を止め、外部更新の Unknown と未着手行を保持する。</summary>
    [SqlServerFact]
    public async Task ClaimsSyncJob_TimeoutPreservesCheckpointAndDoesNotStartNextRow()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = new ApiHost(db.Database.GetConnectionString())
        {
            BeforeClaimsWrite = uid =>
            {
                if (uid != "slow")
                    return Task.CompletedTask;
                entered.TrySetResult();
                return release.Task;
            },
        };
        var slow = await fixture.SeedAsync(db, "slow");
        var next = await fixture.SeedAsync(db, "next");
        await SetDueAsync(db, slow, DateTime.UtcNow.AddHours(-2));
        await SetDueAsync(db, next, DateTime.UtcNow.AddHours(-1));
        using var logs = new InvitationLogCapture();

        try
        {
            var run = RunClaimsJobAsync(db, fixture, logs, TimeSpan.FromSeconds(5));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            Assert.Equal(2, await run.WaitAsync(TimeSpan.FromSeconds(8), Ct));
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Empty(fixture.Writes);
        Assert.Contains(logs.Messages, line => line.Contains("Incomplete=2 Interrupted=True"));
        var state = await db.ClaimsSyncStates.AsNoTracking().SingleAsync(row => row.UserId == slow.Id, Ct);
        Assert.Equal(ClaimsSyncStatuses.Unknown, state.Status);
        Assert.Equal("InFlight_Claims", state.LastErrorCode);
        Assert.True(state.NextAttemptAt > state.LastAttemptAt);
        Assert.Equal(2L, state.SyncedVersion);

        Assert.Equal(0, await RunClaimsJobAsync(db, fixture, logs));
        Assert.Single(fixture.Writes);
        Assert.Equal(3L, fixture.Claims[next.Uid]["claims_version"]);
        Assert.Equal(2L, fixture.Claims[slow.Uid]["claims_version"]);

        await db.ClaimsSyncStates.Where(row => row.UserId == slow.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)), Ct);
        Assert.Equal(0, await RunClaimsJobAsync(db, fixture, logs));
        Assert.Equal(3L, fixture.Claims[slow.Uid]["claims_version"]);
    }

    private static async Task SetDueAsync(UserDbContext db, Actor actor, DateTime? nextAttemptAt)
    {
        var state = await db.ClaimsSyncStates.SingleAsync(row => row.UserId == actor.Id, Ct);
        state.DesiredVersion = 3;
        state.Status = ClaimsSyncStatuses.Pending;
        state.PendingActions = ClaimsSyncActions.Claims;
        state.NextAttemptAt = nextAttemptAt;
        await db.SaveChangesAsync(Ct);
    }

    private static Task<int> RunClaimsJobAsync(UserDbContext db, ApiHost fixture, ILoggerProvider logs, TimeSpan? timeout = null)
        => ClaimsSyncJob.RunAsync([], builder =>
        {
            builder.Environment.EnvironmentName = "Testing";
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = db.Database.GetConnectionString(),
                ["Firebase:ProjectId"] = CredentialFile.Project,
                ["FirebaseAdmin:Enabled"] = "true",
                ["FirebaseAdmin:CredentialSource"] = "ServiceAccountFile",
                ["FirebaseAdmin:CredentialFile"] = System.IO.Path.GetFullPath("synthetic-unused-service-account.json"),
            });
            UserManager.API.Program.AddLegacySqlTestDatabase(builder.Services, db.Database.GetConnectionString());
            builder.Services.AddSingleton(fixture.CreateFirebase());
            builder.Services.AddSingleton<IServer>(_ => throw new InvalidOperationException("Job では HTTP を起動しない。"));
            builder.Logging.AddProvider(logs);
        }, timeout);
}
