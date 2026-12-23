using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    /// <summary>発行から本人確認・承認・トークン更新まで、DB 確定前に権限を付けず単回で有効化する。</summary>
    [SqlServerFact]
    public async Task InvitationApprovalGrantsClaimsOnlyAfterCommit()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        using var logs = new InvitationLogCapture();
        await using var host = new ApiHost(db.Database.GetConnectionString())
        {
            CapturedLogs = logs,
            BeforeClaimsWrite = async uid =>
            {
                // 別接続から承認・紐付け・同期予定・監査の確定を確認する。
                await using var committed = database.Open();
                var binding = await committed.UserIdentities.SingleAsync(row => row.ExternalUserId == uid, Ct);
                Assert.Equal(UserStatuses.Active, await committed.Users.Where(row => row.UserId == binding.UserId)
                    .Select(row => row.Status).SingleAsync(Ct));
                Assert.NotNull(await committed.UserInvitations.Select(row => row.AcceptedAt).SingleAsync(Ct));
                Assert.Equal(1L, await committed.ClaimsSyncStates.Where(row => row.UserId == binding.UserId)
                    .Select(row => row.DesiredVersion).SingleAsync(Ct));
                Assert.True(await committed.UserAuditLogs.AnyAsync(row => row.TargetUserId == binding.UserId &&
                    row.Action == UserAuditActions.InvitationApprove && row.IsOperationReceipt, Ct));
            }
        };
        var admin = await host.SeedAsync(db, "fixture-admin");
        const string uid = "fixture-applicant";
        var candidate = host.SignInWithoutAppClaims(uid);
        using var client = CreateClient(host);
        var (id, token, challenge) = await SeedPendingInvitationAsync(db, client, admin.Token, uid, uid + "@example.test");

        using var before = await SendAsync(client, HttpMethod.Get, ReaderPath, candidate);
        Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);
        Assert.False(host.Claims.ContainsKey(uid));
        Assert.Single(await db.Users.ToListAsync(Ct));

        using var list = await SendAsync(client, HttpMethod.Get, InvitationsPath + "?status=PendingApproval", admin.Token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var entry = Assert.Single((await list.Content.ReadFromJsonAsync<AdminInvitationListDto>(Ct))!.Items);
        Assert.Equal(id, entry.InvitationId);
        Assert.Equal(uid, entry.CandidateUid);
        Assert.Equal("google.com", entry.CandidateProvider);
        Assert.True(entry.CandidateEmailMatches);
        Assert.Equal((await LoadInvitationAsync(db, id)).VerificationExpiresAt, entry.VerificationExpiresAt);
        Assert.Null(entry.MailboxVerifiedUntil);
        var listJson = await list.Content.ReadAsStringAsync(Ct);
        Assert.False(listJson.Contains(challenge, StringComparison.Ordinal));
        Assert.DoesNotContain("hash", listJson, StringComparison.OrdinalIgnoreCase);
        var input = KnownContact(uid, challenge);
        using var nonAdmin = await ApproveAsync(client, candidate, id, entry.ETag, input);
        await ExpectProblemAsync(nonAdmin, HttpStatusCode.Forbidden, "admin_required");

        using var response = await ApproveAsync(client, admin.Token, id, entry.ETag, input);
        var approved = await ReadApprovalAsync(response, HttpStatusCode.OK);
        Assert.Equal(UserStatuses.Active, approved.Status);
        Assert.Equal(ClaimsSyncStatuses.Synced, approved.Sync.Status);
        Assert.Equal(1L, approved.Sync.SyncedVersion);
        Assert.Equal(AppRoles.Admin, host.Claims[uid]["role"]);
        Assert.Equal(approved.UserId.ToString("D"), host.Claims[uid]["app_user_id"]);
        Assert.Equal(1L, host.Claims[uid]["claims_version"]);
        Assert.Equal(UserStatuses.Active, (await GetRegistrationAsync(client, candidate)).Status);

        using var oldToken = await SendAsync(client, HttpMethod.Get, ReaderPath, candidate);
        Assert.Equal(HttpStatusCode.Forbidden, oldToken.StatusCode);
        var refreshed = host.SignToken(new Actor(approved.UserId, uid, "", ""), (string)host.Claims[uid]["role"],
            (long)host.Claims[uid]["claims_version"]);
        using var reader = await SendAsync(client, HttpMethod.Get, ReaderPath, refreshed);
        Assert.Equal(HttpStatusCode.OK, reader.StatusCode);

        var stored = await LoadInvitationAsync(db, id);
        Assert.Equal(admin.Id, stored.ApprovedBy);
        Assert.Equal(stored.ApprovedAt, stored.AcceptedAt);
        Assert.Null(stored.VerificationChallengeHash);
        Assert.Null(stored.MailboxChallengeHash);
        var audit = await db.UserAuditLogs.SingleAsync(row => row.Action == UserAuditActions.InvitationApprove, Ct);
        Assert.Equal("AdminIdentityConfirmed", audit.VerificationMethod);
        Assert.Contains("KnownPhone", audit.Detail);
        Assert.False(audit.Detail!.Contains(challenge) || audit.Detail.Contains(token));
        var leakedSecret = logs.Messages.Any(message => message.Contains(challenge) || message.Contains(token));
        Assert.False(leakedSecret);

        using var replay = await ApproveAsync(client, admin.Token, id, entry.ETag, input);
        Assert.Equal(approved, await ReadApprovalAsync(replay, HttpStatusCode.OK));
        using var changed = await ApproveAsync(client, admin.Token, id, entry.ETag, input with { VerificationBasis = "InPerson" });
        await ExpectProblemAsync(changed, HttpStatusCode.Conflict, "idempotency_key_reused");
        using var consumed = await ApproveAsync(client, admin.Token, id, InvitationETag(stored), input, "second");
        await ExpectProblemAsync(consumed, HttpStatusCode.Conflict, "invitation_already_accepted");
        Assert.Single(host.Writes);
    }

    /// <summary>UID やチャレンジが異なる場合、古い版、期限切れ、取消済みを拒否する。</summary>
    [SqlServerFact]
    public async Task InvitationApprovalRejectsWrongUidCodeVersionExpiryAndRevocation()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock };
        var admin = await host.SeedAsync(db, "fixture-admin");
        const string uid = "fixture-applicant";
        using var client = CreateClient(host);
        var (id, _, challenge) = await SeedPendingInvitationAsync(db, client, admin.Token, uid,
            uid + "@example.test");
        var version = InvitationETag(await LoadInvitationAsync(db, id));
        var input = KnownContact(uid, challenge);
        using var wrongUid = await ApproveAsync(client, admin.Token, id, version, input with { CandidateUid = "fixture-other" });
        await ExpectProblemAsync(wrongUid, HttpStatusCode.Forbidden, "invitation_candidate_mismatch");
        var otherCode = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        using var wrongCode = await ApproveAsync(client, admin.Token, id, version, input with { Code = otherCode });
        await ExpectProblemAsync(wrongCode, HttpStatusCode.Forbidden, "invitation_challenge_incorrect");
        using var injectedTarget = await SendAsync(client, HttpMethod.Post, ApprovalPath(id), admin.Token,
            key: "injected", etag: version, body: new
            {
                input.CandidateUid, input.VerificationMethod, input.VerificationBasis, input.Code, TargetUserId = admin.Id
            });
        await ExpectProblemAsync(injectedTarget, HttpStatusCode.BadRequest, "invalid_input");

        clock.Now += TimeSpan.FromMinutes(30);
        var adminToken = host.SignToken(admin, AppRoles.Admin, version: 2);
        using var expiredCode = await ApproveAsync(client, adminToken, id, version, input);
        await ExpectProblemAsync(expiredCode, HttpStatusCode.Gone, "invitation_challenge_expired");

        using var revoked = await SendAsync(client, HttpMethod.Delete, $"{InvitationsPath}/{id}", adminToken,
            key: "revoke", etag: version);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        using var stale = await ApproveAsync(client, adminToken, id, version, input);
        await ExpectProblemAsync(stale, HttpStatusCode.PreconditionFailed, "etag_mismatch");
        using var afterRevoke = await ApproveAsync(client, adminToken, id, InvitationETag(await LoadInvitationAsync(db, id)), input);
        await ExpectProblemAsync(afterRevoke, HttpStatusCode.Gone, "invitation_unavailable");

        var (expiredId, _, expiringChallenge) = await SeedPendingInvitationAsync(db, client, adminToken, uid,
            uid + "@example.test");
        clock.Now += TimeSpan.FromHours(72);
        using var expired = await ApproveAsync(client, host.SignToken(admin, AppRoles.Admin, version: 2), expiredId,
            InvitationETag(await LoadInvitationAsync(db, expiredId)), KnownContact(uid, expiringChallenge));
        await ExpectProblemAsync(expired, HttpStatusCode.Gone, "invitation_unavailable");
        Assert.Single(await db.UserIdentities.ToListAsync(Ct));
        Assert.Empty(host.Writes);
    }

    /// <summary>移行元を保全し、同期の再試行後も本人の初回判定に未対応の文書を返す。</summary>
    [SqlServerFact]
    public async Task InvitationApprovalPreservesLegacyIdentityAndRetriesFirebaseFailure()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock, FailClaimsWrite = true };
        var admin = await host.SeedAsync(db, "fixture-admin");
        var legacy = await host.SeedAsync(db, "fixture-legacy", AppRoles.User, bound: false);
        await SeedInvitationDocumentsAsync(db);
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = legacy.Id, Kind = "Terms" });
        await db.SaveChangesAsync(Ct);
        var oid = Guid.NewGuid();
        await db.Users.Where(user => user.UserId == legacy.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(user => user.EntraObjectId, oid)
                .SetProperty(user => user.Status, UserStatuses.Pending)
                .SetProperty(user => user.ThumbnailUrl, "/fixture-thumbnail"), Ct);
        const string uid = "fixture-migrating";
        var candidate = host.SignInWithoutAppClaims(uid);
        using var client = CreateClient(host);
        var (id, _, challenge) = await SeedPendingInvitationAsync(db, client, admin.Token, uid, "fixture-legacy@example.test", legacy.Id);
        var version = InvitationETag(await LoadInvitationAsync(db, id));
        var input = KnownContact(uid, challenge);
        using var mismatch = await ApproveAsync(client, admin.Token, id, version, input);
        await ExpectProblemAsync(mismatch, HttpStatusCode.Conflict, "invitation_email_mismatch_confirmation_required");
        input = input with { ConfirmEmailMismatch = true };

        using var failed = await ApproveAsync(client, admin.Token, id, version, input);
        var preparing = await ReadApprovalAsync(failed, HttpStatusCode.Accepted);
        Assert.Equal(legacy.Id, preparing.UserId);
        Assert.Equal(UserStatuses.PendingActivation, preparing.Status);
        Assert.Equal("Claims_PermissionDenied", preparing.Sync.LastError);
        Assert.Equal(UserStatuses.PendingActivation, (await GetRegistrationAsync(client, candidate)).Status);
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));
        Assert.False(host.Claims.ContainsKey(uid));
        Assert.Single(host.Writes);
        using var deferred = await ApproveAsync(client, admin.Token, id, version, input);
        Assert.Equal(preparing, await ReadApprovalAsync(deferred, HttpStatusCode.Accepted));
        Assert.Single(host.Writes);

        host.FailClaimsWrite = false;
        clock.Now += TimeSpan.FromMinutes(2);
        using var retried = await ApproveAsync(client, host.SignToken(admin, AppRoles.Admin, version: 2), id, version, input);
        var synced = await ReadApprovalAsync(retried, HttpStatusCode.OK);
        Assert.Equal(legacy.Id, synced.UserId);
        Assert.Equal(1L, synced.Sync.SyncedVersion);
        Assert.Equal(2, host.Writes.Count);
        var user = await db.Users.AsNoTracking().SingleAsync(row => row.UserId == legacy.Id, Ct);
        Assert.Equal(oid, user.EntraObjectId);
        Assert.Equal("fixture-legacy", user.UserName);
        Assert.Equal("fixture-legacy@example.test", user.Email);
        Assert.Equal("/fixture-thumbnail", user.ThumbnailUrl);
        Assert.Equal(legacy.Id, await db.UserIdentities.Where(row => row.ExternalUserId == uid)
            .Select(row => row.UserId).SingleAsync(Ct));
        Assert.Equal(2, await db.Users.CountAsync(Ct));
        var audit = await db.UserAuditLogs.SingleAsync(row => row.Action == UserAuditActions.InvitationApprove, Ct);
        Assert.Contains("\"ConfirmEmailMismatch\":true", audit.Detail);

        using var documents = await SendAsync(client, HttpMethod.Get, "/api/v1/users/me/documents",
            host.SignInWithoutAppClaims(uid));
        Assert.Equal(HttpStatusCode.OK, documents.StatusCode);
        var status = Assert.IsType<UserDocumentStatusDto>(await documents.Content.ReadFromJsonAsync<UserDocumentStatusDto>(Ct));
        Assert.Equal(new RequiredDocumentActionDto("Privacy", 1, "Acknowledge"), Assert.Single(status.RequiredActions));
        Assert.All(status.Documents, document => Assert.Null(document.LastAction));
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));

        using var confirmed = await SendAsync(client, HttpMethod.Post, "/api/v1/users/me/document-actions",
            host.SignInWithoutAppClaims(uid), body: new { actions = new[] { InitialInvitationActions[1] } });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        await AssertDocumentReadbackAfterSignInAsync(host, client, db, uid, legacy.Id, "fixture-legacy", historyCount: 1);
    }

    /// <summary>申請後に同じ UID が失効済みを含む別の紐付けに登録された場合も、承認を拒否する。</summary>
    [SqlServerFact]
    public async Task InvitationApprovalRejectsDuplicateIdentity()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        var existing = await host.SeedAsync(db, "fixture-existing", AppRoles.User, bound: false);
        const string uid = "fixture-applicant";
        using var client = CreateClient(host);
        var (id, _, challenge) = await SeedPendingInvitationAsync(db, client, admin.Token, uid,
            uid + "@example.test");
        db.UserIdentities.Add(new UserIdentity
        {
            UserId = existing.Id, Issuer = Issuer, ExternalUserId = uid, RevokedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(Ct);

        using var rejected = await ApproveAsync(client, admin.Token, id, InvitationETag(await LoadInvitationAsync(db, id)),
            KnownContact(uid, challenge));
        await ExpectProblemAsync(rejected, HttpStatusCode.Conflict, "invitation_identity_bound");
        Assert.Null((await LoadInvitationAsync(db, id)).AcceptedAt);
        Assert.Equal(2, await db.Users.CountAsync(Ct));
        Assert.Empty(host.Writes);
    }

    /// <summary>監査保存失敗なら新規ユーザーも戻し、並行承認では一つの操作だけを確定する。</summary>
    [SqlServerFact]
    public async Task InvitationApprovalIsAtomicAndConcurrentApprovalsCommitOnce()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        const string uid = "fixture-applicant";
        using var client = CreateClient(host);
        var (id, _, challenge) = await SeedPendingInvitationAsync(db, client, admin.Token, uid,
            uid + "@example.test");
        var version = InvitationETag(await LoadInvitationAsync(db, id));
        var input = KnownContact(uid, challenge);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE UserAuditLogs ADD CONSTRAINT CK_Fixture_ApprovalAuditFailure
            CHECK (Action <> N'InvitationApprove');
            """, Ct);
        using var rolledBack = await ApproveAsync(client, admin.Token, id, version, input);
        await ExpectProblemAsync(rolledBack, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        Assert.Null((await LoadInvitationAsync(db, id)).AcceptedAt);
        Assert.Single(await db.Users.ToListAsync(Ct));
        Assert.Single(await db.UserIdentities.ToListAsync(Ct));
        Assert.Single(await db.ClaimsSyncStates.ToListAsync(Ct));
        Assert.Empty(host.Writes);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE UserAuditLogs DROP CONSTRAINT CK_Fixture_ApprovalAuditFailure;", Ct);

        host.SynchronizeTwoAuthorizations();
        var first = ApproveAsync(client, admin.Token, id, version, input);
        var second = ApproveAsync(client, admin.Token, id, version, input, "parallel");
        using var a = await first;
        using var b = await second;
        Assert.Contains(HttpStatusCode.OK, new[] { a.StatusCode, b.StatusCode });
        await ExpectProblemAsync(a.StatusCode == HttpStatusCode.OK ? b : a,
            HttpStatusCode.PreconditionFailed, "etag_mismatch");
        Assert.Single(host.Writes);
        Assert.Equal(2, await db.Users.CountAsync(Ct));
        Assert.Equal(2, await db.UserIdentities.CountAsync(Ct));
        Assert.Equal(2, await db.ClaimsSyncStates.CountAsync(Ct));
        Assert.Equal(1, await db.UserAuditLogs.CountAsync(row => row.Action == UserAuditActions.InvitationApprove, Ct));
    }

    /// <summary>メール一致だけでは承認できず、本人が手動確認コードを消費した後も管理者の承認を必要とする。</summary>
    [SqlServerFact]
    public async Task InvitationApprovalRequiresVerifiedMailboxAndAdminAction()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        const string uid = "fixture-applicant";
        var candidate = host.SignInWithoutAppClaims(uid);
        using var client = CreateClient(host);
        var (id, _, _) = await SeedPendingInvitationAsync(db, client, admin.Token, uid, uid + "@example.test");
        var row = await LoadInvitationAsync(db, id);
        var input = new AdminInvitationApproveDto(uid, null, "MailboxChallengeConfirmed", "InvitationMailbox");
        using var noProof = await ApproveAsync(client, admin.Token, id, InvitationETag(row), input);
        await ExpectProblemAsync(noProof, HttpStatusCode.Conflict, "invitation_mailbox_not_verified");
        var mailbox = await IssueMailboxAsync(client, admin.Token, row, "mailbox");
        using var verified = await VerifyAsync(client, id, candidate, mailbox!, "verify");
        Assert.True((await ReadRegistrationAsync(verified, HttpStatusCode.OK)).MailboxVerified);
        Assert.Empty(host.Writes);

        using var list = await SendAsync(client, HttpMethod.Get, InvitationsPath + "?status=PendingApproval", admin.Token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var entry = Assert.Single((await list.Content.ReadFromJsonAsync<AdminInvitationListDto>(Ct))!.Items);
        var stored = await LoadInvitationAsync(db, id);
        Assert.NotNull(entry.MailboxVerifiedUntil);
        Assert.Equal(stored.MailboxExpiresAt, entry.MailboxVerifiedUntil);
        Assert.False((await list.Content.ReadAsStringAsync(Ct)).Contains(mailbox!, StringComparison.Ordinal));
        using var approved = await ApproveAsync(client, admin.Token, id, entry.ETag, input);
        await ReadApprovalAsync(approved, HttpStatusCode.OK);
        var audit = await db.UserAuditLogs.SingleAsync(row => row.Action == UserAuditActions.InvitationApprove, Ct);
        Assert.Equal("MailboxChallengeConfirmed", audit.VerificationMethod);
        Assert.Contains("InvitationMailbox", audit.Detail);
    }

    /// <summary>独立した有効化設定を無効にすると承認の経路を公開しない。</summary>
    [Fact]
    public async Task InvitationApprovalRouteIsAbsentWhenDisabled()
    {
        await using var host = new ApiHost("Server=localhost;Database=unused;Integrated Security=True")
        {
            InvitationApprovalEnabled = false
        };
        using var client = CreateClient(host);
        using var response = await SendAsync(client, HttpMethod.Post, ApprovalPath(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string ApprovalPath(Guid id) => $"{InvitationsPath}/{id}/approve";

    private static AdminInvitationApproveDto KnownContact(string uid, string? code) =>
        new(uid, code, "AdminIdentityConfirmed", "KnownPhone");

    private static Task<HttpResponseMessage> ApproveAsync(HttpClient client, string admin, Guid id, string etag,
        AdminInvitationApproveDto input, string key = "approve") =>
        SendAsync(client, HttpMethod.Post, ApprovalPath(id), admin, key: key, etag: etag, body: input);

    private static async Task<AdminInvitationApprovalDto> ReadApprovalAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<AdminInvitationApprovalDto>(Ct))!;
    }
}
