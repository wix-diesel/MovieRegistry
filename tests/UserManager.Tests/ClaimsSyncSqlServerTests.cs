using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Services;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>SQL Server の実セッションと Firebase の障害注入で同期境界を確認する。</summary>
public sealed class ClaimsSyncSqlServerTests
{
    private const string Issuer = "https://securetoken.google.com/fixture-project";
    private const string Uid = "claims-fixture";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>最後に確定した権限と版だけを配布し、再実行で不要な書き込みをしない。</summary>
    [SqlServerFact]
    public async Task OldJob_RebuildsLatestClaimsFromCommittedDatabase()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        var firebase = new FakeFirebase();
        var oldJob = MakeService(database, firebase);
        await ChangeAsync(database, id, AppRoles.Admin, 2);
        await ChangeAsync(database, id, AppRoles.User, 3);

        Assert.Equal(ClaimsSyncOutcome.Synced, (await oldJob.SyncAsync(id, ct: Ct)).Value);
        Assert.Equal(id.ToString("D"), firebase.Claims["app_user_id"]);
        Assert.Equal(3L, firebase.Claims["claims_version"]);
        Assert.Equal(AppRoles.User, firebase.Claims["role"]);
        Assert.Equal(3, firebase.Claims.Count);
        var state = await ReadStateAsync(database, id);
        Assert.Equal(3L, state.SyncedVersion);
        Assert.Equal(ClaimsSyncActions.None, state.PendingActions);
        Assert.Null(state.NextAttemptAt);
        Assert.Equal(ClaimsSyncOutcome.NoWork, (await oldJob.SyncAsync(id, ct: Ct)).Value);
        Assert.Equal(["Claims"], firebase.Writes);
    }

    /// <summary>業務保存が失敗した場合、未確定の予定やロールが外部へ出ない。</summary>
    [SqlServerFact]
    public async Task FailedBusinessCommit_DoesNotStartFirebase()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database, withPlan: false);
        await using var db = database.Open();
        var user = await db.Users.SingleAsync(Ct);
        user.Role = AppRoles.Admin;
        var pending = new ClaimsSyncState { UserId = id, DesiredVersion = 0 };
        new ClaimsSyncStateRepository(db).Add(pending);
        await Assert.ThrowsAsync<DbUpdateException>(() => new UserManagementUnitOfWork(db).CommitAsync(
            new UserAuditLog
            {
                ActorUserId = id, TargetUserId = id, Action = "FixtureRole", Result = UserAuditResults.Success,
                ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId,
                OperationId = "fixture-operation",
            }, new byte[32], Ct));

        var firebase = new FakeFirebase();
        Assert.Equal(ClaimsSyncOutcome.NoWork, (await MakeService(database, firebase).SyncAsync(id, ct: Ct)).Value);
        Assert.Equal(0, firebase.Reads);
        Assert.Empty(firebase.Writes);
        Assert.Equal(AppRoles.Writer, (await db.Users.SingleAsync(Ct)).Role);
        Assert.False(await db.UserAuditLogs.AnyAsync(Ct));
    }

    /// <summary>書き込み前の DB 障害では Firebase 更新を始めない。</summary>
    [SqlServerFact]
    public async Task FailedCheckpoint_DoesNotWriteToFirebase()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        await using var db = database.Open();
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE ClaimsSyncStates ADD CONSTRAINT CK_Fixture_NoUnknown CHECK (Status <> N'Unknown');
            """, Ct);
        var firebase = new FakeFirebase();

        Assert.False((await MakeService(database, firebase).SyncAsync(id, ct: Ct)).IsSuccessful);
        Assert.Empty(firebase.Writes);
        var state = await ReadStateAsync(database, id);
        Assert.Equal(ClaimsSyncStatuses.Pending, state.Status);
        Assert.Null(state.SyncedVersion);
    }

    /// <summary>明確な更新失敗を記録し、期限まで保留しながら確定済みの降格を維持する。</summary>
    [SqlServerFact]
    public async Task FirebaseRejection_PersistsBackoffWithoutRollingBackDemotion()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        await ChangeAsync(database, id, AppRoles.User, 2);
        var clock = new FixtureClock();
        var firebase = new FakeFirebase { BeforeWrite = (_, _) => Task.FromResult<FirebaseAdminFailure?>(FirebaseAdminFailure.PermissionDenied) };
        var service = MakeService(database, firebase, clock);

        Assert.Equal(ClaimsSyncOutcome.Error, (await service.SyncAsync(id, ct: Ct)).Value);
        var state = await ReadStateAsync(database, id);
        Assert.Equal(ClaimsSyncStatuses.Error, state.Status);
        Assert.Equal("Claims_PermissionDenied", state.LastErrorCode);
        Assert.Equal(1, state.AttemptCount);
        Assert.InRange(state.NextAttemptAt!.Value, clock.UtcNow.UtcDateTime.AddMinutes(1), clock.UtcNow.UtcDateTime.AddSeconds(75));
        Assert.Equal(ClaimsSyncOutcome.Deferred, (await service.SyncAsync(id, ct: Ct)).Value);
        Assert.Single(firebase.Writes);
        await using var db = database.Open();
        Assert.Equal(AppRoles.User, (await db.Users.SingleAsync(Ct)).Role);

        clock.UtcNow = clock.UtcNow.AddMinutes(2);
        firebase.BeforeWrite = null;
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, ct: Ct)).Value);
        Assert.Equal(AppRoles.User, firebase.Claims["role"]);
    }

    /// <summary>反映済みのタイムアウトを結果不明とし、再取得だけで同期を確定できる。</summary>
    [SqlServerFact]
    public async Task TimeoutAfterApply_UsesReadBackOnNewAttempt()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        var firebase = new FakeFirebase { LoseResponseFor = "Claims" };
        var service = MakeService(database, firebase);

        Assert.Equal(ClaimsSyncOutcome.Unknown, (await service.SyncAsync(id, ct: Ct)).Value);
        var state = await ReadStateAsync(database, id);
        Assert.Equal(ClaimsSyncStatuses.Unknown, state.Status);
        Assert.Null(state.SyncedVersion);
        Assert.Equal("Claims_Unavailable", state.LastErrorCode);
        Assert.NotNull(state.NextAttemptAt);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, force: true, ct: Ct)).Value);
        Assert.Equal(["Claims"], firebase.Writes);
    }

    /// <summary>更新成功後に確認応答が失敗しても、確認済み版を推測しない。</summary>
    [SqlServerFact]
    public async Task FailedReadBack_LeavesAlreadyAppliedClaimsUnconfirmed()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        var firebase = new FakeFirebase { FailReadNumber = 2 };
        var service = MakeService(database, firebase);

        Assert.Equal(ClaimsSyncOutcome.Unknown, (await service.SyncAsync(id, ct: Ct)).Value);
        Assert.Equal("ReadBack_Claims", (await ReadStateAsync(database, id)).LastErrorCode);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, force: true, ct: Ct)).Value);
        Assert.Equal(["Claims"], firebase.Writes);
    }

    /// <summary>外部成功後の DB 完了記録失敗を再取得で回復し、重複更新を避ける。</summary>
    [SqlServerFact]
    public async Task FailedCompletionWrite_RetainsDurableCheckpoint()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        await using var db = database.Open();
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE ClaimsSyncStates ADD CONSTRAINT CK_Fixture_NoSynced CHECK (Status <> N'Synced');
            """, Ct);
        var firebase = new FakeFirebase();
        var service = MakeService(database, firebase);

        Assert.False((await service.SyncAsync(id, ct: Ct)).IsSuccessful);
        var state = await ReadStateAsync(database, id);
        Assert.Null(state.SyncedVersion);
        Assert.Equal(ClaimsSyncStatuses.Unknown, state.Status);
        Assert.Equal("InFlight_Claims", state.LastErrorCode);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE ClaimsSyncStates DROP CONSTRAINT CK_Fixture_NoSynced;", Ct);

        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, force: true, ct: Ct)).Value);
        Assert.Equal(["Claims"], firebase.Writes);
    }

    /// <summary>別セッションを排他し、新しい二つの版が確定した後に旧版を完了にしない。</summary>
    [SqlServerFact]
    public async Task ConcurrentSessions_SerializeUidAndRejectSupersededVersion()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firebase = new FakeFirebase
        {
            BeforeWrite = async (_, ct) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(ct);
                return null;
            },
        };
        var older = MakeService(database, firebase).SyncAsync(id, ct: Ct);
        var other = MakeService(database, firebase);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(8), Ct);
            Assert.Equal(ClaimsSyncOutcome.Busy, (await other.SyncAsync(id, force: true, ct: Ct)).Value);
            await ChangeAsync(database, id, AppRoles.Admin, 2);
            await ChangeAsync(database, id, AppRoles.User, 3);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(ClaimsSyncOutcome.Superseded, (await older).Value);
        var latest = await ReadStateAsync(database, id);
        Assert.Equal(3L, latest.DesiredVersion);
        Assert.Null(latest.SyncedVersion);
        Assert.Equal(ClaimsSyncStatuses.Pending, latest.Status);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await other.SyncAsync(id, ct: Ct)).Value);
        Assert.Equal(AppRoles.User, firebase.Claims["role"]);
        Assert.Equal(3L, firebase.Claims["claims_version"]);
        Assert.Equal(["Claims", "Claims"], firebase.Writes);
    }

    /// <summary>同じ DesiredVersion でも別の rowversion に対する古い完了記録を拒否する。</summary>
    [SqlServerFact]
    public async Task ChangedRowVersion_RejectsCompletionEvenWhenVersionMatches()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        var firebase = new FakeFirebase
        {
            BeforeWrite = async (_, ct) =>
            {
                await using var db = database.Open();
                await db.ClaimsSyncStates.Where(s => s.UserId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(row => row.LastErrorCode, "fixture-edit"), ct);
                return null;
            },
        };

        Assert.Equal(ClaimsSyncOutcome.Superseded, (await MakeService(database, firebase).SyncAsync(id, ct: Ct)).Value);
        var state = await ReadStateAsync(database, id);
        Assert.Null(state.SyncedVersion);
        Assert.Equal("fixture-edit", state.LastErrorCode);
    }

    /// <summary>停止と失効を再実行し、固定境界に到達した失効を再送しない。有効化は最新の予定から再開する。</summary>
    [SqlServerFact]
    public async Task SuspendAndResume_ConfirmActionsWithoutRepeatingRevoke()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        var cutoff = DateTime.UnixEpoch.AddDays(1);
        await ChangeAsync(database, id, AppRoles.User, 2, UserStatuses.Suspended,
            ClaimsSyncActions.Disable | ClaimsSyncActions.Claims | ClaimsSyncActions.Revoke, cutoff);
        var firebase = new FakeFirebase
        {
            Claims = new Dictionary<string, object> { ["role"] = AppRoles.Admin },
            LoseResponseFor = "Revoke",
            RevokeAt = new DateTimeOffset(cutoff),
        };
        var service = MakeService(database, firebase);

        Assert.Equal(ClaimsSyncOutcome.Unknown, (await service.SyncAsync(id, ct: Ct)).Value);
        Assert.True(firebase.Disabled);
        Assert.False(firebase.Claims.ContainsKey("role"));
        Assert.Equal(ClaimsSyncActions.Revoke, (await ReadStateAsync(database, id)).PendingActions);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, force: true, ct: Ct)).Value);
        Assert.Equal(["Disable", "Claims", "Revoke"], firebase.Writes);

        await ChangeAsync(database, id, AppRoles.User, 3, UserStatuses.Active,
            ClaimsSyncActions.Enable | ClaimsSyncActions.Claims, cutoff);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, ct: Ct)).Value);
        Assert.False(firebase.Disabled);
        Assert.Equal(AppRoles.User, firebase.Claims["role"]);
        Assert.Equal(["Disable", "Claims", "Revoke", "Claims", "Enable"], firebase.Writes);
    }

    /// <summary>古い有効化予定より最新 Status を優先し、PendingActivation にロールを配布しない。</summary>
    [SqlServerFact]
    public async Task StatusSupersedesEnableAndWithholdsRoleUntilActive()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        await ChangeAsync(database, id, AppRoles.Admin, 2, UserStatuses.Suspended, ClaimsSyncActions.Enable);
        var firebase = new FakeFirebase();
        var service = MakeService(database, firebase);

        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, ct: Ct)).Value);
        Assert.True(firebase.Disabled);
        Assert.False(firebase.Claims.ContainsKey("role"));
        await ChangeAsync(database, id, AppRoles.Admin, 3, UserStatuses.PendingActivation, ClaimsSyncActions.Enable);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, ct: Ct)).Value);
        Assert.False(firebase.Disabled);
        Assert.False(firebase.Claims.ContainsKey("role"));
        Assert.Equal(["Disable", "Claims", "Claims", "Enable"], firebase.Writes);
    }

    /// <summary>一時的な読取り障害を一度だけ再試行し、失敗回数を飽和させて次回時刻を保存する。</summary>
    [SqlServerFact]
    public async Task ReadFailure_RetriesOnceAndKeepsBackoffBounded()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        await using var db = database.Open();
        await db.ClaimsSyncStates.ExecuteUpdateAsync(s => s.SetProperty(row => row.AttemptCount, int.MaxValue), Ct);
        var firebase = new FakeFirebase { FailReads = true };
        var clock = new FixtureClock();

        Assert.Equal(ClaimsSyncOutcome.Error, (await MakeService(database, firebase, clock).SyncAsync(id, ct: Ct)).Value);
        Assert.Equal(2, firebase.Reads);
        Assert.Empty(firebase.Writes);
        var state = await ReadStateAsync(database, id);
        Assert.Equal(int.MaxValue, state.AttemptCount);
        Assert.InRange(state.NextAttemptAt!.Value, clock.UtcNow.UtcDateTime.AddHours(6), clock.UtcNow.UtcDateTime.AddHours(6).AddSeconds(15));
    }

    /// <summary>実行元が更新中に取り消しても、結果不明の予定を残して次回確認できる。</summary>
    [SqlServerFact]
    public async Task CancellationDuringWrite_LeavesAttemptRecoverable()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var firebase = new FakeFirebase
        {
            BeforeWrite = (_, ct) =>
            {
                cancellation.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult<FirebaseAdminFailure?>(null);
            },
        };
        var service = MakeService(database, firebase);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SyncAsync(id, ct: cancellation.Token));
        var state = await ReadStateAsync(database, id);
        Assert.Equal(ClaimsSyncStatuses.Unknown, state.Status);
        Assert.Equal("InFlight_Claims", state.LastErrorCode);
        Assert.NotNull(state.NextAttemptAt);

        firebase.BeforeWrite = null;
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, force: true, ct: Ct)).Value);
    }

    /// <summary>外部で遅れて反映された古いロールを再照合で修復する。</summary>
    [SqlServerFact]
    public async Task ForceReconciliation_RepairsLateRemoteOverwrite()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        await ChangeAsync(database, id, AppRoles.User, 2);
        var firebase = new FakeFirebase();
        var service = MakeService(database, firebase);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, ct: Ct)).Value);
        firebase.Claims = new Dictionary<string, object>(firebase.Claims)
        {
            ["role"] = AppRoles.Admin, ["claims_version"] = 1L,
        };

        Assert.Equal(ClaimsSyncOutcome.Synced, (await service.SyncAsync(id, force: true, ct: Ct)).Value);
        Assert.Equal(AppRoles.User, firebase.Claims["role"]);
        Assert.Equal(2L, firebase.Claims["claims_version"]);
    }

    /// <summary>紐付けが失効していれば Firebase を呼ばず、再試行時刻を保存する。</summary>
    [SqlServerFact]
    public async Task RevokedBinding_IsRecordedWithoutCallingFirebase()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = await SeedAsync(database);
        await using var db = database.Open();
        await db.UserIdentities.ExecuteUpdateAsync(s => s.SetProperty(row => row.RevokedAt, DateTime.UnixEpoch), Ct);
        var firebase = new FakeFirebase();

        Assert.Equal(ClaimsSyncOutcome.Error, (await MakeService(database, firebase).SyncAsync(id, ct: Ct)).Value);
        var state = await ReadStateAsync(database, id);
        Assert.Equal("InvalidBinding", state.LastErrorCode);
        Assert.NotNull(state.NextAttemptAt);
        Assert.Equal(0, firebase.Reads);
        Assert.Empty(firebase.Writes);
    }

    private static IClaimsSyncService MakeService(TestDatabase database, FakeFirebase firebase, TimeProvider? clock = null)
    {
        using var db = database.Open();
        var options = new DbContextOptionsBuilder<UserDbContext>().UseSqlServer(db.Database.GetConnectionString()).Options;
        return new ClaimsSyncService(new ClaimsSyncExecutionRepository(options), firebase, Issuer,
            clock ?? new FixtureClock(), NullLogger<ClaimsSyncService>.Instance);
    }

    private static async Task<Guid> SeedAsync(TestDatabase database, bool withPlan = true)
    {
        var id = Guid.NewGuid();
        await using var db = database.Open();
        db.Users.Add(new User { UserId = id, UserName = "fixture", Email = "fixture@example.test", Role = AppRoles.Writer });
        db.UserIdentities.Add(new UserIdentity { UserId = id, Issuer = Issuer, ExternalUserId = Uid });
        if (withPlan)
            db.ClaimsSyncStates.Add(new ClaimsSyncState { UserId = id, DesiredVersion = 1 });

        await db.SaveChangesAsync(Ct);
        return id;
    }

    private static async Task ChangeAsync(TestDatabase database, Guid id, string role, long version,
        string status = UserStatuses.Active, ClaimsSyncActions actions = ClaimsSyncActions.Claims, DateTime? cutoff = null)
    {
        await using var db = database.Open();
        var user = await db.Users.SingleAsync(u => u.UserId == id, Ct);
        user.Role = role;
        user.Status = status;
        user.SessionValidAfter = cutoff;
        var state = await db.ClaimsSyncStates.SingleAsync(s => s.UserId == id, Ct);
        state.DesiredVersion = version;
        state.PendingActions = actions;
        state.Status = ClaimsSyncStatuses.Pending;
        state.NextAttemptAt = null;
        state.AttemptCount = 0;
        await db.SaveChangesAsync(Ct);
    }

    private static async Task<ClaimsSyncState> ReadStateAsync(TestDatabase database, Guid id)
    {
        await using var db = database.Open();
        return await db.ClaimsSyncStates.SingleAsync(s => s.UserId == id, Ct);
    }

    private sealed class FixtureClock : TimeProvider
    {
        internal DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UnixEpoch.AddDays(2);

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class FakeFirebase : IFirebaseUserAdmin
    {
        internal List<string> Writes { get; } = [];
        internal int Reads { get; private set; }
        internal bool Disabled { get; private set; }
        internal IReadOnlyDictionary<string, object> Claims { get; set; } = new Dictionary<string, object>();
        internal DateTimeOffset ValidAfter { get; private set; } = DateTimeOffset.UnixEpoch;
        internal DateTimeOffset RevokeAt { get; init; }
        internal string? LoseResponseFor { get; init; }
        internal bool FailReads { get; init; }
        internal int FailReadNumber { get; init; }
        internal Func<string, CancellationToken, Task<FirebaseAdminFailure?>>? BeforeWrite { get; set; }

        /// <inheritdoc />
        public Task<Result<FirebaseUserSnapshot>> GetUserAsync(string uid, CancellationToken ct = default)
        {
            Assert.Equal(Uid, uid);
            Reads++;
            var result = FailReads || FailReadNumber == Reads
                ? Result.FromException<FirebaseUserSnapshot>(new FirebaseAdminOperationException(FirebaseAdminFailure.Unavailable))
                : Result.FromValue(new FirebaseUserSnapshot
                {
                    Uid = uid, Disabled = Disabled, CustomClaims = Claims, TokensValidAfter = ValidAfter,
                });
            return Task.FromResult(result);
        }

        /// <inheritdoc />
        public Task<Result<bool>> SetCustomClaimsAsync(string uid, IReadOnlyDictionary<string, object> claims, CancellationToken ct = default)
            => WriteAsync(uid, "Claims", () => Claims = new Dictionary<string, object>(claims), ct);

        /// <inheritdoc />
        public Task<Result<bool>> SetDisabledAsync(string uid, bool disabled, CancellationToken ct = default)
            => WriteAsync(uid, disabled ? "Disable" : "Enable", () => Disabled = disabled, ct);

        /// <inheritdoc />
        public Task<Result<bool>> RevokeRefreshTokensAsync(string uid, CancellationToken ct = default)
            => WriteAsync(uid, "Revoke", () => ValidAfter = RevokeAt, ct);

        /// <inheritdoc />
        public Task<Result<FirebaseVerifiedIdentity>> VerifyIdTokenAsync(string idToken, CancellationToken ct = default)
            => throw new NotSupportedException();

        private async Task<Result<bool>> WriteAsync(string uid, string operation, Action apply, CancellationToken ct)
        {
            Assert.Equal(Uid, uid);
            Writes.Add(operation);
            if (BeforeWrite is { } before && await before(operation, ct) is { } failure)
                return Result.FromException<bool>(new FirebaseAdminOperationException(failure));

            apply();
            return LoseResponseFor == operation
                ? Result.FromException<bool>(new FirebaseAdminOperationException(FirebaseAdminFailure.Unavailable))
                : Result.FromValue(true);
        }
    }
}
