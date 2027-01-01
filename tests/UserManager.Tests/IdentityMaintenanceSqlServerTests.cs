using System.Security.Claims;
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

/// <summary>使い捨て SQL Server と Firebase の代替実装で、保守操作の確定境界を確認する。</summary>
public sealed class IdentityMaintenanceSqlServerTests
{
    private const string Project = "fixture-project";
    private const string Issuer = "https://securetoken.google.com/" + Project;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>同時に開始した二つの bootstrap のうち一つだけを確定し、同じ受付の再送で版を進めない。</summary>
    [SqlServerFact]
    public async Task Bootstrap_ConcurrentAttemptsCreateExactlyOneAdmin()
    {
        await using var database = await TestDatabase.CreateAsync();
        var first = Bootstrap("candidate-first");
        var second = Bootstrap("candidate-second");
        var firebase = new FakeFirebase(first.Uid, second.Uid);

        var attempts = await Task.WhenAll(
            RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap, first),
            RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap, second));
        var winner = attempts[0].IsSuccessful ? first : second;
        Assert.Single(attempts, attempt => attempt.IsSuccessful && attempt.Value == ClaimsSyncOutcome.Synced);
        Assert.Equal("active_admin_exists", Code(Assert.Single(attempts, attempt => !attempt.IsSuccessful)));

        Assert.Equal(ClaimsSyncOutcome.Synced,
            (await RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap, winner)).Value);
        Assert.Equal("maintenance_operation_id_reused", Code(await RunAsync(database, firebase,
            IdentityMaintenanceMode.Bootstrap, winner with { EvidenceId = Guid.NewGuid() })));

        await using var db = database.Open();
        var admin = await db.Users.SingleAsync(Ct);
        Assert.Equal((winner.UserId, AppRoles.Admin, UserStatuses.Active), (admin.UserId, admin.Role, admin.Status));
        Assert.Equal(winner.Uid, (await db.UserIdentities.SingleAsync(Ct)).ExternalUserId);
        Assert.Equal(1L, (await db.ClaimsSyncStates.SingleAsync(Ct)).DesiredVersion);
        var receipt = await db.UserAuditLogs.SingleAsync(Ct);
        Assert.Equal(winner.OperatorId, receipt.ActorUserId);
        Assert.Equal(winner.VerificationMethod, receipt.VerificationMethod);
        Assert.Contains(winner.EvidenceId.ToString("D"), receipt.Detail);
    }

    /// <summary>異なる project、UID、provider subject、未確認メール、古い認証、既存 Admin を拒否する。</summary>
    [SqlServerFact]
    public async Task Bootstrap_RejectsInvalidProofAndExistingAdmin()
    {
        await using var database = await TestDatabase.CreateAsync();
        var request = Bootstrap("candidate");
        var firebase = new FakeFirebase(request.Uid);
        Assert.Equal("invalid_maintenance_request", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap,
            request with { ProjectId = "wrong-project" })));
        Assert.Equal(0, firebase.VerificationCount);
        Assert.Equal("candidate_not_verified", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap,
            request with { Uid = "wrong-uid" }, request.Uid)));
        Assert.Equal("candidate_not_verified", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap,
            request with { ProviderSubject = "wrong-subject" })));
        firebase.EmailVerified = false;
        Assert.Equal("candidate_not_verified", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap, request)));
        firebase.EmailVerified = true;
        firebase.AuthAge = TimeSpan.FromMinutes(6);
        Assert.Equal("candidate_not_verified", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap, request)));
        firebase.AuthAge = TimeSpan.Zero;

        await using var db = database.Open();
        var existing = new User { Email = "fixture-admin@example.invalid", UserName = "Fixture", Role = AppRoles.Admin,
            EntraObjectId = Guid.NewGuid() };
        db.Users.Add(existing);
        await db.SaveChangesAsync(Ct);
        Assert.Equal("active_admin_exists", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Bootstrap, request)));
        Assert.False(await db.UserIdentities.AnyAsync(Ct));
        Assert.False(await db.UserAuditLogs.AnyAsync(Ct));

        var legacyAdmin = request with { UserId = existing.UserId, LegacyOid = existing.EntraObjectId,
            CreateUser = false, UserName = null, Reason = "LegacyCutover" };
        Assert.Equal(ClaimsSyncOutcome.Synced,
            (await RunAsync(database, firebase, IdentityMaintenanceMode.Migrate, legacyAdmin)).Value);
        Assert.Equal(AppRoles.Admin, firebase.Accounts[request.Uid].Claims["role"]);
    }

    /// <summary>移行と既存 ID の bootstrap は指定された旧 OID と内部 ID の組だけを採用する。</summary>
    [SqlServerFact]
    public async Task LegacyBinding_PreservesPrimaryKeyRoleAndThumbnail()
    {
        await using var database = await TestDatabase.CreateAsync();
        var target = await SeedUserAsync(database);
        var request = Bootstrap("new-uid") with
        {
            CreateUser = false, UserName = null, UserId = target.UserId, LegacyOid = target.EntraObjectId, Reason = "LegacyCutover"
        };
        var firebase = new FakeFirebase(request.Uid);
        Assert.Equal("legacy_target_unavailable", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Migrate,
            request with { LegacyOid = Guid.NewGuid() })));
        Assert.Equal(ClaimsSyncOutcome.Synced, (await RunAsync(database, firebase, IdentityMaintenanceMode.Migrate, request)).Value);

        var bootstrapTarget = await SeedUserAsync(database);
        var bootstrap = Bootstrap("admin-uid") with
        {
            CreateUser = false, UserName = null, UserId = bootstrapTarget.UserId, LegacyOid = bootstrapTarget.EntraObjectId
        };
        Assert.Equal(ClaimsSyncOutcome.Synced,
            (await RunAsync(database, new FakeFirebase(bootstrap.Uid), IdentityMaintenanceMode.Bootstrap, bootstrap)).Value);
        await using var db = database.Open();
        var migrated = await db.Users.SingleAsync(u => u.UserId == target.UserId, Ct);
        Assert.Equal((target.UserId, target.EntraObjectId, target.ThumbnailUrl, target.Email, AppRoles.Writer),
            (migrated.UserId, migrated.EntraObjectId, migrated.ThumbnailUrl, migrated.Email, migrated.Role));
        Assert.Equal(AppRoles.Admin, (await db.Users.SingleAsync(u => u.UserId == bootstrapTarget.UserId, Ct)).Role);
    }

    /// <summary>停止後の Firebase 障害と新 UID 確定時の DB 障害から再実行し、失効済みの旧トークンを拒否する。</summary>
    [SqlServerFact]
    public async Task Recovery_ResumesAfterFirebaseAndDatabaseFailures()
    {
        await using var database = await TestDatabase.CreateAsync();
        var target = await SeedUserAsync(database);
        var request = Bootstrap("replacement") with
        {
            CreateUser = false, UserName = null, UserId = target.UserId, OldUid = "old-uid", Reason = "Compromised"
        };
        var firebase = new FakeFirebase(request.OldUid, request.Uid) { FailClear = true };
        await BindOldAsync(database, target.UserId, request.OldUid);
        firebase.Accounts[request.OldUid].Claims["role"] = AppRoles.Writer;
        Assert.Equal("invalid_maintenance_request", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Recover,
            request with { Reason = "", EvidenceId = Guid.Empty })));

        await using var db = database.Open();
        var auth = new CurrentUserResolver(new CurrentUserSqlStateReader(db, NullLogger<CurrentUserSqlStateReader>.Instance), firebase);
        var previousToken = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", Issuer), new Claim("sub", request.OldUid), new Claim("role", AppRoles.Writer),
            new Claim("app_user_id", target.UserId.ToString("D")), new Claim("claims_version", "1"),
            new Claim("auth_time", DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds().ToString())
        ], FirebaseHumanDefaults.AuthenticationScheme));
        var writer = new FirebaseHumanCurrentRequirement(AppRoles.Writer);
        Assert.True((await auth.ResolveAsync(previousToken, request.OldUid, writer, Ct)).IsSuccessful);

        var oldSync = new ClaimsSyncExecutionRepository(GetOptions(db)).CreateSession();
        await using (oldSync)
        {
            await oldSync.OpenAsync(Ct);
            Assert.True(await oldSync.TryLockAsync(Issuer, request.OldUid, Ct));
            Assert.Equal("old_uid_busy", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Recover, request)));
        }

        Assert.Equal("old_uid_retirement_pending", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Recover, request)));
        Assert.True(firebase.Accounts[request.OldUid].Disabled);
        Assert.False((await auth.ResolveAsync(previousToken, request.OldUid, writer, Ct)).IsSuccessful);
        Assert.NotNull((await db.UserIdentities.AsNoTracking().SingleAsync(Ct)).RevokedAt);
        Assert.NotNull((await db.Users.AsNoTracking().SingleAsync(Ct)).SessionValidAfter);
        Assert.Equal(2L, (await db.ClaimsSyncStates.AsNoTracking().SingleAsync(Ct)).DesiredVersion);
        Assert.Empty(firebase.Accounts[request.Uid].Claims);
        Assert.Equal("maintenance_operation_id_reused", Code(await RunAsync(database, firebase,
            IdentityMaintenanceMode.Recover, request with { Uid = "different-uid" })));

        firebase.FailClear = false;
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE UserIdentities ADD CONSTRAINT CK_Fixture_BlockReplacement CHECK (ExternalUserId <> 'replacement');
            """, Ct);
        Assert.Equal("database_unavailable", Code(await RunAsync(database, firebase, IdentityMaintenanceMode.Recover, request)));
        Assert.Empty(firebase.Accounts[request.OldUid].Claims);
        Assert.Empty(firebase.Accounts[request.Uid].Claims);
        Assert.Equal(1, firebase.Revocations.GetValueOrDefault(request.OldUid));
        Assert.Equal(1, await db.UserAuditLogs.CountAsync(Ct));

        await db.Database.ExecuteSqlRawAsync("ALTER TABLE UserIdentities DROP CONSTRAINT CK_Fixture_BlockReplacement;", Ct);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await RunAsync(database, firebase, IdentityMaintenanceMode.Recover, request)).Value);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await RunAsync(database, firebase, IdentityMaintenanceMode.Recover, request)).Value);
        Assert.Equal(1, firebase.Revocations.GetValueOrDefault(request.OldUid));
        Assert.False((await auth.ResolveAsync(previousToken, request.OldUid, writer, Ct)).IsSuccessful);
        Assert.Equal(target.UserId.ToString("D"), firebase.Accounts[request.Uid].Claims["app_user_id"]);
        Assert.Equal(2L, firebase.Accounts[request.Uid].Claims["claims_version"]);

        var user = await db.Users.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((target.UserId, target.EntraObjectId, target.ThumbnailUrl), (user.UserId, user.EntraObjectId, user.ThumbnailUrl));
        Assert.Equal(2, await db.UserIdentities.CountAsync(Ct));
        Assert.Equal(request.Uid, (await db.UserIdentities.SingleAsync(i => i.RevokedAt == null, Ct)).ExternalUserId);
        Assert.Equal(2, await db.UserAuditLogs.CountAsync(Ct));
    }

    /// <summary>既に削除された旧 UID を履歴に残し、確認済みの新 UID に復旧できる。</summary>
    [SqlServerFact]
    public async Task Recovery_SupportsDeletedFirebaseUser()
    {
        await using var database = await TestDatabase.CreateAsync();
        var target = await SeedUserAsync(database);
        await BindOldAsync(database, target.UserId, "missing-uid");
        var request = Bootstrap("replacement") with
        {
            CreateUser = false, UserName = null, UserId = target.UserId, OldUid = "missing-uid", Reason = "DeletedUid"
        };
        var firebase = new FakeFirebase(request.Uid);
        Assert.Equal(ClaimsSyncOutcome.Synced, (await RunAsync(database, firebase, IdentityMaintenanceMode.Recover, request)).Value);
        await using var db = database.Open();
        Assert.NotNull((await db.UserIdentities.SingleAsync(i => i.ExternalUserId == request.OldUid, Ct)).RevokedAt);
    }

    private static IdentityMaintenanceRequest Bootstrap(string uid) =>
        new(Project, uid, "google.com", $"subject-{uid}", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "KnownPhone", Guid.NewGuid(), "FirstAdmin", true, "Fixture Admin");

    private static async Task<User> SeedUserAsync(TestDatabase database)
    {
        await using var db = database.Open();
        var user = new User
        {
            EntraObjectId = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@example.invalid", UserName = "Fixture",
            ThumbnailUrl = "images/users/fixture/thumb.png", Role = AppRoles.Writer
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        return user;
    }

    private static async Task BindOldAsync(TestDatabase database, Guid userId, string uid)
    {
        await using var db = database.Open();
        db.UserIdentities.Add(new UserIdentity { UserId = userId, Issuer = Issuer, ExternalUserId = uid });
        db.ClaimsSyncStates.Add(new ClaimsSyncState
        {
            UserId = userId, DesiredVersion = 1, SyncedVersion = 1, Status = ClaimsSyncStatuses.Synced,
            PendingActions = ClaimsSyncActions.None
        });
        await db.SaveChangesAsync(Ct);
    }

    private static async Task<Result<ClaimsSyncOutcome>> RunAsync(TestDatabase database, FakeFirebase firebase,
        IdentityMaintenanceMode mode, IdentityMaintenanceRequest request, string? token = null)
    {
        await using var db = database.Open();
        var options = GetOptions(db);
        var sync = new ClaimsSyncService(new ClaimsSyncExecutionRepository(options), firebase, Issuer, TimeProvider.System,
            NullLogger<ClaimsSyncService>.Instance);
        return await new IdentityMaintenanceService(db, options, firebase, sync, TimeProvider.System, Project)
            .ExecuteAsync(mode, request, token ?? request.Uid, Ct);
    }

    private static DbContextOptions<UserDbContext> GetOptions(UserDbContext db) =>
        new DbContextOptionsBuilder<UserDbContext>().UseSqlServer(db.Database.GetConnectionString()).Options;

    private static string Code<T>(Result<T> result) => Assert.IsType<FirebaseAdminUserError>(result.Error).Code;

    private sealed class FakeFirebase(params string[] uids) : IFirebaseUserAdmin
    {
        internal readonly Dictionary<string, Account> Accounts = uids.ToDictionary(uid => uid, _ => new Account());
        internal readonly Dictionary<string, int> Revocations = [];
        internal bool EmailVerified { get; set; } = true;
        internal TimeSpan AuthAge { get; set; }
        internal bool FailClear { get; set; }
        internal int VerificationCount;

        /// <inheritdoc />
        public Task<Result<FirebaseVerifiedIdentity>> VerifyIdTokenAsync(string idToken, CancellationToken ct = default)
        {
            Interlocked.Increment(ref VerificationCount);
            return Task.FromResult(Accounts.ContainsKey(idToken)
                ? Result.FromValue(new FirebaseVerifiedIdentity
                {
                    Uid = idToken, EmailVerified = EmailVerified, AuthenticatedAt = DateTimeOffset.UtcNow - AuthAge,
                    Email = $"{idToken}@example.invalid", Providers = [new("google.com", $"subject-{idToken}", null)]
                })
                : Failed<FirebaseVerifiedIdentity>(FirebaseAdminFailure.InvalidToken));
        }

        /// <inheritdoc />
        public Task<Result<FirebaseUserSnapshot>> GetUserAsync(string uid, CancellationToken ct = default)
            => Task.FromResult(Accounts.TryGetValue(uid, out var account)
                ? Result.FromValue(new FirebaseUserSnapshot
                {
                    Uid = uid, Disabled = account.Disabled, CustomClaims = new Dictionary<string, object>(account.Claims),
                    TokensValidAfter = account.ValidAfter
                })
                : Failed<FirebaseUserSnapshot>(FirebaseAdminFailure.UserNotFound));

        /// <inheritdoc />
        public Task<Result<bool>> SetCustomClaimsAsync(string uid, IReadOnlyDictionary<string, object> claims, CancellationToken ct = default)
        {
            if (FailClear && claims.Count == 0)
                return Task.FromResult(Failed<bool>(FirebaseAdminFailure.Unavailable));
            Accounts[uid].Claims = new Dictionary<string, object>(claims);
            return Task.FromResult(Result.FromValue(true));
        }

        /// <inheritdoc />
        public Task<Result<bool>> SetDisabledAsync(string uid, bool disabled, CancellationToken ct = default)
        {
            Accounts[uid].Disabled = disabled;
            return Task.FromResult(Result.FromValue(true));
        }

        /// <inheritdoc />
        public Task<Result<bool>> RevokeRefreshTokensAsync(string uid, CancellationToken ct = default)
        {
            Accounts[uid].ValidAfter = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Revocations[uid] = Revocations.GetValueOrDefault(uid) + 1;
            return Task.FromResult(Result.FromValue(true));
        }

        private static Result<T> Failed<T>(FirebaseAdminFailure failure)
            => Result.FromException<T>(new FirebaseAdminOperationException(failure));
    }

    private sealed class Account
    {
        internal bool Disabled { get; set; }
        internal Dictionary<string, object> Claims { get; set; } = [];
        internal DateTimeOffset ValidAfter { get; set; }
    }
}
