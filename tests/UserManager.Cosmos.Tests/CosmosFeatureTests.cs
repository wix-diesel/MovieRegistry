using System.Security.Claims;
using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Hosting;
using MovieCollector.Shared.Authorization;
using Moq;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Mappers;
using UserManager.API.Application.Services;
using UserManager.API.Cli;
using UserManager.API.Controllers;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Cosmos.Tests;

/// <summary>実際の業務サービスを Emulator の独立したコンテナで実行する。</summary>
public sealed class CosmosFeatureTests(CosmosEmulatorFixture fixture) : IClassFixture<CosmosEmulatorFixture>
{
    private const string Issuer = "https://securetoken.google.com/emulator-tests";
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private static TimeProvider Clock => TimeProvider.System;

    /// <summary>最新権限、管理更新の再送、旧 ETag と最後の管理者の保護を確認する。</summary>
    [Fact]
    public async Task CurrentAuthorizationAndAdminChangeUseCommittedState()
    {
        var (containerId, store) = await fixture.CreateStoreAsync(Ct);
        using var client = fixture.CreateClient();
        var replica = fixture.GetStore(client, containerId);
        var initial = Session(store);
        var admin = await SeedAsync(initial, "admin", AppRoles.Admin);
        var target = await SeedAsync(initial, "target", AppRoles.Writer);

        var principal = Principal(admin, "admin");
        var firebase = Firebase("admin");
        var read = Resolver(Session(replica), firebase.Object);
        var authorized = await read.ResolveAsync(principal, "token", new FirebaseHumanCurrentRequirement(AppRoles.Admin), Ct);
        Assert.True(authorized.IsSuccessful, authorized.Error?.Message);

        var sync = Mock.Of<IClaimsSyncService>(service => service.SyncAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())
            == Task.FromResult(Result.FromValue(ClaimsSyncOutcome.Deferred)));
        var db = Session(store);
        var service = new FirebaseAdminUserService(db, new UserManagementUnitOfWork(db, Resolver(db, firebase.Object)), sync,
            new AdminUserMapper(), Clock, NullLogger<FirebaseAdminUserService>.Instance);

        var list = await service.GetUsersAsync(principal, 2, 1, Ct);
        Assert.True(list.IsSuccessful, list.Error?.Message);
        Assert.Equal(2, list.Value.TotalItems);
        Assert.Single(list.Value.Items);

        var request = new FirebaseAdminRoleUpdateDto { Role = AppRoles.User };
        var version = target.RowVersion;
        var first = await service.UpdateRoleAsync(principal, target.UserId, request, version, "role", Ct);
        Assert.True(first.IsSuccessful, first.Error?.Message);
        var replay = await service.UpdateRoleAsync(principal, target.UserId, request, version, "role", Ct);
        Assert.True(replay.IsSuccessful, replay.Error?.Message);
        var stale = await service.UpdateRoleAsync(principal, target.UserId,
            new FirebaseAdminRoleUpdateDto { Role = AppRoles.Writer }, version, "stale", Ct);
        Assert.Equal(FirebaseAdminUserErrorKind.PreconditionFailed, Assert.IsType<FirebaseAdminUserError>(stale.Error).Kind);
        var etag = new Microsoft.AspNetCore.Http.DefaultHttpContext().Request;
        etag.Headers.IfMatch = FirebaseAdminUserService.FormatETag((await db.UserAsync(target.UserId, Ct))!.RowVersion);
        Assert.NotNull(etag.ReadIfMatch());

        var last = await service.UpdateRoleAsync(principal, admin.UserId, request, admin.RowVersion, "last-admin", Ct);
        Assert.False(last.IsSuccessful);
        Assert.Single(await db.QueryAsync((UserAuditLog audit) => audit.IsOperationReceipt, Ct));

        var revoker = Session(replica);
        var binding = await CosmosIdentityRepository.FindForUserAsync(revoker, admin.UserId, Ct, track: true);
        binding!.RevokedAt = DateTime.UtcNow;
        await revoker.SaveChangesAsync(Ct);
        var denied = await read.ResolveAsync(principal, "token", new FirebaseHumanCurrentRequirement(AppRoles.Admin), Ct);
        Assert.Equal(CurrentUserAuthorizationFailure.Forbidden, Assert.IsType<CurrentUserAuthorizationException>(denied.Error).Failure);
    }

    /// <summary>実行者の失効と競合した更新および成功監査を同時に拒否する。</summary>
    [Fact]
    public async Task ConcurrentRevocationRejectsBusinessWriteAndReceipt()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var actor = await SeedAsync(Session(store), "actor", AppRoles.Admin);
        var target = await SeedAsync(Session(store), "other", AppRoles.Admin);
        var db = Session(store);
        var unit = new UserManagementUnitOfWork(db, Resolver(db, Firebase("actor").Object));
        var result = await unit.ExecuteAsVerifiedFirebaseAdminAsync(Principal(actor, "actor"), async id =>
        {
            var edited = await db.UserAsync(target.UserId, Ct);
            edited!.Role = AppRoles.User;
            unit.AddOperationReceipt(new UserAuditLog
            {
                ActorUserId = id, TargetUserId = target.UserId, ActorIdKind = UserAuditIdKinds.InternalUserId,
                TargetIdKind = UserAuditIdKinds.InternalUserId, Action = UserAuditActions.RoleChange,
                Result = UserAuditResults.Success, OperationId = "racing"
            }, new byte[32]);
            var revoker = Session(store);
            var fresh = await revoker.UserAsync(actor.UserId, Ct);
            fresh!.Status = UserStatuses.Suspended;
            await revoker.SaveChangesAsync(Ct);
            return Result.FromValue(true);
        }, Ct);

        Assert.Equal(CurrentUserAuthorizationFailure.Forbidden, Assert.IsType<CurrentUserAuthorizationException>(result.Error).Failure);
        Assert.Equal(AppRoles.Admin, (await Session(store).UserAsync(target.UserId, Ct))!.Role);
        Assert.Empty(await db.QueryAsync((UserAuditLog audit) => audit.IsOperationReceipt, Ct));
    }

    /// <summary>閲覧監査の追記が並行する管理操作の業務トランザクションを失敗させない。</summary>
    [Fact]
    public async Task StandaloneReadAuditDoesNotInvalidateBusinessTransaction()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var admin = await SeedAsync(Session(store), "audit-admin", AppRoles.Admin);
        var db = Session(store);
        await using var transaction = await db.BeginAsync(Ct);
        var adminRow = await db.UserAsync(admin.UserId, Ct);
        adminRow!.CanInvite = true;

        var reader = Session(store);
        reader.Add(new UserAuditLog
        {
            ActorUserId = admin.UserId, ActorIdKind = UserAuditIdKinds.InternalUserId,
            Action = UserAuditActions.List, Result = UserAuditResults.Success
        });
        await reader.SaveChangesAsync(Ct);

        await transaction.CommitAsync(Ct);
        var observer = Session(store);
        Assert.True((await observer.UserAsync(admin.UserId, Ct))!.CanInvite);
        Assert.Single(await observer.QueryAsync((UserAuditLog audit) => audit.Action == UserAuditActions.List, Ct));
    }

    /// <summary>トークン逆引きと同一招待の受諾が競合しても、敗者のユーザーと同期予定を残さない。</summary>
    [Fact]
    public async Task InvitationActivationCommitsAllRelatedItemsAtOnce()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var inviter = await SeedAsync(Session(store), "inviter", AppRoles.Admin);
        var db = Session(store);
        var invitations = new CosmosInvitationRepository(db);
        var invite = new UserInvitation
        {
            Email = "invitee@example.test", TokenHash = new byte[32], ExpiresAt = DateTime.UtcNow.AddHours(1),
            CreatedBy = inviter.UserId
        };
        invitations.Add(invite);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(invite.Id, (await invitations.GetByTokenHashAsync(invite.TokenHash, Ct))?.Id);

        var first = Session(store);
        var second = Session(store);
        await using var a = await first.BeginAsync(Ct);
        await using var b = await second.BeginAsync(Ct);
        var accepted = await Activate(first, invite.Id, "winner");
        var competing = await Activate(second, invite.Id, "other");
        Assert.True(accepted.IsSuccessful, accepted.Error?.Message);
        Assert.True(competing.IsSuccessful, competing.Error?.Message);
        await a.CommitAsync(Ct);
        await Assert.ThrowsAnyAsync<DbUpdateConcurrencyException>(() => b.CommitAsync(Ct));

        var verify = Session(store);
        Assert.NotNull(await verify.UserAsync(accepted.Value.UserId, Ct));
        Assert.NotNull(await verify.ClaimsAsync(accepted.Value.UserId, Ct));
        Assert.NotNull(await CosmosIdentityRepository.FindByUidAsync(verify, Issuer, "winner", Ct, active: true));
        Assert.Null(await verify.UserAsync(competing.Value.UserId, Ct));
        Assert.Null(await verify.ClaimsAsync(competing.Value.UserId, Ct));
        Assert.Null(await CosmosIdentityRepository.FindByUidAsync(verify, Issuer, "other", Ct, active: true));

        async Task<Result<InvitationActivationService.Activation>> Activate(UserDataSession session, Guid id, string uid)
        {
            var row = await new CosmosInvitationRepository(session).GetAsync(id, Ct);
            return await new InvitationActivationService(session, new UserRepository(session))
                .StageAsync(row!, Issuer, uid, uid, "ProviderEmail", DateTime.UtcNow, Ct);
        }
    }

    /// <summary>正規化メール、失効済み UID と有効な紐付けの一意性を維持する。</summary>
    [Fact]
    public async Task UniqueReservationsRejectConflictsAndRetainRevokedUid()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var original = await SeedAsync(Session(store), "Unique", AppRoles.User);
        var reader = Session(store);
        Assert.Equal(original.UserId,
            (await new UserRepository(reader).GetByNormalizedEmailAsync(" unique@EXAMPLE.test "))?.UserId);
        Assert.Null(await CosmosIdentityRepository.FindByUidAsync(reader, Issuer, "unique", Ct, active: true));

        var conflict = Session(store);
        conflict.Add(new User { Email = "unique@example.test", UserName = "duplicate" });
        await Assert.ThrowsAsync<UniqueReservationConflictException>(() => conflict.SaveChangesAsync(Ct));
        conflict.Clear();
        conflict.Add(new UserIdentity { UserId = original.UserId, Issuer = Issuer, ExternalUserId = "another" });
        await Assert.ThrowsAsync<UniqueReservationConflictException>(() => conflict.SaveChangesAsync(Ct));

        var binding = await CosmosIdentityRepository.FindForUserAsync(reader, original.UserId, Ct, track: true);
        binding!.RevokedAt = DateTime.UtcNow;
        reader.Add(new UserIdentity { UserId = original.UserId, Issuer = Issuer, ExternalUserId = "another" });
        await reader.SaveChangesAsync(Ct);
        Assert.Equal("another", (await CosmosIdentityRepository.FindForUserAsync(Session(store), original.UserId, Ct))?.ExternalUserId);
        Assert.Null(await CosmosIdentityRepository.FindByUidAsync(Session(store), Issuer, "Unique", Ct, active: true));
        Assert.NotNull(await CosmosIdentityRepository.FindByUidAsync(Session(store), Issuer, "Unique", Ct, active: false));
    }

    /// <summary>結果不明の Firebase 書き込みを別ワーカーが追い越さない。</summary>
    [Fact]
    public async Task UnknownFirebaseWriteKeepsTheLeaseAndPendingGeneration()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var db = Session(store);
        var user = await SeedAsync(db, "sync", AppRoles.User);
        var state = await db.ClaimsAsync(user.UserId, Ct);
        state!.DesiredVersion = 3;
        state.Status = ClaimsSyncStatuses.Pending;
        state.PendingActions = ClaimsSyncActions.Claims;
        await db.SaveChangesAsync(Ct);
        var firebase = Firebase("sync");
        firebase.Setup(admin => admin.GetUserAsync("sync", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromValue(new FirebaseUserSnapshot { Uid = "sync", CustomClaims = new Dictionary<string, object>() }));
        firebase.Setup(admin => admin.SetCustomClaimsAsync("sync", It.IsAny<IReadOnlyDictionary<string, object>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromException<bool>(new FirebaseAdminOperationException(FirebaseAdminFailure.Unavailable)));
        var job = new ClaimsSyncService(new CosmosClaimsSyncPersistence(store, Clock), firebase.Object, Issuer,
            Clock, NullLogger<ClaimsSyncService>.Instance);

        var due = await new ClaimsSyncStateRepository(Session(store)).GetDueAsync(DateTime.UtcNow, ct: Ct);
        Assert.Equal(user.UserId, Assert.Single(due).UserId);
        var run = await job.SyncAsync(user.UserId, ct: Ct);
        Assert.True(run.IsSuccessful, run.Error?.Message);
        Assert.Equal(ClaimsSyncOutcome.Unknown, run.Value);
        var second = await job.SyncAsync(user.UserId, force: true, ct: Ct);
        Assert.Equal(ClaimsSyncOutcome.Busy, second.Value);
        var persisted = await Session(store).ClaimsAsync(user.UserId, Ct);
        Assert.Equal(3, persisted!.DesiredVersion);
        Assert.Equal(2, persisted.SyncedVersion);
        Assert.Equal(ClaimsSyncStatuses.Unknown, persisted.Status);

        // 模擬 Firebase の要求は終了済み。保守手順と同じ版条件で排他を解除する。
        var repair = Session(store);
        var newer = await repair.ClaimsAsync(user.UserId, Ct);
        newer!.DesiredVersion = 4;
        await repair.SaveChangesAsync(Ct);
        var leaseId = $"claims-lock:{UserDataKeys.Hash(Issuer, "sync")}";
        var lease = await store.ReadAsync<object>(leaseId, Ct);
        using var released = await store.ExecuteAsync(store.CreateBatch().DeleteItem(leaseId,
            new Microsoft.Azure.Cosmos.TransactionalBatchItemRequestOptions { IfMatchEtag = lease.ETag }), Ct);
        Assert.True(released.IsSuccessStatusCode);
        firebase.Setup(admin => admin.GetUserAsync("sync", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromValue(new FirebaseUserSnapshot
            {
                Uid = "sync", CustomClaims = new Dictionary<string, object>
                {
                    ["app_user_id"] = user.UserId.ToString("D"), ["role"] = AppRoles.User, ["claims_version"] = 4L
                }
            }));
        Assert.Equal(ClaimsSyncOutcome.Synced, (await job.SyncAsync(user.UserId, force: true, ct: Ct)).Value);
        Assert.Equal(4, (await Session(store).ClaimsAsync(user.UserId, Ct))!.SyncedVersion);
    }

    /// <summary>初版免除、再実行、次版への同意と別のセッションからの再送を検証する。</summary>
    [Fact]
    public async Task DocumentExemptionAndActionReadBackPreserveHistory()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var db = Session(store);
        var user = await SeedAsync(db, "reader", AppRoles.User);
        var boundary = DateTime.UtcNow.AddMinutes(1);
        foreach (var kind in new[] { "Terms", "Privacy" })
            await RegisterDocumentCommand.InsertAsync(db, Version(kind, 1, boundary), Ct);

        var first = await CosmosDocumentExemptions.ApplyAsync(db, 1, Ct);
        Assert.True(first.Applied);
        Assert.False((await CosmosDocumentExemptions.ApplyAsync(Session(store), 1, Ct)).Applied);
        var future = new FixedClock(new DateTimeOffset(boundary.AddSeconds(10)));
        var read = new CosmosUserDataSession(store, future);
        var identities = new CosmosIdentityRepository(read);
        var documents = new DocumentStatusService(read, identities);
        var status = await documents.GetForUserAsync(Issuer, "reader", Ct);
        Assert.True(status.IsSuccessful, status.Error?.Message);
        Assert.Empty(status.Value!.RequiredActions);

        await RegisterDocumentCommand.InsertAsync(read, Version("Terms", 2, boundary.AddSeconds(5)), Ct);
        var recorded = await new DocumentActionService(read, documents, identities).RecordForUserAsync(Issuer, "reader",
            boundary, [new DocumentActionSubmissionDto("Terms", 2, "Agree", true)], Ct);
        Assert.True(recorded.IsSuccessful, recorded.Error?.Message);
        var other = new CosmosUserDataSession(store, future);
        var identities2 = new CosmosIdentityRepository(other);
        var docs2 = new DocumentStatusService(other, identities2);
        var replay = await new DocumentActionService(other, docs2, identities2).RecordForUserAsync(Issuer, "reader",
            boundary, [new DocumentActionSubmissionDto("Terms", 2, "Agree", true)], Ct);
        Assert.True(replay.IsSuccessful, replay.Error?.Message);
        Assert.Equal(recorded.Value.Actions.Single().ActedAt, replay.Value.Actions.Single().ActedAt);
        Assert.Single(await other.QueryAsync((DocumentAction a) => a.UserId == user.UserId, Ct));
    }

    /// <summary>新しい参照先が確定した後に旧 Blob を削除し、削除の失敗時も画像更新は成功とする。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThumbnailReclaimsPreviousBlobAfterCommit(bool cleanupFails)
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var db = Session(store);
        var user = await SeedAsync(db, "thumbnail", AppRoles.User);
        var previous = cleanupFails ? $"thumbnails/{user.UserId:D}/{Guid.NewGuid():N}" : $"thumbnails/{user.UserId:D}";
        user.ThumbnailUrl = previous;
        await db.SaveChangesAsync(Ct);

        string? uploaded = null;
        string? observedDuringDelete = null;
        var storage = new Mock<IThumbnailStorageService>(MockBehavior.Strict);
        storage.Setup(s => s.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), "image/png", It.IsAny<CancellationToken>()))
            .Callback<string, Stream, string, CancellationToken>((name, _, _, _) => uploaded = name)
            .Returns(Task.CompletedTask);
        storage.Setup(s => s.DeleteAsync(previous, It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken ct) =>
            {
                observedDuringDelete = (await Session(store).UserAsync(user.UserId, ct))!.ThumbnailUrl;
                if (cleanupFails)
                    throw new IOException("旧画像の削除に失敗しました。");
            });

        using var image = new MemoryStream();
        var service = ProfileService(Session(store), storage.Object);
        var result = await service.UploadFirebaseThumbnailAsync((ClaimsIdentity)Principal(user, "thumbnail").Identity!,
            image, "image/png", Ct);

        Assert.True(result.IsSuccessful, result.Error?.Message);
        Assert.NotNull(uploaded);
        Assert.NotEqual(previous, uploaded);
        Assert.Equal(uploaded, observedDuringDelete);
        storage.Verify(s => s.DeleteAsync(previous, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>画像の保存後に業務更新が競合した場合は、どちらの Blob も削除しない。</summary>
    [Fact]
    public async Task ThumbnailPreservesBothBlobsIfCommitFails()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var db = Session(store);
        var user = await SeedAsync(db, "thumbnail-conflict", AppRoles.User);
        var previous = $"thumbnails/{user.UserId:D}/{Guid.NewGuid():N}";
        user.ThumbnailUrl = previous;
        await db.SaveChangesAsync(Ct);

        var storage = new Mock<IThumbnailStorageService>(MockBehavior.Strict);
        storage.Setup(s => s.UploadAsync(It.IsAny<string>(), It.IsAny<Stream>(), "image/png", It.IsAny<CancellationToken>()))
            .Returns(async (string _, Stream _, string _, CancellationToken ct) =>
            {
                var concurrent = Session(store);
                var current = await concurrent.UserAsync(user.UserId, ct);
                current!.UserName = "変更済み";
                await concurrent.SaveChangesAsync(ct);
            });

        using var image = new MemoryStream();
        var service = ProfileService(Session(store), storage.Object);
        var result = await service.UploadFirebaseThumbnailAsync((ClaimsIdentity)Principal(user, "thumbnail-conflict").Identity!,
            image, "image/png", Ct);

        Assert.IsAssignableFrom<DbUpdateConcurrencyException>(result.Error);
        Assert.Equal(previous, (await Session(store).UserAsync(user.UserId, Ct))!.ThumbnailUrl);
        storage.Verify(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static UserService ProfileService(UserDataSession db, IThumbnailStorageService storage)
    {
        var documents = new DocumentStatusService(db, new CosmosIdentityRepository(db));
        var authorization = new LocalDocumentAuthorization(documents, new HttpContextAccessor(), new ConfigurationBuilder().Build());
        return new(NullLogger<UserService>.Instance, new UserRepository(db), new UserMapper(), storage, db, authorization);
    }

    /// <summary>片方向、相互登録、停止、解除とコード再発行の公開条件を確認する。</summary>
    [Fact]
    public async Task FriendLookupRequiresBothDirectionsAndBothActiveUsers()
    {
        var (_, store) = await fixture.CreateStoreAsync(Ct);
        var one = await SeedAsync(Session(store), "one", AppRoles.User);
        var two = await SeedAsync(Session(store), "two", AppRoles.User);
        var db = Session(store);
        var friends = new FriendService(db, new UserManagementUnitOfWork(db));
        var firstCode = (await friends.GetCodeAsync(one.UserId, false, Ct)).Value;
        var secondCode = (await friends.GetCodeAsync(two.UserId, false, Ct)).Value;
        Assert.False((await friends.RegisterAsync(one.UserId, secondCode, Ct)).Value);
        Assert.Empty((await friends.ListAsync(one.UserId, Ct)).Value);
        Assert.True((await friends.RegisterAsync(two.UserId, firstCode, Ct)).Value);
        Assert.Equal(two.UserId, Assert.Single((await friends.ListAsync(one.UserId, Ct)).Value).UserId);

        var other = Session(store);
        var stopped = await other.UserAsync(two.UserId, Ct);
        stopped!.Status = UserStatuses.Suspended;
        await other.SaveChangesAsync(Ct);
        Assert.Empty((await friends.ListAsync(one.UserId, Ct)).Value);

        stopped.Status = UserStatuses.Active;
        await other.SaveChangesAsync(Ct);
        Assert.True((await friends.RemoveAsync(one.UserId, two.UserId, Ct)).Value);
        Assert.Empty((await friends.ListAsync(two.UserId, Ct)).Value);
        Assert.NotEqual(firstCode, (await friends.GetCodeAsync(one.UserId, true, Ct)).Value);
        Assert.False((await friends.RegisterAsync(two.UserId, firstCode, Ct)).IsSuccessful);
    }

    private static CosmosUserDataSession Session(CosmosStateStore store) => new(store, Clock);

    private async Task<User> SeedAsync(UserDataSession db, string uid, string role)
    {
        var user = new User { UserId = Guid.NewGuid(), UserName = uid, Email = uid + "@example.test", Role = role };
        db.Add(user);
        db.Add(new UserIdentity { UserId = user.UserId, Issuer = Issuer, ExternalUserId = uid });
        db.Add(new ClaimsSyncState
        {
            UserId = user.UserId, DesiredVersion = 2, SyncedVersion = 2, Status = ClaimsSyncStatuses.Synced,
            PendingActions = ClaimsSyncActions.None
        });
        await db.SaveChangesAsync(Ct);
        return user;
    }

    private static ClaimsPrincipal Principal(User user, string uid) => new(new ClaimsIdentity(
    [
        new("sub", uid), new("iss", Issuer), new("role", user.Role), new("app_user_id", user.UserId.ToString("D")),
        new("claims_version", "2"), new("auth_time", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString())
    ], "FirebaseHuman"));

    private static CurrentUserResolver Resolver(UserDataSession db, IFirebaseUserAdmin firebase) =>
        new(new CurrentUserCosmosStateReader(db, NullLogger<CurrentUserCosmosStateReader>.Instance), firebase);

    private static Mock<IFirebaseUserAdmin> Firebase(string uid)
    {
        var firebase = new Mock<IFirebaseUserAdmin>(MockBehavior.Strict);
        firebase.Setup(admin => admin.VerifyIdTokenAsync("token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromValue(new FirebaseVerifiedIdentity { Uid = uid, AuthenticatedAt = DateTimeOffset.UtcNow }));
        return firebase;
    }

    private static DocumentVersion Version(string kind, int revision, DateTime effective) =>
        new() { Kind = kind, Version = revision, PublishedAt = effective.AddMinutes(-1), EffectiveAt = effective,
            Changes = "Fixture", Body = "Fixture", RequiresAction = true };

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }
}
