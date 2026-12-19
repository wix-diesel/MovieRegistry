using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UserManager.API.Application.Interfaces;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>実 SQL Server 上で招待の排他と業務・同期・監査の原子的保存を確認する。</summary>
public class InvitationClaimsSyncSqlServerTests
{
    private const string PreviousMigration = "20261117010000_AddFirebaseIdentityFoundation";
    private const string Issuer = "https://securetoken.google.com/fixture-project";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>自動巻き戻しによる招待・同期・操作受付履歴の削除を拒否する。</summary>
    [Fact]
    public void Migration_RejectsAutomaticDownToPreserveHistory()
    {
        using var db = new UserDbContext(new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlServer("Server=localhost;Database=unused;Integrated Security=true;TrustServerCertificate=true").Options);
        Assert.Throws<NotSupportedException>(() => db.GetService<IMigrator>().GenerateScript(
            "20261117022855_AddInvitationsAndClaimsSync", PreviousMigration));
    }

    /// <summary>既存の未申請招待と管理者受付を残したまま、招待申請の列を追加する。</summary>
    [SqlServerFact]
    public async Task RegistrationMigration_PreservesExistingInvitationsAndAdminReceipts()
    {
        await using var database = await TestDatabase.CreateAsync(migrate: false);
        await using var db = database.Open();
        const string previous = "20261117022855_AddInvitationsAndClaimsSync";
        await db.GetService<IMigrator>().MigrateAsync(previous, Ct);
        var creator = MakeUser();
        // 移行前のスキーマには CanInvite がないため、この時点の列だけで初期データを作る。
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO [Users] ([UserId],[Email],[UserName],[Role],[Status],[CreatedAt],[UpdatedAt])
            VALUES ({creator.UserId},{creator.Email},{creator.UserName},{creator.Role},{creator.Status},
                {creator.CreatedAt},{creator.UpdatedAt});
            """, Ct);
        var invitation = MakeInvitation(creator.UserId);
        var receipt = Hash();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO [UserInvitations] ([Id],[Email],[TokenHash],[InitialRole],[ExpiresAt],[CreatedBy],[CreatedAt])
            VALUES ({invitation.Id},{invitation.Email},{invitation.TokenHash},{invitation.InitialRole},
                {invitation.ExpiresAt},{creator.UserId},{invitation.CreatedAt});
            INSERT INTO [UserAuditLogs] ([Id],[ActorUserId],[TargetUserId],[Action],[Result],[OperationId],
                [CreatedAt],[ActorIdKind],[TargetIdKind],[IsOperationReceipt],[RequestHash])
            VALUES ({Guid.NewGuid()},{creator.UserId},{Guid.Empty},N'InvitationIssue',N'Success',N'fixture-operation',
                {invitation.CreatedAt},N'InternalUserId',N'InternalUserId',1,{receipt});
            """, Ct);

        await db.Database.MigrateAsync(Ct);

        Assert.False((await db.Users.AsNoTracking().SingleAsync(Ct)).CanInvite);
        var current = await db.UserInvitations.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(invitation.Id, current.Id);
        Assert.Equal(invitation.TokenHash, current.TokenHash);
        Assert.Null(current.CandidateUserName);
        Assert.Null(current.MailboxChallengeHash);
        Assert.Equal(0, current.MailboxFailedAttempts);
        var audit = await db.UserAuditLogs.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(creator.UserId, audit.ActorUserId);
        Assert.True(audit.IsOperationReceipt);
        Assert.Equal(receipt, audit.RequestHash);
        Assert.Null(audit.ActorFirebaseIssuer);
        Assert.Throws<NotSupportedException>(() => db.GetService<IMigrator>().GenerateScript(
            "20261118094558_AddInvitationRegistration", previous));
    }

    /// <summary>旧行と過去の重複監査を保全し、招待・同期状態を別コンテキストから再取得できる。</summary>
    [SqlServerFact]
    public async Task Migration_PreservesLegacyRowsAndPersistsInvitationAndUnknownSync()
    {
        await using var database = await TestDatabase.CreateAsync(migrate: false);
        var user = MakeUser();
        var oid = Guid.NewGuid();
        user.EntraObjectId = oid;
        user.ThumbnailUrl = $"thumbnails/{user.UserId}";
        await using (var db = database.Open())
        {
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration, Ct);
            var now = DateTime.UtcNow;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [Users] ([UserId],[EntraObjectId],[Email],[UserName],[ThumbnailUrl],[Role],[Status],[CreatedAt],[UpdatedAt])
                VALUES ({user.UserId},{oid},{user.Email},{user.UserName},{user.ThumbnailUrl},N'User',N'Active',{now},{now})
                """, Ct);
            for (var i = 0; i < 2; i++)
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO [UserAuditLogs] ([Id],[ActorUserId],[TargetUserId],[Action],[Result],[OperationId],[CreatedAt])
                    VALUES ({Guid.NewGuid()},{oid},{oid},N'RoleChange',N'Success',N'existing-operation',{now})
                    """, Ct);
            await db.Database.MigrateAsync(Ct);
            (await db.UserInvitations.CountAsync(Ct)).Should().Be(0);
            (await db.ClaimsSyncStates.CountAsync(Ct)).Should().Be(0);
            (await db.UserAuditLogs.CountAsync(a => !a.IsOperationReceipt && a.RequestHash == null, Ct)).Should().Be(2);
            var invitation = MakeInvitation(user.UserId);
            invitation.TargetUserId = user.UserId;
            invitation.CandidateIssuer = Issuer;
            invitation.CandidateFirebaseUid = "fixture-candidate";
            invitation.CandidateProvider = "google.com";
            invitation.CandidateProviderSubject = "fixture-subject";
            invitation.ClaimedAt = now;
            invitation.VerificationChallengeHash = Hash();
            invitation.VerificationExpiresAt = now.AddMinutes(30);
            invitation.VerificationMethod = "AdminIdentityConfirmed";
            invitation.VerifiedAt = now;
            invitation.ApprovedBy = user.UserId;
            invitation.ApprovedAt = now;
            new UserInvitationRepository(db).Add(invitation);
            new ClaimsSyncStateRepository(db).Add(new ClaimsSyncState
            {
                UserId = user.UserId, DesiredVersion = 3, SyncedVersion = 2,
                Status = ClaimsSyncStatuses.Unknown,
                PendingActions = ClaimsSyncActions.Claims | ClaimsSyncActions.Disable | ClaimsSyncActions.Revoke,
                AttemptCount = 2, LastAttemptAt = now, NextAttemptAt = now.AddMinutes(5), LastErrorCode = "timeout",
            });
            await db.SaveChangesAsync(Ct);
        }
        await using var verify = database.Open();
        var saved = await verify.Users.SingleAsync(Ct);
        saved.UserId.Should().Be(user.UserId);
        saved.EntraObjectId.Should().Be(oid);
        saved.ThumbnailUrl.Should().Be(user.ThumbnailUrl);
        var invite = await verify.UserInvitations.SingleAsync(Ct);
        invite.TokenHash.Should().HaveCount(32);
        invite.VerificationChallengeHash.Should().HaveCount(32);
        invite.RowVersion.Should().HaveCount(8);
        invite.ApprovedBy.Should().Be(user.UserId);
        invite.CandidateFirebaseUid.Should().Be("fixture-candidate");
        var sync = await new ClaimsSyncStateRepository(verify).GetAsync(user.UserId, Ct);
        sync!.Status.Should().Be(ClaimsSyncStatuses.Unknown);
        sync.DesiredVersion.Should().Be(3);
        sync.SyncedVersion.Should().Be(2);
        sync.LastErrorCode.Should().Be("timeout");
        sync.RowVersion.Should().HaveCount(8);
        (await new ClaimsSyncStateRepository(verify).GetDueAsync(DateTime.UtcNow, ct: Ct)).Should().BeEmpty();
        (await new ClaimsSyncStateRepository(verify).GetDueAsync(DateTime.UtcNow.AddMinutes(6), ct: Ct)).Should().ContainSingle();
    }

    /// <summary>同じ招待を二つの UID が同時に取得しても、一方だけを確保する。</summary>
    [SqlServerFact]
    public async Task ConcurrentClaim_AllowsExactlyOneUidAndDoesNotReplaceItsChallenge()
    {
        await using var database = await TestDatabase.CreateAsync();
        var invitation = await SeedInvitationAsync(database);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> ClaimAsync(string uid)
        {
            await using var db = database.Open();
            await start.Task;
            return await new UserInvitationRepository(db).TryClaimAsync(invitation.Id, invitation.RowVersion, MakeClaim(uid), Ct);
        }
        var first = ClaimAsync("first-uid");
        var second = ClaimAsync("second-uid");
        start.SetResult();
        (await Task.WhenAll(first, second)).Should().BeEquivalentTo(new[] { true, false });

        await using var verify = database.Open();
        var repository = new UserInvitationRepository(verify);
        var saved = await repository.GetByTokenHashAsync(invitation.TokenHash, Ct);
        saved!.CandidateFirebaseUid.Should().Be(first.Result ? "first-uid" : "second-uid");
        saved.CandidateIssuer.Should().Be(Issuer);
        saved.RowVersion.Should().NotEqual(invitation.RowVersion);
        var originalChallenge = saved.VerificationChallengeHash!.ToArray();
        (await repository.TryClaimAsync(saved.Id, saved.RowVersion, MakeClaim(saved.CandidateFirebaseUid!), Ct)).Should().BeFalse();
        (await repository.GetAsync(saved.Id, Ct))!.VerificationChallengeHash.Should().Equal(originalChallenge);
    }

    /// <summary>期限切れ・取消・受諾済み・古い rowversion では初回申請を拒否する。</summary>
    [Theory]
    [InlineData("Expired")]
    [InlineData("Revoked")]
    [InlineData("Accepted")]
    [InlineData("Stale")]
    public async Task Claim_RejectsInvalidInvitationState(string state)
    {
        RequireSql();
        await using var database = await TestDatabase.CreateAsync();
        var invitation = await SeedInvitationAsync(database);
        await using var db = database.Open();
        var saved = await db.UserInvitations.SingleAsync(Ct);
        if (state == "Expired") saved.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        if (state == "Revoked") saved.RevokedAt = DateTime.UtcNow;
        if (state == "Accepted") saved.AcceptedAt = DateTime.UtcNow;
        if (state == "Stale") saved.InitialRole = "Writer";
        await db.SaveChangesAsync(Ct);
        var version = state == "Stale" ? invitation.RowVersion : saved.RowVersion;
        (await new UserInvitationRepository(db).TryClaimAsync(saved.Id, version, MakeClaim("fixture-uid"), Ct)).Should().BeFalse();
        (await db.UserInvitations.AsNoTracking().SingleAsync(Ct)).CandidateFirebaseUid.Should().BeNull();
    }

    /// <summary>別ユーザーへの同時操作でも、同じ受付キーの二重確定を一意制約で拒否する。</summary>
    [SqlServerFact]
    public async Task ConcurrentOperation_RejectsDuplicateReceiptAndRollsBackLosingBusinessChange()
    {
        await using var database = await TestDatabase.CreateAsync();
        var users = new[] { MakeUser(), MakeUser() };
        await using (var db = database.Open())
        {
            db.Users.AddRange(users);
            await db.SaveChangesAsync(Ct);
        }
        var actor = Guid.NewGuid();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> CommitAsync(Guid userId)
        {
            await using var db = database.Open();
            var user = await db.Users.SingleAsync(u => u.UserId == userId, Ct);
            user.Role = "Writer";
            new ClaimsSyncStateRepository(db).Add(new ClaimsSyncState { UserId = userId, DesiredVersion = 1 });
            await start.Task;
            try
            {
                await new UserManagementUnitOfWork(db).CommitAsync(MakeAudit(actor, userId, "same-operation"), Hash(), Ct);
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                db.ChangeTracker.Entries().Should().BeEmpty();
                return false;
            }
        }
        var first = CommitAsync(users[0].UserId);
        var second = CommitAsync(users[1].UserId);
        start.SetResult();
        (await Task.WhenAll(first, second)).Should().BeEquivalentTo(new[] { true, false });
        await using var verify = database.Open();
        (await verify.Users.CountAsync(Ct)).Should().Be(2);
        (await verify.Users.CountAsync(u => u.Role == "Writer", Ct)).Should().Be(1);
        (await verify.Users.CountAsync(u => u.Role == "User", Ct)).Should().Be(1);
        (await verify.ClaimsSyncStates.CountAsync(Ct)).Should().Be(1);
        var audit = await verify.UserAuditLogs.SingleAsync(Ct);
        audit.IsOperationReceipt.Should().BeTrue();
        audit.RequestHash.Should().HaveCount(32);
        (await verify.ClaimsSyncStates.SingleAsync(Ct)).UserId.Should().Be(audit.TargetUserId);
    }

    /// <summary>どの保存対象が不正でも、業務・招待・ID・同期予定・成功監査をまとめて戻す。</summary>
    [Theory]
    [InlineData("User")]
    [InlineData("Sync")]
    [InlineData("Audit")]
    public async Task CommitFailure_RollsBackAllChangesAndRetainsOriginalUser(string failure)
    {
        RequireSql();
        await using var database = await TestDatabase.CreateAsync();
        var invitation = await SeedInvitationAsync(database);
        Guid? originalOid;
        string? originalThumbnail;
        await using (var db = database.Open())
        {
            var user = await db.Users.SingleAsync(Ct);
            user.EntraObjectId = Guid.NewGuid();
            user.ThumbnailUrl = $"thumbnails/{user.UserId}";
            await db.SaveChangesAsync(Ct);
            originalOid = user.EntraObjectId;
            originalThumbnail = user.ThumbnailUrl;
            user.Status = UserStatuses.Suspended;
            if (failure == "User") user.UserName = new string('x', 101);
            (await db.UserInvitations.SingleAsync(Ct)).AcceptedAt = DateTime.UtcNow;
            db.UserIdentities.Add(new UserIdentity { UserId = user.UserId, Issuer = Issuer, ExternalUserId = "fixture-uid" });
            new ClaimsSyncStateRepository(db).Add(new ClaimsSyncState
            {
                UserId = user.UserId, DesiredVersion = failure == "Sync" ? 0 : 1,
            });
            var audit = MakeAudit(user.UserId, user.UserId, "rollback-operation");
            if (failure == "Audit") audit.Action = new string('x', 65);
            await Assert.ThrowsAsync<DbUpdateException>(() => new UserManagementUnitOfWork(db).CommitAsync(audit, Hash(), Ct));
            db.ChangeTracker.Entries().Should().BeEmpty();
            await db.SaveChangesAsync(Ct);
        }
        await using var verify = database.Open();
        var saved = await verify.Users.SingleAsync(Ct);
        saved.UserId.Should().Be(invitation.CreatedBy);
        saved.EntraObjectId.Should().Be(originalOid);
        saved.ThumbnailUrl.Should().Be(originalThumbnail);
        saved.Status.Should().Be(UserStatuses.Active);
        saved.UserName.Should().Be("テストユーザー");
        (await verify.UserInvitations.SingleAsync(Ct)).AcceptedAt.Should().BeNull();
        (await verify.UserIdentities.CountAsync(Ct)).Should().Be(0);
        (await verify.ClaimsSyncStates.CountAsync(Ct)).Should().Be(0);
        (await verify.UserAuditLogs.CountAsync(Ct)).Should().Be(0);
    }

    /// <summary>承認時の新規ユーザー・招待受諾・ID 紐付け・同期予定・成功受付を一度に保存する。</summary>
    [SqlServerFact]
    public async Task CommitAsync_PersistsAcceptanceIdentitySyncAndReceiptTogether()
    {
        await using var database = await TestDatabase.CreateAsync();
        var invitation = await SeedInvitationAsync(database);
        var user = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.Add(user);
            user.Status = UserStatuses.PendingActivation;
            var savedInvitation = (await new UserInvitationRepository(db).GetAsync(invitation.Id, Ct))!;
            savedInvitation.TargetUserId = user.UserId;
            savedInvitation.AcceptedAt = DateTime.UtcNow;
            savedInvitation.ApprovedBy = invitation.CreatedBy;
            savedInvitation.ApprovedAt = DateTime.UtcNow;
            db.UserIdentities.Add(new UserIdentity { UserId = user.UserId, Issuer = Issuer, ExternalUserId = "accepted-uid" });
            new ClaimsSyncStateRepository(db).Add(new ClaimsSyncState { UserId = user.UserId, DesiredVersion = 1 });
            await new UserManagementUnitOfWork(db).CommitAsync(MakeAudit(invitation.CreatedBy, user.UserId, "accept-operation"), Hash(), Ct);
        }
        await using (var verify = database.Open())
        {
            (await verify.Users.SingleAsync(u => u.UserId == user.UserId, Ct)).Status.Should().Be(UserStatuses.PendingActivation);
            (await verify.UserInvitations.SingleAsync(Ct)).AcceptedAt.Should().NotBeNull();
            (await verify.UserIdentities.SingleAsync(Ct)).UserId.Should().Be(user.UserId);
            (await verify.ClaimsSyncStates.SingleAsync(Ct)).DesiredVersion.Should().Be(1);
            (await verify.UserAuditLogs.SingleAsync(Ct)).IsOperationReceipt.Should().BeTrue();
        }
        await using (var duplicate = database.Open())
        {
            var another = MakeInvitation(invitation.CreatedBy);
            another.TokenHash = invitation.TokenHash;
            new UserInvitationRepository(duplicate).Add(another);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync(Ct));
            error.InnerException.Should().BeOfType<SqlException>().Which.Number.Should().BeOneOf(2601, 2627);
        }
        await using (var deletion = database.Open())
        {
            deletion.Users.Remove(await deletion.Users.SingleAsync(u => u.UserId == user.UserId, Ct));
            await Assert.ThrowsAsync<DbUpdateException>(() => deletion.SaveChangesAsync(Ct));
        }
        await using var retained = database.Open();
        (await retained.Users.CountAsync(Ct)).Should().Be(2);
        (await retained.UserInvitations.CountAsync(Ct)).Should().Be(1);
        (await retained.ClaimsSyncStates.CountAsync(Ct)).Should().Be(1);
    }

    /// <summary>受付の一意性は実行者と操作種別の単位とし、同一操作の同期試行監査を妨げない。</summary>
    [SqlServerFact]
    public async Task OperationReceipt_ScopesUniquenessAndExcludesAttemptAudit()
    {
        await using var database = await TestDatabase.CreateAsync();
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();
        await using var db = database.Open();
        var unitOfWork = new UserManagementUnitOfWork(db);
        await unitOfWork.CommitAsync(MakeAudit(actor, target, "fixture-operation"), Hash(), Ct);
        await unitOfWork.CommitAsync(MakeAudit(Guid.NewGuid(), target, "fixture-operation"), Hash(), Ct);
        var anotherAction = MakeAudit(actor, target, "fixture-operation");
        anotherAction.Action = UserAuditActions.Delete;
        await unitOfWork.CommitAsync(anotherAction, Hash(), Ct);
        db.UserAuditLogs.AddRange(MakeAudit(actor, target, "fixture-operation"), MakeAudit(actor, target, "fixture-operation"));
        await db.SaveChangesAsync(Ct);
        (await db.UserAuditLogs.CountAsync(Ct)).Should().Be(5);
        (await db.UserAuditLogs.CountAsync(a => a.IsOperationReceipt, Ct)).Should().Be(3);
    }

    /// <summary>新しい目標が保存された後に古い同期結果で完了状態を上書きできない。</summary>
    [SqlServerFact]
    public async Task SyncRowVersion_RejectsStaleCompletion()
    {
        await using var database = await TestDatabase.CreateAsync();
        var user = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.Add(user);
            db.ClaimsSyncStates.Add(new ClaimsSyncState { UserId = user.UserId, DesiredVersion = 1 });
            await db.SaveChangesAsync(Ct);
        }
        await using var first = database.Open();
        await using var second = database.Open();
        var current = (await new ClaimsSyncStateRepository(first).GetAsync(user.UserId, Ct))!;
        var stale = (await new ClaimsSyncStateRepository(second).GetAsync(user.UserId, Ct))!;
        current.DesiredVersion = 2;
        await first.SaveChangesAsync(Ct);
        stale.SyncedVersion = 1;
        stale.Status = ClaimsSyncStatuses.Synced;
        stale.PendingActions = ClaimsSyncActions.None;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));
        await using var verify = database.Open();
        var saved = await verify.ClaimsSyncStates.SingleAsync(Ct);
        saved.DesiredVersion.Should().Be(2);
        saved.SyncedVersion.Should().BeNull();
        saved.Status.Should().Be(ClaimsSyncStatuses.Pending);
    }

    private static void RequireSql()
    {
        Assert.SkipWhen(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("USERMANAGER_TEST_SQLSERVER")),
            "専用 SQL Server 用の USERMANAGER_TEST_SQLSERVER が未設定です。");
    }

    private static byte[] Hash() => SHA256.HashData(Guid.NewGuid().ToByteArray());
    private static User MakeUser() => new()
    {
        UserId = Guid.NewGuid(), Email = $"fixture-{Guid.NewGuid():N}@example.test", UserName = "テストユーザー",
    };
    private static UserInvitation MakeInvitation(Guid creator) => new()
    {
        Email = "invitee@example.test", TokenHash = Hash(), CreatedBy = creator, ExpiresAt = DateTime.UtcNow.AddHours(72),
    };
    private static InvitationClaim MakeClaim(string uid) => new(Issuer, uid, "google.com", "fixture-subject",
        Hash(), DateTime.UtcNow, DateTime.UtcNow.AddMinutes(30));
    private static UserAuditLog MakeAudit(Guid actor, Guid target, string operationId) => new()
    {
        ActorUserId = actor, TargetUserId = target, Action = UserAuditActions.RoleChange,
        ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId,
        OperationId = operationId, Result = UserAuditResults.Success, DesiredVersion = 1,
    };
    private static async Task<UserInvitation> SeedInvitationAsync(TestDatabase database)
    {
        await using var db = database.Open();
        var creator = MakeUser();
        db.Users.Add(creator);
        var invitation = MakeInvitation(creator.UserId);
        new UserInvitationRepository(db).Add(invitation);
        await db.SaveChangesAsync(Ct);
        return invitation;
    }
}
