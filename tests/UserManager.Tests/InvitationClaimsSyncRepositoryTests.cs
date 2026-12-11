using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Tests;

/// <summary>接続なしで再試行対象の選択と不正な秘密値・受付入力の拒否を確認する。</summary>
public class InvitationClaimsSyncRepositoryTests
{
    /// <summary>未同期の即時・期限到達行だけを上限付きで取得し、追跡しない。</summary>
    [Fact]
    public async Task GetDueAsync_ExcludesSyncedAndFutureRowsAndLimitsBatch()
    {
        await using var db = Open();
        var now = DateTime.UtcNow;
        db.ClaimsSyncStates.AddRange(
            MakeState(ClaimsSyncStatuses.Pending, null),
            MakeState(ClaimsSyncStatuses.Error, now.AddMinutes(-1)),
            MakeState(ClaimsSyncStatuses.Unknown, now),
            MakeState(ClaimsSyncStatuses.Pending, now.AddMinutes(1)),
            MakeState(ClaimsSyncStatuses.Synced, null));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        var repository = new ClaimsSyncStateRepository(db);
        var due = await repository.GetDueAsync(now, ct: TestContext.Current.CancellationToken);
        due.Select(s => s.Status).Should().BeEquivalentTo(new[] { "Pending", "Error", "Unknown" });
        (await repository.GetDueAsync(now, 2, TestContext.Current.CancellationToken)).Should().HaveCount(2);
        db.ChangeTracker.Entries().Should().BeEmpty();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.GetDueAsync(now, 51, TestContext.Current.CancellationToken));
    }

    /// <summary>生トークンや不正な長さの値をハッシュとして追加・検索しない。</summary>
    [Fact]
    public async Task Invitation_RejectsInvalidHashBeforeStorageOrLookup()
    {
        await using var db = Open();
        var repository = new UserInvitationRepository(db);
        Assert.Throws<ArgumentException>(() => repository.Add(new UserInvitation { TokenHash = new byte[31] }));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByTokenHashAsync(new byte[33], TestContext.Current.CancellationToken));
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    /// <summary>受付情報が不足した成功監査や失敗監査を業務確定前に拒否する。</summary>
    [Theory]
    [InlineData("Hash")]
    [InlineData("OperationId")]
    [InlineData("Result")]
    [InlineData("IdKind")]
    public async Task CommitAsync_RejectsInvalidReceiptBeforeStartingTransaction(string invalid)
    {
        await using var db = Open();
        var audit = new UserAuditLog
        {
            ActorUserId = Guid.NewGuid(), Action = UserAuditActions.RoleChange,
            ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId,
            Result = UserAuditResults.Success, OperationId = "fixture-operation",
        };
        if (invalid == "OperationId") audit.OperationId = " ";
        if (invalid == "Result") audit.Result = UserAuditResults.Failure;
        if (invalid == "IdKind") audit.ActorIdKind = UserAuditIdKinds.LegacyEntraOid;
        await Assert.ThrowsAsync<ArgumentException>(() => new UserManagementUnitOfWork(db)
            .CommitAsync(audit, new byte[invalid == "Hash" ? 31 : 32], TestContext.Current.CancellationToken));
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    private static UserDbContext Open() => new(new DbContextOptionsBuilder<UserDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static ClaimsSyncState MakeState(string status, DateTime? next) => new()
    {
        UserId = Guid.NewGuid(), DesiredVersion = 1, Status = status, NextAttemptAt = next,
    };
}
