using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    private const string ReaderPath = "/__test/lifecycle-reader";

    /// <summary>失効だけが失敗しても重要操作は停止し、再同期と再開後に新しい認証だけを許可する。</summary>
    [SqlServerFact]
    public async Task SuspensionRevocationRetryAndResumeKeepImportantApisClosed()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        using var client = CreateClient(host);

        host.FailRevoke = true;
        using var stopped = await PutStatusAsync(client, admin, target, UserStatuses.Suspended, "stop");
        Assert.Equal(HttpStatusCode.Accepted, stopped.StatusCode);
        Assert.Equal(SyncPath(target.Id), stopped.Headers.Location?.AbsolutePath);
        var snapshot = (await stopped.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(UserStatuses.Suspended, snapshot.Status);
        Assert.Equal(3, snapshot.ClaimsSync?.DesiredVersion);
        Assert.Equal(2, snapshot.ClaimsSync?.SyncedVersion);
        Assert.Equal(ClaimsSyncActions.Revoke, snapshot.ClaimsSync?.PendingActions);
        Assert.Equal("Revoke_PermissionDenied", snapshot.ClaimsSync?.LastError);
        Assert.True(host.Disabled[target.Uid]);
        Assert.False(host.Claims[target.Uid].ContainsKey("role"));
        var stored = await db.Users.AsNoTracking().SingleAsync(u => u.UserId == target.Id, Ct);
        var cutoff = new DateTimeOffset(DateTime.SpecifyKind(stored.SessionValidAfter!.Value, DateTimeKind.Utc));
        Assert.Equal(UserStatuses.Suspended, stored.Status);
        var stoppedTarget = target with { ETag = snapshot.ETag! };

        host.FailVerificationForUid = target.Uid;
        using var important = await SendAsync(client, HttpMethod.Get, Path, target.Token);
        await ExpectProblemAsync(important, HttpStatusCode.Forbidden, "admin_required");
        using var reader = await SendAsync(client, HttpMethod.Get, ReaderPath, target.Token);
        Assert.Equal(HttpStatusCode.OK, reader.StatusCode);
        host.FailVerificationForUid = null;

        using var replay = await PutStatusAsync(client, admin, target, UserStatuses.Suspended, "stop");
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        using var stale = await PutStatusAsync(client, admin, target, UserStatuses.Suspended, "stale");
        await ExpectProblemAsync(stale, HttpStatusCode.PreconditionFailed, "etag_mismatch");
        using var reused = await PutStatusAsync(client, admin, target, UserStatuses.Active, "stop");
        await ExpectProblemAsync(reused, HttpStatusCode.Conflict, "idempotency_key_reused");
        using var premature = await PutStatusAsync(client, admin, stoppedTarget, UserStatuses.Active, "premature");
        await ExpectProblemAsync(premature, HttpStatusCode.Conflict, "suspension_sync_pending");
        Assert.Equal(["Disable", "Claims", "Revoke"], host.Writes.ToArray());

        host.FailRevoke = false;
        using var repaired = await SendAsync(client, HttpMethod.Post, SyncPath(target.Id), admin.Token, key: "retry-stop");
        Assert.Equal(HttpStatusCode.OK, repaired.StatusCode);
        host.FailEnable = true;
        using var resumed = await PutStatusAsync(client, admin, stoppedTarget, UserStatuses.Active, "resume");
        Assert.Equal(HttpStatusCode.Accepted, resumed.StatusCode);
        Assert.Equal(SyncPath(target.Id), resumed.Headers.Location?.AbsolutePath);
        var pending = (await resumed.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(UserStatuses.PendingActivation, pending.Status);
        Assert.Equal(4, pending.ClaimsSync?.DesiredVersion);
        Assert.Equal(ClaimsSyncActions.Enable, pending.ClaimsSync?.PendingActions);
        Assert.True(host.Disabled[target.Uid]);
        using var newVersionWhileDisabled = await SendAsync(client, HttpMethod.Get, Path,
            host.SignToken(target, AppRoles.Admin, 4, cutoff.ToUnixTimeSeconds()));
        await ExpectProblemAsync(newVersionWhileDisabled, HttpStatusCode.Forbidden, "admin_required");

        host.FailEnable = false;
        using var finished = await SendAsync(client, HttpMethod.Post, SyncPath(target.Id), admin.Token, key: "retry-resume");
        Assert.Equal(HttpStatusCode.OK, finished.StatusCode);
        var synced = (await finished.Content.ReadFromJsonAsync<AdminClaimsSyncStateDto>(Ct))!;
        Assert.Equal(4, synced.SyncedVersion);
        Assert.Equal(ClaimsSyncActions.None, synced.PendingActions);
        using var replayResume = await PutStatusAsync(client, admin, stoppedTarget, UserStatuses.Active, "resume");
        Assert.Equal(HttpStatusCode.OK, replayResume.StatusCode);
        var active = (await replayResume.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(UserStatuses.Active, active.Status);
        Assert.NotEqual(pending.ETag, active.ETag);
        Assert.Equal(stored.SessionValidAfter,
            await db.Users.Where(u => u.UserId == target.Id).Select(u => u.SessionValidAfter).SingleAsync(Ct));
        Assert.False(host.Disabled[target.Uid]);
        Assert.Equal(AppRoles.Admin, host.Claims[target.Uid]["role"]);
        Assert.Equal(["Disable", "Claims", "Revoke", "Revoke", "Claims", "Enable", "Enable"], host.Writes.ToArray());

        using var oldVersion = await SendAsync(client, HttpMethod.Get, Path, target.Token);
        await ExpectProblemAsync(oldVersion, HttpStatusCode.Forbidden, "admin_required");
        using var oldSession = await SendAsync(client, HttpMethod.Get, Path,
            host.SignToken(target, AppRoles.Admin, 4, cutoff.ToUnixTimeSeconds() - 1));
        await ExpectProblemAsync(oldSession, HttpStatusCode.Unauthorized, "authentication_required");
        using var newSession = await SendAsync(client, HttpMethod.Get, Path,
            host.SignToken(target, AppRoles.Admin, 4, cutoff.ToUnixTimeSeconds()));
        Assert.Equal(HttpStatusCode.OK, newSession.StatusCode);
    }

    /// <summary>論理削除後も内部 ID、旧 OID、紐付け、招待、プロフィールと過去監査を保持する。</summary>
    [SqlServerFact]
    public async Task SoftDeletePreservesDataAndCannotBeReactivated()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var actor = await host.SeedAsync(db, "target", AppRoles.Writer);
        var user = await db.Users.SingleAsync(u => u.UserId == actor.Id, Ct);
        user.EntraObjectId = Guid.NewGuid();
        user.ThumbnailUrl = "/fixture.png";
        var history = new UserAuditLog
        {
            ActorUserId = admin.Id, TargetUserId = actor.Id, Action = UserAuditActions.Create,
            Result = UserAuditResults.Success, Detail = "Fixture"
        };
        var invitation = new UserInvitation
        {
            TargetUserId = actor.Id, CreatedBy = admin.Id, Email = user.Email, TokenHash = new byte[32],
            ExpiresAt = DateTime.UtcNow.AddDays(1)
        };
        db.UserAuditLogs.Add(history);
        db.UserInvitations.Add(invitation);
        await db.SaveChangesAsync(Ct);
        var etag = $"\"{Convert.ToBase64String(user.RowVersion)}\"";
        using var client = CreateClient(host);
        var path = $"{Path}/{actor.Id}";

        host.FailClaimsWrite = true;
        using var deleted = await SendAsync(client, HttpMethod.Delete, path, admin.Token,
            key: "delete", etag: etag, body: new { reason = "Fixture" });
        Assert.Equal(HttpStatusCode.Accepted, deleted.StatusCode);
        Assert.Equal(SyncPath(actor.Id), deleted.Headers.Location?.AbsolutePath);
        var pending = (await deleted.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(UserStatuses.Deleted, pending.Status);
        Assert.Equal(3, pending.ClaimsSync?.DesiredVersion);
        var stored = await db.Users.AsNoTracking().SingleAsync(u => u.UserId == actor.Id, Ct);
        Assert.Equal(UserStatuses.Deleted, stored.Status);
        Assert.Equal(user.EntraObjectId, stored.EntraObjectId);
        Assert.Equal(user.ThumbnailUrl, stored.ThumbnailUrl);
        Assert.Equal(user.Email, stored.Email);
        Assert.NotNull(stored.SessionValidAfter);
        Assert.True(await db.UserIdentities.AnyAsync(i => i.UserId == actor.Id && i.ExternalUserId == actor.Uid, Ct));
        Assert.True(await db.UserInvitations.AnyAsync(i => i.Id == invitation.Id && i.TargetUserId == actor.Id, Ct));
        Assert.True(await db.UserAuditLogs.AnyAsync(a => a.Id == history.Id && a.Detail == history.Detail, Ct));
        using var resume = await PutStatusAsync(client, admin, actor with { ETag = pending.ETag! }, UserStatuses.Active, "restore");
        await ExpectProblemAsync(resume, HttpStatusCode.Conflict, "invalid_status_transition");

        host.FailClaimsWrite = false;
        using var retry = await SendAsync(client, HttpMethod.Post, SyncPath(actor.Id), admin.Token, key: "retry-delete");
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        using var replay = await SendAsync(client, HttpMethod.Delete, path, admin.Token,
            key: "delete", etag: etag, body: new { reason = "Fixture" });
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        using var sameState = await SendAsync(client, HttpMethod.Delete, path, admin.Token,
            key: "already-deleted", etag: pending.ETag);
        Assert.Equal(HttpStatusCode.NoContent, sameState.StatusCode);
        Assert.Equal(["Disable", "Claims", "Claims", "Revoke"], host.Writes.ToArray());
        var receipt = await db.UserAuditLogs.SingleAsync(a => a.OperationId == "delete", Ct);
        Assert.Equal((UserStatuses.Active, UserStatuses.Deleted, "Fixture", 3L),
            (receipt.BeforeState, receipt.AfterState, receipt.Detail, receipt.DesiredVersion));
    }

    /// <summary>最後の管理者の自己停止と自己削除を拒否し、入力の取り違えを防ぐ。</summary>
    [SqlServerFact]
    public async Task SelfSuspensionAndDeletionAreRejected()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "only-admin");
        using var client = CreateClient(host);
        using var selfStop = await PutStatusAsync(client, admin, admin, UserStatuses.Suspended, "self-stop");
        await ExpectProblemAsync(selfStop, HttpStatusCode.Forbidden, "self_suspension");
        using var selfDelete = await SendAsync(client, HttpMethod.Delete, $"{Path}/{admin.Id}", admin.Token,
            key: "self-delete", etag: admin.ETag);
        await ExpectProblemAsync(selfDelete, HttpStatusCode.Forbidden, "self_deletion");
        using var invalidStatus = await PutStatusAsync(client, admin, admin, UserStatuses.Deleted, "invalid-status");
        await ExpectProblemAsync(invalidStatus, HttpStatusCode.BadRequest, "invalid_status_change");
        Assert.Empty(host.Writes);
        Assert.False(await db.UserAuditLogs.AnyAsync(Ct));
    }

    /// <summary>相互の同時停止を直列化し、Active な管理者を残す。</summary>
    [SqlServerFact]
    public async Task ParallelSuspensionsLeaveOneActiveAdmin() => await VerifyParallelAdminChangesAsync(demote: false);

    /// <summary>停止とロール変更が同時でも同じ排他境界で Active な管理者を残す。</summary>
    [SqlServerFact]
    public async Task ParallelSuspensionAndDemotionLeaveOneActiveAdmin() => await VerifyParallelAdminChangesAsync(demote: true);

    private static async Task VerifyParallelAdminChangesAsync(bool demote)
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var a = await host.SeedAsync(db, "admin-a");
        var b = await host.SeedAsync(db, "admin-b");
        using var client = CreateClient(host);
        host.SynchronizeTwoAuthorizations();

        var changeA = demote
            ? SendAsync(client, HttpMethod.Put, RolePath(a.Id), b.Token, key: "demote-a", etag: a.ETag,
                body: new { role = AppRoles.User })
            : PutStatusAsync(client, b, a, UserStatuses.Suspended, "stop-a");
        var changeB = PutStatusAsync(client, a, b, UserStatuses.Suspended, "stop-b");
        using var responseA = await changeA;
        using var responseB = await changeB;

        var statuses = new[] { responseA.StatusCode, responseB.StatusCode };
        Assert.Single(statuses, status => status == HttpStatusCode.Forbidden);
        Assert.Single(statuses, status => status is HttpStatusCode.OK or HttpStatusCode.Accepted);
        Assert.Equal(1, await db.Users.CountAsync(u => u.Role == AppRoles.Admin && u.Status == UserStatuses.Active, Ct));
        Assert.Equal(1, await db.UserAuditLogs.CountAsync(audit => audit.IsOperationReceipt, Ct));
        Assert.Equal(1, await db.ClaimsSyncStates.CountAsync(state => state.DesiredVersion == 3, Ct));
    }

    /// <summary>DB 確定に失敗した停止はユーザー状態・失効基準・同期予定を残さず、Firebase を更新しない。</summary>
    [SqlServerFact]
    public async Task SuspensionAuditFailureRollsBackStatusAndSyncPlan()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE UserAuditLogs ADD CONSTRAINT CK_Fixture_NoStatusReceipt CHECK (Action <> N'StatusChange');
            """, Ct);
        using var client = CreateClient(host);

        using var failed = await PutStatusAsync(client, admin, target, UserStatuses.Suspended, "rollback");
        await ExpectProblemAsync(failed, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        var stored = await db.Users.AsNoTracking().SingleAsync(u => u.UserId == target.Id, Ct);
        Assert.Equal(UserStatuses.Active, stored.Status);
        Assert.Null(stored.SessionValidAfter);
        var state = await db.ClaimsSyncStates.AsNoTracking().SingleAsync(row => row.UserId == target.Id, Ct);
        Assert.Equal(2, state.DesiredVersion);
        Assert.Equal(ClaimsSyncActions.None, state.PendingActions);
        Assert.False(await db.UserAuditLogs.AnyAsync(Ct));
        Assert.Empty(host.Writes);
    }

    /// <summary>停止後に紐付けが失効した場合は、同じ連絡先メールでも再開できない。</summary>
    [SqlServerFact]
    public async Task ResumeRequiresAnActiveFirebaseBinding()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        using var client = CreateClient(host);

        using var stopped = await PutStatusAsync(client, admin, target, UserStatuses.Suspended, "stop");
        Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
        var binding = await db.UserIdentities.SingleAsync(i => i.UserId == target.Id, Ct);
        binding.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);
        using var resume = await PutStatusAsync(client, admin, target with { ETag = stopped.Headers.ETag!.ToString() },
            UserStatuses.Active, "resume");
        await ExpectProblemAsync(resume, HttpStatusCode.Conflict, "resume_binding_required");

        using var deleted = await SendAsync(client, HttpMethod.Delete, $"{Path}/{target.Id}", admin.Token,
            key: "delete", etag: stopped.Headers.ETag.ToString());
        Assert.Equal(HttpStatusCode.Accepted, deleted.StatusCode);
        var pending = (await deleted.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(UserStatuses.Deleted, pending.Status);
        Assert.Equal("InvalidBinding", pending.ClaimsSync?.LastError);
        Assert.Equal(["Disable", "Claims", "Revoke"], host.Writes.ToArray());
    }

    /// <summary>Firebase の有効化後に DB 確定が失敗しても、再同期は確認済みの外部更新を再送しない。</summary>
    [SqlServerFact]
    public async Task ResumeRechecksFirebaseAfterActivationCommitFailure()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        using var client = CreateClient(host);

        using var stopped = await PutStatusAsync(client, admin, target, UserStatuses.Suspended, "stop");
        Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE Users ADD CONSTRAINT CK_Fixture_NoTargetActivation
                CHECK (Status <> N'Active' OR UserName <> N'target');
            """, Ct);

        using var resumed = await PutStatusAsync(client, admin, target with { ETag = stopped.Headers.ETag!.ToString() },
            UserStatuses.Active, "resume");
        Assert.Equal(HttpStatusCode.Accepted, resumed.StatusCode);
        var pending = (await resumed.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(UserStatuses.PendingActivation, pending.Status);
        Assert.Equal(3, pending.ClaimsSync?.SyncedVersion);
        Assert.Equal(4, pending.ClaimsSync?.DesiredVersion);
        Assert.False(host.Disabled[target.Uid]);
        Assert.Equal("InFlight_Enable", pending.ClaimsSync?.LastError);

        await db.Database.ExecuteSqlRawAsync("ALTER TABLE Users DROP CONSTRAINT CK_Fixture_NoTargetActivation;", Ct);
        using var retry = await SendAsync(client, HttpMethod.Post, SyncPath(target.Id), admin.Token, key: "retry");
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(UserStatuses.Active,
            await db.Users.Where(u => u.UserId == target.Id).Select(u => u.Status).SingleAsync(Ct));
        Assert.Equal(["Disable", "Claims", "Revoke", "Claims", "Enable"], host.Writes.ToArray());
    }

    /// <summary>Firebase との紐付け履歴がないユーザーは、外部更新なしで論理削除できる。</summary>
    [SqlServerFact]
    public async Task SoftDeleteOfUnboundUserDoesNotQueueFirebaseActions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "legacy", AppRoles.User, bound: false);
        using var client = CreateClient(host);

        using var deleted = await SendAsync(client, HttpMethod.Delete, $"{Path}/{target.Id}", admin.Token,
            key: "delete-unbound", etag: target.ETag);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(UserStatuses.Deleted,
            await db.Users.Where(u => u.UserId == target.Id).Select(u => u.Status).SingleAsync(Ct));
        Assert.False(await db.ClaimsSyncStates.AnyAsync(state => state.UserId == target.Id, Ct));
        Assert.Empty(host.Writes);
    }

    private static Task<HttpResponseMessage> PutStatusAsync(HttpClient client, Actor admin, Actor target, string status, string key)
        => SendAsync(client, HttpMethod.Put, $"{Path}/{target.Id}/status", admin.Token, key: key, etag: target.ETag,
            body: new { status });
}

/// <summary>署名済み JWT だけを確認する通常 API をテストホストで再現する。</summary>
[ApiController]
[Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
public sealed class LifecycleReaderTestController : ControllerBase
{
    /// <summary>通常閲覧ポリシーが許可した場合に 200 を返す。</summary>
    [HttpGet("/__test/lifecycle-reader")]
    public IActionResult Read() => Ok();
}
