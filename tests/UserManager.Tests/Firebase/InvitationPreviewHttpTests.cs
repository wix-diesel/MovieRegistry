using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
    private const string PreviewPath = "/api/v1/invitations/preview";

    /// <summary>新規招待は必要な操作だけを返し、再照会でも招待や監査、履歴を更新しない。</summary>
    [SqlServerFact]
    public async Task SqlServerPreviewReturnsNewAndRequiredActionsWithoutWrites()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        using var logs = new InvitationLogCapture();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { CapturedLogs = logs };
        var admin = await host.SeedAsync(db, "preview-admin");
        await SeedInvitationDocumentsAsync(db);
        const string uid = "preview-new";
        const string email = "preview-new@example.test";
        host.ApplicantEmails[uid] = (" preview-new@EXAMPLE.TEST ", true);
        var bearer = host.SignInWithoutAppClaims(uid);
        using var client = CreateClient(host);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email);
        var before = await LoadInvitationAsync(db, id);
        var audits = await db.UserAuditLogs.CountAsync(Ct);
        logs.Messages.Clear();

        for (var i = 0; i < 2; i++)
        {
            using var response = await PreviewAsync(client, bearer, token);
            var preview = await ReadPreviewAsync(response);
            Assert.Equal("New", preview.Kind);
            Assert.Equal([new RequiredDocumentActionDto("Terms", 1, "Agree"),
                new RequiredDocumentActionDto("Privacy", 1, "Acknowledge")], preview.RequiredActions);
        }

        Assert.Equal(before.RowVersion, (await LoadInvitationAsync(db, id)).RowVersion);
        Assert.Equal(audits, await db.UserAuditLogs.CountAsync(Ct));
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));
        Assert.False(await db.Users.AnyAsync(user => user.Email == email, Ct));
        Assert.False(await db.UserIdentities.AnyAsync(identity => identity.ExternalUserId == uid, Ct));
        Assert.Empty(host.Writes);
        Assert.DoesNotContain(logs.Messages, message => message.Contains(token) ||
            message.Contains(bearer) || message.Contains(email, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>移行先本人の初版免除と操作履歴を反映し、既存プロフィールを返さない。</summary>
    [SqlServerFact]
    public async Task SqlServerPreviewUsesOnlyTheMigrationTargetsDocumentCoverage()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "preview-admin");
        var legacy = await host.SeedAsync(db, "preview-legacy", AppRoles.User, bound: false);
        var target = await db.Users.SingleAsync(user => user.UserId == legacy.Id, Ct);
        target.EntraObjectId = Guid.NewGuid();
        await SeedInvitationDocumentsAsync(db);
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = legacy.Id, Kind = "Terms" });
        db.DocumentActions.Add(new DocumentAction
        {
            UserId = legacy.Id, Kind = "Privacy", Version = 1, Action = "Acknowledge",
            ActedAt = DateTime.UtcNow, Source = "Update"
        });
        await db.SaveChangesAsync(Ct);

        const string uid = "preview-migration";
        const string email = "preview-migration@example.test";
        host.ApplicantEmails[uid] = (email, true);
        using var client = CreateClient(host);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email, legacy.Id);
        var before = await LoadInvitationAsync(db, id);
        var audits = await db.UserAuditLogs.CountAsync(Ct);

        using var response = await PreviewAsync(client, host.SignInWithoutAppClaims(uid), token);
        var preview = await ReadPreviewAsync(response);
        Assert.Equal("Migration", preview.Kind);
        Assert.Empty(preview.RequiredActions);
        Assert.Equal(before.RowVersion, (await LoadInvitationAsync(db, id)).RowVersion);
        Assert.Equal(target.RowVersion, await db.Users.Where(user => user.UserId == legacy.Id)
            .Select(user => user.RowVersion).SingleAsync(Ct));
        Assert.Equal(audits, await db.UserAuditLogs.CountAsync(Ct));
        Assert.Single(await db.InitialDocumentExemptions.ToListAsync(Ct));
        Assert.Single(await db.DocumentActions.ToListAsync(Ct));
        Assert.Empty(host.Writes);
    }

    /// <summary>未認証・無効なセッション・メール不一致と、存在しない招待や期限切れを拒否する。</summary>
    [SqlServerFact]
    public async Task SqlServerPreviewRejectsInvalidApplicantsAndInvitationsWithoutAuditWrites()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock };
        var admin = await host.SeedAsync(db, "preview-admin");
        const string uid = "preview-applicant";
        const string email = "preview-applicant@example.test";
        using var client = CreateClient(host);
        var (expiredId, token) = await IssueFixtureAsync(client, admin.Token, email);
        var expired = await LoadInvitationAsync(db, expiredId);
        var (revokedId, revokedToken) = await IssueFixtureAsync(client, admin.Token, "preview-revoked@example.test");
        var toRevoke = await LoadInvitationAsync(db, revokedId);
        using var revoke = await SendAsync(client, HttpMethod.Delete, $"{InvitationsPath}/{revokedId}", admin.Token,
            key: "revoke-preview", etag: InvitationETag(toRevoke));
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        var revoked = await LoadInvitationAsync(db, revokedId);
        var audits = await db.UserAuditLogs.CountAsync(Ct);
        var bearer = host.SignInWithoutAppClaims(uid);

        await ExpectPreviewProblemAsync(client, null, token, HttpStatusCode.Unauthorized, "authentication_required");
        await ExpectPreviewProblemAsync(client, bearer, "invalid", HttpStatusCode.BadRequest, "invalid_invitation_input");
        await ExpectPreviewProblemAsync(client, bearer, WebEncoders.Base64UrlEncode(new byte[32]),
            HttpStatusCode.NotFound, "invitation_not_found");
        host.ApplicantEmails[uid] = ("different@example.test", true);
        await ExpectPreviewProblemAsync(client, bearer, token, HttpStatusCode.Forbidden, "invitation_email_not_verified");
        host.ApplicantEmails[uid] = (email, false);
        await ExpectPreviewProblemAsync(client, bearer, token, HttpStatusCode.Forbidden, "invitation_email_not_verified");
        host.Disabled[uid] = true;
        await ExpectPreviewProblemAsync(client, bearer, token, HttpStatusCode.Unauthorized, "authentication_required");

        const string secondUid = "preview-second";
        host.ApplicantEmails[secondUid] = (revoked.Email, true);
        await ExpectPreviewProblemAsync(client, host.SignInWithoutAppClaims(secondUid), revokedToken,
            HttpStatusCode.Gone, "invitation_unavailable");
        clock.Now = new DateTimeOffset(expired.ExpiresAt, TimeSpan.Zero);
        host.ApplicantEmails[secondUid] = (email, true);
        var secondBearer = host.SignInWithoutAppClaims(secondUid);
        await ExpectPreviewProblemAsync(client, secondBearer, token, HttpStatusCode.Gone, "invitation_unavailable");
        Assert.Equal(audits, await db.UserAuditLogs.CountAsync(Ct));
        Assert.Equal(expired.RowVersion, (await LoadInvitationAsync(db, expiredId)).RowVersion);
        Assert.Equal(revoked.RowVersion, (await LoadInvitationAsync(db, revokedId)).RowVersion);
    }

    /// <summary>現行版が欠けている間は必要な操作を確定できないため 503 を返す。</summary>
    [SqlServerFact]
    public async Task SqlServerPreviewRequiresBothCurrentDocumentVersions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "preview-admin");
        const string uid = "preview-applicant";
        const string email = "preview-applicant@example.test";
        host.ApplicantEmails[uid] = (email, true);
        using var client = CreateClient(host);
        var (_, token) = await IssueFixtureAsync(client, admin.Token, email);
        await ExpectPreviewProblemAsync(client, host.SignInWithoutAppClaims(uid), token,
            HttpStatusCode.ServiceUnavailable, "document_status_unavailable");
    }

    /// <summary>試行制限は UID ごとに適用し、受諾の枠から独立させる。</summary>
    [SqlServerFact]
    public async Task SqlServerPreviewRateLimitIsSeparateFromAcceptAndScopedToUid()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "preview-admin");
        await SeedInvitationDocumentsAsync(db);
        const string email = "preview-rate@example.test";
        host.ApplicantEmails["preview-rate"] = (email, true);
        host.ApplicantEmails["preview-other"] = (email, true);
        var bearer = host.SignInWithoutAppClaims("preview-rate");
        var other = host.SignInWithoutAppClaims("preview-other");
        using var client = CreateClient(host);
        var (_, token) = await IssueFixtureAsync(client, admin.Token, email);

        for (var i = 0; i < 5; i++)
            await ExpectPreviewProblemAsync(client, bearer, "invalid", HttpStatusCode.BadRequest, "invalid_invitation_input");
        using var limited = await PreviewAsync(client, bearer, token);
        await ExpectProblemAsync(limited, HttpStatusCode.TooManyRequests, "invitation_rate_limited");
        Assert.True(limited.Headers.CacheControl?.NoStore);
        Assert.NotNull(limited.Headers.RetryAfter);

        using var otherPreview = await PreviewAsync(client, other, token);
        Assert.Equal("New", (await ReadPreviewAsync(otherPreview)).Kind);
        using var accepted = await ApplyAsync(client, bearer, token, "after-rate-limit");
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
        await ExpectPreviewProblemAsync(client, other, token, HttpStatusCode.Gone, "invitation_unavailable");
    }

    private static Task SeedInvitationDocumentsAsync(UserDbContext db)
    {
        var past = DateTime.UtcNow.Date.AddDays(-1);
        foreach (var kind in new[] { "Terms", "Privacy" })
        {
            db.DocumentVersions.Add(new DocumentVersion
            {
                Kind = kind, Version = 1, Body = "本文", Changes = "初版",
                PublishedAt = past, EffectiveAt = past, RequiresAction = true
            });
        }
        return db.SaveChangesAsync(Ct);
    }

    private static Task<HttpResponseMessage> PreviewAsync(HttpClient client, string? bearer, string token) =>
        SendAsync(client, HttpMethod.Post, PreviewPath, bearer, body: new { token });

    private static async Task ExpectPreviewProblemAsync(HttpClient client, string? bearer, string token,
        HttpStatusCode status, string code)
    {
        using var response = await PreviewAsync(client, bearer, token);
        await ExpectProblemAsync(response, status, code);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private static async Task<InvitationPreviewDto> ReadPreviewAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(["kind", "requiredActions"], json.EnumerateObject().Select(property => property.Name).Order());
        return Assert.IsType<InvitationPreviewDto>(json.Deserialize<InvitationPreviewDto>(JsonSerializerOptions.Web));
    }
}
