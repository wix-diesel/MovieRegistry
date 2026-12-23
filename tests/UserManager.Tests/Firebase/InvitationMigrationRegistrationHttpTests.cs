using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    /// <summary>移行招待で名前の指定を拒否し、初版免除と対応済みの履歴で両文書が充足している場合は空配列で受諾する。</summary>
    [SqlServerFact]
    public async Task SqlServerMigrationRegistrationPreservesNameAndExistingDocumentCoverage()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        var legacy = await host.SeedAsync(db, "fixture-legacy", AppRoles.User, bound: false);
        var target = await db.Users.SingleAsync(user => user.UserId == legacy.Id, Ct);
        target.UserName = "既存の名前";
        target.EntraObjectId = Guid.NewGuid();
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = legacy.Id, Kind = "Terms" });
        var priorAction = new DocumentAction
        {
            UserId = legacy.Id, Kind = "Privacy", Version = 1, Action = "Acknowledge",
            ActedAt = DateTime.UtcNow.Date, Source = "Update"
        };
        db.DocumentActions.Add(priorAction);
        await db.SaveChangesAsync(Ct);

        const string uid = "fixture-migrating";
        const string email = uid + "@example.test";
        host.ApplicantEmails[uid] = (email, true);
        var bearer = host.SignInWithoutAppClaims(uid);
        using var client = CreateClient(host);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email, legacy.Id);

        using var named = await SubmitInvitationAsync(client, bearer, token, "accept", "別の名前", []);
        await ExpectProblemAsync(named, HttpStatusCode.BadRequest, "invalid_invitation_input");
        using var omitted = await SubmitInvitationAsync(client, bearer, token, "accept", null, null);
        await ExpectProblemAsync(omitted, HttpStatusCode.BadRequest, "invalid_document_actions");
        using var extra = await SubmitInvitationAsync(client, bearer, token, "accept", null, [InitialInvitationActions[1]]);
        await ExpectProblemAsync(extra, HttpStatusCode.Conflict, "document_actions_changed");
        Assert.Null((await LoadInvitationAsync(db, id)).AcceptedAt);
        Assert.Empty(host.Writes);

        using var accepted = await SendAsync(client, HttpMethod.Post, AcceptPath, bearer,
            key: "accept", body: new { token, actions = Array.Empty<DocumentActionSubmissionDto>() });
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
        using var namedAfterAcceptance = await SubmitInvitationAsync(client, bearer, token, "new-key", "別の名前", []);
        await ExpectProblemAsync(namedAfterAcceptance, HttpStatusCode.BadRequest, "invalid_invitation_input");
        var user = await db.Users.AsNoTracking().SingleAsync(row => row.UserId == legacy.Id, Ct);
        Assert.Equal("既存の名前", user.UserName);
        Assert.Equal(legacy.Id, await db.UserIdentities.Where(row => row.ExternalUserId == uid)
            .Select(row => row.UserId).SingleAsync(Ct));
        var history = await db.DocumentActions.AsNoTracking().SingleAsync(Ct);
        Assert.Equal((priorAction.UserId, priorAction.Kind, priorAction.Version, priorAction.Action, priorAction.ActedAt, priorAction.Source),
            (history.UserId, history.Kind, history.Version, history.Action, history.ActedAt, history.Source));
        Assert.Single(await db.InitialDocumentExemptions.ToListAsync(Ct));
        Assert.Single(host.Writes);
        await AssertDocumentReadbackAfterSignInAsync(host, client, db, uid, legacy.Id, "既存の名前", historyCount: 1);
    }

    /// <summary>片方だけ対応が必要な移行招待で、履歴の保存が失敗した場合は紐付けと招待消費も取り消す。</summary>
    [SqlServerFact]
    public async Task SqlServerMigrationRegistrationCommitsOnlyTheRequiredActionAndBindingTogether()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        var legacy = await host.SeedAsync(db, "fixture-legacy", AppRoles.User, bound: false);
        var target = await db.Users.SingleAsync(user => user.UserId == legacy.Id, Ct);
        target.EntraObjectId = Guid.NewGuid();
        target.Status = UserStatuses.Pending;
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = legacy.Id, Kind = "Terms" });
        await db.SaveChangesAsync(Ct);

        const string uid = "fixture-migrating";
        const string email = uid + "@example.test";
        host.ApplicantEmails[uid] = (email, true);
        var bearer = host.SignInWithoutAppClaims(uid);
        using var client = CreateClient(host);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email, legacy.Id);

        using var missing = await SubmitInvitationAsync(client, bearer, token, "accept", null, []);
        await ExpectProblemAsync(missing, HttpStatusCode.BadRequest, "invalid_document_actions");
        using var extra = await SubmitInvitationAsync(client, bearer, token, "accept", null, InitialInvitationActions);
        await ExpectProblemAsync(extra, HttpStatusCode.Conflict, "document_actions_changed");

        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE DocumentActions ADD CONSTRAINT CK_Fixture_MigrationHistoryFailure CHECK (Kind <> N'Privacy');
            """, Ct);
        using var failed = await SubmitInvitationAsync(client, bearer, token, "accept", null, [InitialInvitationActions[1]]);
        await ExpectProblemAsync(failed, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        Assert.Null((await LoadInvitationAsync(db, id)).AcceptedAt);
        Assert.False(await db.UserIdentities.AnyAsync(row => row.UserId == legacy.Id, Ct));
        Assert.False(await db.ClaimsSyncStates.AnyAsync(row => row.UserId == legacy.Id, Ct));
        Assert.False(await db.UserAuditLogs.AnyAsync(row => row.Action == UserAuditActions.InvitationAccept &&
            row.IsOperationReceipt, Ct));
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));
        Assert.Empty(host.Writes);
        Assert.Equal(UserStatuses.Pending, await db.Users.Where(user => user.UserId == legacy.Id)
            .Select(user => user.Status).SingleAsync(Ct));

        await db.Database.ExecuteSqlRawAsync("ALTER TABLE DocumentActions DROP CONSTRAINT CK_Fixture_MigrationHistoryFailure;", Ct);
        using var accepted = await SubmitInvitationAsync(client, bearer, token, "accept", null, [InitialInvitationActions[1]]);
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
        Assert.NotNull((await LoadInvitationAsync(db, id)).AcceptedAt);
        var history = await db.DocumentActions.SingleAsync(Ct);
        Assert.Equal((legacy.Id, "Privacy", 1, "Acknowledge", "Registration"),
            (history.UserId, history.Kind, history.Version, history.Action, history.Source));
        Assert.Equal(legacy.Id, await db.UserIdentities.Where(row => row.ExternalUserId == uid)
            .Select(row => row.UserId).SingleAsync(Ct));
        Assert.Single(host.Writes);
    }
}
