using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Interfaces;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    private const string InvitationsPath = "/api/v1/admin/invitations";

    /// <summary>初回だけ URL を発行し、HTTP で取消・再発行した後も移行対象と旧データを保持する。</summary>
    [SqlServerFact]
    public async Task InvitationsIssueRevokeAndReissueWithoutPersistingSecrets()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        using var logs = new InvitationLogCapture();
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock, CapturedLogs = logs };
        var admin = await host.SeedAsync(db, "invitation-admin");
        var target = await host.SeedAsync(db, "migration-target", AppRoles.Writer, bound: false);
        var legacy = await db.Users.SingleAsync(user => user.UserId == target.Id, Ct);
        var legacyOid = Guid.NewGuid();
        legacy.EntraObjectId = legacyOid;
        await db.SaveChangesAsync(Ct);
        using var client = CreateClient(host);

        var input = new { email = " Fixture+invite@BÜCHER.Example ", initialRole = AppRoles.Writer, targetUserId = target.Id };
        using var created = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, key: "issue", body: input);
        var first = await ReadIssuedAsync(created, HttpStatusCode.Created);
        var firstToken = ReadToken(first);
        Assert.Equal(clock.Now.UtcDateTime.AddHours(72), first.ExpiresAt);

        var normalized = input with { email = "Fixture+invite@xn--bcher-kva.example" };
        using var issueRetry = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, key: "issue", body: normalized);
        var retry = await ReadIssuedAsync(issueRetry, HttpStatusCode.OK);
        Assert.Equal(first.InvitationId, retry.InvitationId);
        Assert.Equal(first.ExpiresAt, retry.ExpiresAt);
        Assert.Null(retry.Url);
        using var changedInput = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token,
            key: "issue", body: normalized with { targetUserId = Guid.NewGuid() });
        await ExpectProblemAsync(changedInput, HttpStatusCode.Conflict, "idempotency_key_reused");

        using var list = await SendAsync(client, HttpMethod.Get, InvitationsPath + "?status=Issued&pageSize=1000", admin.Token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = (await list.Content.ReadFromJsonAsync<AdminInvitationListDto>(Ct))!;
        Assert.Equal(100, page.PageSize);
        var listed = Assert.Single(page.Items);
        Assert.Equal(target.Id, listed.TargetUserId);
        Assert.Equal("***@xn--bcher-kva.example", listed.Email);
        var listJson = await list.Content.ReadAsStringAsync(Ct);
        Assert.False(listJson.Contains(firstToken, StringComparison.Ordinal));
        Assert.DoesNotContain("hash", listJson, StringComparison.OrdinalIgnoreCase);

        var oldPath = $"{InvitationsPath}/{first.InvitationId}";
        using var revoked = await SendAsync(client, HttpMethod.Delete, oldPath, admin.Token, key: "revoke",
            etag: listed.ETag, body: new { reason = "Fixture" });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        using var revokeRetry = await SendAsync(client, HttpMethod.Delete, oldPath, admin.Token, key: "revoke",
            etag: listed.ETag, body: new { reason = "Fixture" });
        Assert.Equal(HttpStatusCode.NoContent, revokeRetry.StatusCode);
        using var changedReason = await SendAsync(client, HttpMethod.Delete, oldPath, admin.Token, key: "revoke",
            etag: listed.ETag, body: new { reason = "Changed" });
        await ExpectProblemAsync(changedReason, HttpStatusCode.Conflict, "idempotency_key_reused");
        using var stale = await SendAsync(client, HttpMethod.Post, oldPath + "/reissue", admin.Token,
            key: "replace", etag: listed.ETag);
        await ExpectProblemAsync(stale, HttpStatusCode.PreconditionFailed, "etag_mismatch");

        using var revokedList = await SendAsync(client, HttpMethod.Get, InvitationsPath + "?status=Revoked", admin.Token);
        Assert.Equal(HttpStatusCode.OK, revokedList.StatusCode);
        var revokedPage = (await revokedList.Content.ReadFromJsonAsync<AdminInvitationListDto>(Ct))!;
        var revokedTag = Assert.Single(revokedPage.Items).ETag;
        using var replaced = await SendAsync(client, HttpMethod.Post, oldPath + "/reissue", admin.Token,
            key: "replace", etag: revokedTag);
        var second = await ReadIssuedAsync(replaced, HttpStatusCode.Created);
        var secondToken = ReadToken(second);
        Assert.NotEqual(first.InvitationId, second.InvitationId);
        Assert.False(firstToken == secondToken);

        using var replaceRetry = await SendAsync(client, HttpMethod.Post, oldPath + "/reissue", admin.Token,
            key: "replace", etag: revokedTag);
        var replay = await ReadIssuedAsync(replaceRetry, HttpStatusCode.OK);
        Assert.Equal(second.InvitationId, replay.InvitationId);
        Assert.Null(replay.Url);
        using var duplicateReplacement = await SendAsync(client, HttpMethod.Post, oldPath + "/reissue", admin.Token,
            key: "different-operation", etag: revokedTag);
        await ExpectProblemAsync(duplicateReplacement, HttpStatusCode.Conflict, "invitation_already_reissued");

        var revokedRow = await db.UserInvitations.AsNoTracking().SingleAsync(x => x.Id == first.InvitationId, Ct);
        var replacement = await db.UserInvitations.AsNoTracking().SingleAsync(x => x.Id == second.InvitationId, Ct);
        Assert.Equal(target.Id, replacement.TargetUserId);
        Assert.Equal(AppRoles.Writer, replacement.InitialRole);
        Assert.Equal(normalized.email, replacement.Email);
        Assert.NotNull(revokedRow.RevokedAt);
        Assert.Null(replacement.RevokedAt);
        var repository = new UserInvitationRepository(db);
        var claim = new InvitationClaim(Issuer, "fixture-candidate", "google.com", "fixture-subject",
            RandomNumberGenerator.GetBytes(32), clock.Now.UtcDateTime, clock.Now.UtcDateTime.AddMinutes(30));
        Assert.False(await repository.TryClaimAsync(revokedRow.Id, revokedRow.RowVersion, claim, Ct));
        Assert.True(SHA256.HashData(Encoding.ASCII.GetBytes(firstToken)).AsSpan().SequenceEqual(revokedRow.TokenHash));
        Assert.True(SHA256.HashData(Encoding.ASCII.GetBytes(secondToken)).AsSpan().SequenceEqual(replacement.TokenHash));
        Assert.Empty(host.Writes);
        Assert.Equal(2, await db.Users.CountAsync(Ct));
        Assert.Equal(legacyOid, await db.Users.Where(user => user.UserId == target.Id).Select(user => user.EntraObjectId).SingleAsync(Ct));

        var audits = await db.UserAuditLogs.AsNoTracking().ToListAsync(Ct);
        Assert.Equal(5, audits.Count);
        Assert.Equal(3, audits.Count(row => row.IsOperationReceipt));
        Assert.All(audits, row => Assert.Equal(admin.Id, row.ActorUserId));
        Assert.DoesNotContain(audits, row => row.ActorEmail is not null || row.TargetEmail is not null);
        Assert.True(logs.Messages.Any());
        var leakedSecret = logs.Messages.Any(message => message.Contains(firstToken) || message.Contains(secondToken) ||
            message.Contains(normalized.email));
        Assert.False(leakedSecret);
    }

    /// <summary>UTC の期限、入力不足、既受諾、古い Admin と旧直接作成の拒否を HTTP で確認する。</summary>
    [SqlServerFact]
    public async Task InvitationsRejectInvalidTransitionsAndRequireCurrentAdmin()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock };
        var admin = await host.SeedAsync(db, "invitation-admin");
        var reader = await host.SeedAsync(db, "invitation-reader", AppRoles.User);
        using var client = CreateClient(host);
        var input = new { email = "fixture@example.test", initialRole = AppRoles.User, expiresIn = 2 };

        using var anonymous = await SendAsync(client, HttpMethod.Get, InvitationsPath);
        await ExpectProblemAsync(anonymous, HttpStatusCode.Unauthorized, "authentication_required");
        using var forbidden = await SendAsync(client, HttpMethod.Post, InvitationsPath, reader.Token, key: "forbidden", body: input);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var legacyCreate = await SendAsync(client, HttpMethod.Post, Path, admin.Token, body: input);
        await ExpectProblemAsync(legacyCreate, HttpStatusCode.Conflict, "invitation_flow_required");
        using var missingKey = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, body: input);
        await ExpectProblemAsync(missingKey, HttpStatusCode.BadRequest, "invalid_idempotency_key");
        using var badExpiry = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, key: "bad",
            body: input with { expiresIn = 0 });
        await ExpectProblemAsync(badExpiry, HttpStatusCode.BadRequest, "invalid_invitation_input");
        using var boundTarget = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, key: "bound",
            body: new { input.email, input.initialRole, targetUserId = admin.Id });
        await ExpectProblemAsync(boundTarget, HttpStatusCode.Conflict, "invitation_target_unavailable");

        using var created = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, key: "short", body: input);
        var first = await ReadIssuedAsync(created, HttpStatusCode.Created);
        Assert.Equal(clock.Now.UtcDateTime.AddHours(2), first.ExpiresAt);
        var changedInvitation = await db.UserInvitations.AsNoTracking().SingleAsync(x => x.Id == first.InvitationId, Ct);
        var targetPath = $"{InvitationsPath}/{first.InvitationId}";
        using var deniedList = await SendAsync(client, HttpMethod.Get, InvitationsPath, reader.Token);
        await ExpectProblemAsync(deniedList, HttpStatusCode.Forbidden, "admin_required");
        using var deniedRevoke = await SendAsync(client, HttpMethod.Delete, targetPath, reader.Token,
            key: "forbidden-revoke", etag: InvitationETag(changedInvitation));
        await ExpectProblemAsync(deniedRevoke, HttpStatusCode.Forbidden, "admin_required");
        using var deniedReissue = await SendAsync(client, HttpMethod.Post, targetPath + "/reissue", reader.Token,
            key: "forbidden-reissue", etag: InvitationETag(changedInvitation));
        await ExpectProblemAsync(deniedReissue, HttpStatusCode.Forbidden, "admin_required");
        await db.UserInvitations.Where(invitation => invitation.Id == first.InvitationId).ExecuteUpdateAsync(
            setters => setters.SetProperty(invitation => invitation.ExpiresAt, clock.Now.UtcDateTime), Ct);
        using var expired = await SendAsync(client, HttpMethod.Get, InvitationsPath + "?status=Expired", admin.Token);
        Assert.Equal(HttpStatusCode.OK, expired.StatusCode);
        var page = (await expired.Content.ReadFromJsonAsync<AdminInvitationListDto>(Ct))!;
        Assert.Equal(first.InvitationId, Assert.Single(page.Items).InvitationId);
        using var missingETag = await SendAsync(client, HttpMethod.Post, $"{InvitationsPath}/{first.InvitationId}/reissue",
            admin.Token, key: "missing");
        await ExpectProblemAsync(missingETag, HttpStatusCode.BadRequest, "invalid_if_match");

        var accepted = await db.UserInvitations.SingleAsync(x => x.Id == first.InvitationId, Ct);
        accepted.AcceptedAt = clock.Now.UtcDateTime;
        await db.SaveChangesAsync(Ct);
        using var acceptedRevoke = await SendAsync(client, HttpMethod.Delete, $"{InvitationsPath}/{first.InvitationId}",
            admin.Token, key: "accepted", etag: InvitationETag(accepted));
        await ExpectProblemAsync(acceptedRevoke, HttpStatusCode.Conflict, "invitation_already_accepted");
        using var acceptedReissue = await SendAsync(client, HttpMethod.Post, $"{InvitationsPath}/{first.InvitationId}/reissue",
            admin.Token, key: "accepted", etag: InvitationETag(accepted));
        await ExpectProblemAsync(acceptedReissue, HttpStatusCode.Conflict, "invitation_already_accepted");

        await db.Users.Where(user => user.UserId == admin.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(user => user.Role, AppRoles.User), Ct);
        using var demoted = await SendAsync(client, HttpMethod.Get, InvitationsPath, admin.Token);
        Assert.Equal(HttpStatusCode.Forbidden, demoted.StatusCode);
        Assert.Equal(2, await db.Users.CountAsync(Ct));
        Assert.Equal(1, await db.UserInvitations.CountAsync(Ct));
        Assert.Equal(2, await db.UserAuditLogs.CountAsync(Ct));
    }

    /// <summary>別 SQL 接続で同じ再発行が並行しても、旧招待の無効化と新招待の確定を一度だけ行う。</summary>
    [SqlServerFact]
    public async Task ParallelInvitationReissueCommitsOneReplacementAndOneSecret()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "invitation-admin");
        using var client = CreateClient(host);
        using var created = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, key: "issue",
            body: new { email = "fixture@example.test", initialRole = AppRoles.User });
        var source = await ReadIssuedAsync(created, HttpStatusCode.Created);
        var row = await db.UserInvitations.AsNoTracking().SingleAsync(Ct);
        host.SynchronizeTwoAuthorizations();
        Task<HttpResponseMessage> ReplaceAsync() => SendAsync(client, HttpMethod.Post,
            $"{InvitationsPath}/{source.InvitationId}/reissue", admin.Token, key: "parallel", etag: InvitationETag(row));

        var a = ReplaceAsync();
        var b = ReplaceAsync();
        using var first = await a;
        using var second = await b;
        var responses = new[] { first, second }.OrderBy(response => response.StatusCode).ToArray();
        var replay = await ReadIssuedAsync(responses[0], HttpStatusCode.OK);
        var reissued = await ReadIssuedAsync(responses[1], HttpStatusCode.Created);
        Assert.Equal(reissued.InvitationId, replay.InvitationId);
        Assert.Null(replay.Url);
        Assert.True(reissued.Url is not null);
        Assert.Equal(2, await db.UserInvitations.CountAsync(Ct));
        Assert.Equal(1, await db.UserAuditLogs.CountAsync(log => log.Action == UserAuditActions.InvitationReissue, Ct));
        Assert.True(await db.UserInvitations.AnyAsync(invitation => invitation.Id == source.InvitationId && invitation.RevokedAt != null, Ct));
    }

    /// <summary>再発行と取消の成功監査を保存できなければ、旧招待の変更と新しい URL の返却を取り消す。</summary>
    [SqlServerFact]
    public async Task InvitationAuditFailureRollsBackReissueAndRevoke()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "invitation-admin");
        using var client = CreateClient(host);
        using var created = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token, key: "issue",
            body: new { email = "fixture@example.test", initialRole = AppRoles.Admin });
        var source = await ReadIssuedAsync(created, HttpStatusCode.Created);
        var row = await db.UserInvitations.AsNoTracking().SingleAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE UserAuditLogs ADD CONSTRAINT CK_Fixture_InvitationIssueOnly
                CHECK (Action = N'InvitationIssue');
            """, Ct);

        var oldPath = $"{InvitationsPath}/{source.InvitationId}";
        using var reissue = await SendAsync(client, HttpMethod.Post, oldPath + "/reissue",
            admin.Token, key: "replace", etag: InvitationETag(row));
        await ExpectProblemAsync(reissue, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        Assert.DoesNotContain("\"url\"", await reissue.Content.ReadAsStringAsync(Ct));
        using var revoke = await SendAsync(client, HttpMethod.Delete, oldPath, admin.Token, key: "revoke", etag: InvitationETag(row));
        await ExpectProblemAsync(revoke, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        using var list = await SendAsync(client, HttpMethod.Get, InvitationsPath, admin.Token);
        await ExpectProblemAsync(list, HttpStatusCode.ServiceUnavailable, "database_unavailable");

        var stored = await db.UserInvitations.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(source.InvitationId, stored.Id);
        Assert.Null(stored.RevokedAt);
        Assert.Equal(row.RowVersion, stored.RowVersion);
        Assert.Equal(1, await db.UserAuditLogs.CountAsync(Ct));
    }

    private static async Task<AdminInvitationIssuedDto> ReadIssuedAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var issued = await response.Content.ReadFromJsonAsync<AdminInvitationIssuedDto>(Ct);
        Assert.NotNull(issued);
        if (status == HttpStatusCode.OK)
            Assert.DoesNotContain("\"url\"", await response.Content.ReadAsStringAsync(Ct));
        return issued;
    }

    private static string ReadToken(AdminInvitationIssuedDto issued)
    {
        Assert.True(Uri.TryCreate(issued.Url, UriKind.Absolute, out var url));
        Assert.Equal("/invite/accept", url!.AbsolutePath);
        Assert.Empty(url.Query);
        var hasTokenFragment = url.Fragment.StartsWith("#token=", StringComparison.Ordinal);
        Assert.True(hasTokenFragment);
        var token = url.Fragment["#token=".Length..];
        Assert.Equal(43, token.Length);
        Assert.Equal(32, WebEncoders.Base64UrlDecode(token).Length);
        return token;
    }

    private static string InvitationETag(UserInvitation row) => $"\"{Convert.ToBase64String(row.RowVersion)}\"";

    private sealed class InvitationClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        /// <summary>テスト用に固定した時刻を返す。</summary>
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class InvitationLogCapture : ILoggerProvider
    {
        internal ConcurrentQueue<string> Messages { get; } = new();

        /// <summary>サーバーのログを検証用のメモリに収集する。</summary>
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(Messages);

        /// <summary>破棄が必要な外部リソースはない。</summary>
        public void Dispose() { }

        private sealed class CaptureLogger(ConcurrentQueue<string> messages) : ILogger
        {
            /// <summary>ログのスコープは保持しない。</summary>
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            /// <summary>すべての有効なログレベルを収集する。</summary>
            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            /// <summary>フォーマット済みのログと例外を収集する。</summary>
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
                => messages.Enqueue(formatter(state, exception) + exception?.ToString());
        }
    }
}
