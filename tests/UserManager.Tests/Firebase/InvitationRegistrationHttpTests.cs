using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Interfaces;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    private const string AcceptPath = "/api/v1/invitations/accept";
    private const string RegistrationPath = "/api/v1/users/me/registration";
    private static readonly DocumentActionSubmissionDto[] InitialInvitationActions =
        [new("Terms", 1, "Agree", true), new("Privacy", 1, "Acknowledge", true)];

    /// <summary>管理者の追加操作なしで、認証済みの本人だけを登録し、確定後に初期ロールを配布する。</summary>
    [SqlServerFact]
    public async Task SqlServerRegistrationActivatesVerifiedInviteeWithoutApproval()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        using var logs = new InvitationLogCapture();
        const string uid = "fixture-applicant";
        const string email = "fixture-applicant@example.test";
        await using var host = new ApiHost(db.Database.GetConnectionString())
        {
            InvitationApprovalEnabled = false,
            CapturedLogs = logs,
            BeforeClaimsWrite = async candidateUid =>
            {
                await using var committedDb = database.Open();
                var invitation = await committedDb.UserInvitations.SingleAsync(row =>
                    row.CandidateFirebaseUid == candidateUid, Ct);
                Assert.NotNull(invitation.AcceptedAt);
                var identity = await committedDb.UserIdentities.SingleAsync(row => row.ExternalUserId == candidateUid, Ct);
                var user = await committedDb.Users.SingleAsync(row => row.UserId == identity.UserId, Ct);
                Assert.Equal(uid, user.UserName);
                Assert.True(await committedDb.ClaimsSyncStates.AnyAsync(state =>
                    state.UserId == user.UserId && state.DesiredVersion == 1, Ct));
                Assert.True(await committedDb.UserAuditLogs.AnyAsync(row =>
                    row.Action == UserAuditActions.InvitationAccept && row.IsOperationReceipt &&
                    row.TargetUserId == invitation.Id, Ct));
                var history = await committedDb.DocumentActions.Where(row => row.UserId == user.UserId)
                    .OrderByDescending(row => row.Kind).ToListAsync(Ct);
                Assert.Equal(InitialInvitationActions, history.Select(row =>
                    new DocumentActionSubmissionDto(row.Kind, row.Version, row.Action, true)).ToArray());
                Assert.All(history, row => Assert.Equal("Registration", row.Source));
                Assert.Equal(history[0].ActedAt, history[1].ActedAt);
            }
        };
        var admin = await host.SeedAsync(db, "fixture-admin");
        host.ApplicantEmails[uid] = (email, true);
        var candidate = host.SignInWithoutAppClaims(uid);
        var outsider = host.SignInWithoutAppClaims("fixture-outsider");
        using var client = CreateClient(host);
        using var anonymous = await SendAsync(client, HttpMethod.Get, RegistrationPath);
        await ExpectProblemAsync(anonymous, HttpStatusCode.Unauthorized, "authentication_required");

        Assert.Equal("NotRegistered", (await GetRegistrationAsync(client, candidate)).Status);
        var unknownToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await ExpectAcceptProblemAsync(client, candidate, unknownToken, "unknown", HttpStatusCode.NotFound, "invitation_not_found");

        var (id, token) = await IssueFixtureAsync(client, admin.Token, email);
        host.Providers[uid] = [new FirebaseLinkedProvider("microsoft.com", "unrelated-subject", null)];
        await ExpectAcceptProblemAsync(client, candidate, token, "provider", HttpStatusCode.Forbidden, "invitation_provider_mismatch");
        host.Providers.TryRemove(uid, out _);
        using var applied = await ApplyAsync(client, candidate, token, "apply", uid);
        var registered = await ReadRegistrationAsync(applied, HttpStatusCode.OK);
        Assert.Equal(UserStatuses.Active, registered.Status);
        Assert.Equal(id, registered.InvitationId);
        Assert.Null(registered.Challenge);

        using var retry = await SubmitInvitationAsync(client, candidate, token, "apply", $"　{uid} ",
            [InitialInvitationActions[1], InitialInvitationActions[0]]);
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(retry, HttpStatusCode.OK)).Status);
        using var changed = await ApplyAsync(client, candidate, token, "apply", "Different");
        await ExpectProblemAsync(changed, HttpStatusCode.Conflict, "idempotency_key_reused");

        Assert.Equal(id, (await GetRegistrationAsync(client, candidate)).InvitationId);
        Assert.Equal("NotRegistered", (await GetRegistrationAsync(client, outsider)).Status);
        await ExpectAcceptProblemAsync(client, outsider, token, "other-uid", HttpStatusCode.Gone, "invitation_unavailable");
        var stored = await LoadInvitationAsync(db, id);
        Assert.True(stored.CandidateEmailMatches);
        Assert.Equal("subject-" + uid, stored.CandidateProviderSubject);
        Assert.Equal(uid, stored.CandidateUserName);
        Assert.Equal("VerifiedProviderEmail", stored.VerificationMethod);
        Assert.Null(stored.VerificationChallengeHash);
        Assert.NotNull(stored.AcceptedAt);
        Assert.Null(stored.ApprovedAt);
        var user = await db.Users.AsNoTracking().SingleAsync(user => user.Email == email, Ct);
        Assert.Equal(AppRoles.Admin, user.Role);
        Assert.Equal(user.UserId.ToString("D"), host.Claims[uid]["app_user_id"]);
        Assert.Single(host.Writes);
        var receipt = await db.UserAuditLogs.SingleAsync(row =>
            row.Action == UserAuditActions.InvitationAccept && row.IsOperationReceipt, Ct);
        Assert.Equal("VerifiedProviderEmail", receipt.VerificationMethod);
        Assert.DoesNotContain(logs.Messages, message => message.Contains(token) || message.Contains(email));
        await AssertDocumentReadbackAfterSignInAsync(host, client, db, uid, user.UserId, uid, historyCount: 2);
    }

    /// <summary>初回応答を失っても旧版の要求を再送でき、変更した招待や文書操作は同じキーで受け付けない。</summary>
    [SqlServerFact]
    public async Task SqlServerRegistrationReplaysLostResponseAfterDocumentRevision()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string uid = "fixture-lost-accept";
        const string email = uid + "@example.test";
        host.ApplicantEmails[uid] = (email, true);
        var bearer = host.SignInWithoutAppClaims(uid);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email);

        using (var lost = await ApplyAsync(client, bearer, token, "accept"))
            Assert.Equal(HttpStatusCode.OK, lost.StatusCode);
        var acceptedAt = (await LoadInvitationAsync(db, id)).AcceptedAt;
        Assert.NotNull(acceptedAt);
        var versionTwo = await ReviseInvitationTermsAsync(db);

        using var replay = await ApplyAsync(client, bearer, token, "accept");
        var registration = await ReadRegistrationAsync(replay, HttpStatusCode.OK);
        Assert.Equal(id, registration.InvitationId);
        Assert.Equal(UserStatuses.Active, registration.Status);

        var (_, otherToken) = await IssueFixtureAsync(client, admin.Token, "other@example.test");
        await ExpectAcceptProblemAsync(client, bearer, otherToken, "accept", HttpStatusCode.Conflict, "idempotency_key_reused");
        using var changedVersion = await SubmitInvitationAsync(client, bearer, token, "accept", "Fixture",
            [versionTwo, InitialInvitationActions[1]]);
        await ExpectProblemAsync(changedVersion, HttpStatusCode.Conflict, "idempotency_key_reused");
        using var changedOperation = await SubmitInvitationAsync(client, bearer, token, "accept", "Fixture",
            [InitialInvitationActions[0] with { Action = "Acknowledge" }, InitialInvitationActions[1]]);
        await ExpectProblemAsync(changedOperation, HttpStatusCode.Conflict, "idempotency_key_reused");

        Assert.Equal(acceptedAt, (await LoadInvitationAsync(db, id)).AcceptedAt);
        await AssertSingleAcceptanceAsync(db, uid, email);
        Assert.Single(host.Writes);
    }

    /// <summary>旧形式の受付でも保存済みの履歴と一致する操作だけを同じキーで再送できる。</summary>
    [SqlServerFact]
    public async Task SqlServerRegistrationMatchesLegacyReceiptAgainstRecordedActions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string uid = "fixture-legacy-receipt";
        const string email = uid + "@example.test";
        const string userName = "Fixture";
        host.ApplicantEmails[uid] = (email, true);
        var bearer = host.SignInWithoutAppClaims(uid);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email);
        using var accepted = await ApplyAsync(client, bearer, token, "accept", userName);
        Assert.Equal(id, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).InvitationId);

        var receipt = await db.UserAuditLogs.SingleAsync(row =>
            row.Action == UserAuditActions.InvitationAccept && row.IsOperationReceipt, Ct);
        var tokenHash = HashCode(token);
        receipt.RequestHash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { tokenHash, userName }));
        await db.SaveChangesAsync(Ct);
        using var replay = await SubmitInvitationAsync(client, bearer, token, "accept", userName,
            [InitialInvitationActions[1], InitialInvitationActions[0]]);
        Assert.Equal(id, (await ReadRegistrationAsync(replay, HttpStatusCode.OK)).InvitationId);

        using var missing = await SubmitInvitationAsync(client, bearer, token, "accept", userName, null);
        await ExpectProblemAsync(missing, HttpStatusCode.Conflict, "idempotency_key_reused");
        using var unconfirmed = await SubmitInvitationAsync(client, bearer, token, "accept", userName,
            [InitialInvitationActions[0] with { Confirmed = false }, InitialInvitationActions[1]]);
        await ExpectProblemAsync(unconfirmed, HttpStatusCode.Conflict, "idempotency_key_reused");
        await AssertSingleAcceptanceAsync(db, uid, email);
        Assert.Single(host.Writes);
    }

    /// <summary>前後の空白を除いた UTF-16 の長さと制御文字を検証し、別の利用者に同じ名前を許可する。</summary>
    [SqlServerFact]
    public async Task SqlServerRegistrationValidatesUserNameBoundariesAndAllowsDuplicates()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string rejectedUid = "fixture-invalid-name";
        const string rejectedEmail = rejectedUid + "@example.test";
        host.ApplicantEmails[rejectedUid] = (rejectedEmail, true);
        var bearer = host.SignInWithoutAppClaims(rejectedUid);
        var (rejectedId, rejectedToken) = await IssueFixtureAsync(client, admin.Token, rejectedEmail);

        foreach (var name in new[] { null, "", "　 ", new string('あ', 99) + "😀", "名\u0000前" })
        {
            using var rejected = await ApplyAsync(client, bearer, rejectedToken, "invalid-name", name);
            await ExpectProblemAsync(rejected, HttpStatusCode.BadRequest, "invalid_invitation_input");
        }
        await AssertRegistrationNotCommittedAsync(db, rejectedId, admin.Id);
        Assert.Empty(host.Writes);

        var maximum = string.Concat(Enumerable.Repeat("😀", 50));
        foreach (var name in new[] { "名", maximum, maximum })
        {
            var uid = Guid.NewGuid().ToString("N");
            var email = uid + "@example.test";
            host.ApplicantEmails[uid] = (email, true);
            var (_, token) = await IssueFixtureAsync(client, admin.Token, email);
            using var accepted = await ApplyAsync(client, host.SignInWithoutAppClaims(uid), token, "accept", $"　{name} ");
            Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
            Assert.Equal(name, await db.Users.Where(user => user.Email == email).Select(user => user.UserName).SingleAsync(Ct));
        }
    }

    /// <summary>文書操作の欠落と事前確認後の版変更を拒否し、現行版の両方がそろった時点で登録する。</summary>
    [SqlServerFact]
    public async Task SqlServerRegistrationRequiresBothCurrentDocumentActions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string uid = "fixture-documents";
        const string email = uid + "@example.test";
        host.ApplicantEmails[uid] = (email, true);
        var bearer = host.SignInWithoutAppClaims(uid);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email);

        IReadOnlyList<DocumentActionSubmissionDto?>?[] incomplete =
            [null, [InitialInvitationActions[0]], [InitialInvitationActions[1]]];
        foreach (var actions in incomplete)
        {
            using var rejected = await SubmitInvitationAsync(client, bearer, token, "accept", "Fixture", actions);
            await ExpectProblemAsync(rejected, HttpStatusCode.BadRequest, "invalid_document_actions");
            await AssertRegistrationNotCommittedAsync(db, id, admin.Id);
        }

        using var previewResponse = await PreviewAsync(client, bearer, token);
        var preview = await ReadPreviewAsync(previewResponse);
        var submitted = preview.RequiredActions.Select(action =>
            new DocumentActionSubmissionDto(action.Kind, action.Version, action.Action, true)).ToArray();
        var versionTwo = await ReviseInvitationTermsAsync(db);

        using var stale = await SubmitInvitationAsync(client, bearer, token, "accept", "Fixture", submitted);
        await ExpectProblemAsync(stale, HttpStatusCode.Conflict, "document_actions_changed");
        await AssertRegistrationNotCommittedAsync(db, id, admin.Id);
        Assert.Empty(host.Writes);

        using var accepted = await SubmitInvitationAsync(client, bearer, token, "accept", "Fixture",
            [versionTwo, InitialInvitationActions[1]]);
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
        Assert.Equal(2, await db.DocumentActions.Where(row => row.Kind == "Terms").Select(row => row.Version).SingleAsync(Ct));
        Assert.Single(host.Writes);
    }

    /// <summary>現行版の欠落や片方の履歴の保存失敗で全体を取り消し、復旧後に再送できる。</summary>
    [SqlServerFact]
    public async Task SqlServerRegistrationRollsBackWhenDocumentHistoryCannotBeSaved()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string uid = "fixture-history-failure";
        const string email = uid + "@example.test";
        host.ApplicantEmails[uid] = (email, true);
        var bearer = host.SignInWithoutAppClaims(uid);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, email);

        await ExpectAcceptProblemAsync(client, bearer, token, "accept", HttpStatusCode.ServiceUnavailable, "document_status_unavailable");
        await AssertRegistrationNotCommittedAsync(db, id, admin.Id);
        await SeedInvitationDocumentsAsync(db);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE DocumentActions ADD CONSTRAINT CK_Fixture_PrivacyInsertFailure CHECK (Kind <> N'Privacy');
            """, Ct);
        await ExpectAcceptProblemAsync(client, bearer, token, "accept", HttpStatusCode.ServiceUnavailable, "database_unavailable");
        await AssertRegistrationNotCommittedAsync(db, id, admin.Id);
        Assert.Empty(host.Writes);

        await db.Database.ExecuteSqlRawAsync("ALTER TABLE DocumentActions DROP CONSTRAINT CK_Fixture_PrivacyInsertFailure;", Ct);
        using var accepted = await ApplyAsync(client, bearer, token, "accept");
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
        Assert.Equal(2, await db.DocumentActions.CountAsync(Ct));
        Assert.Single(host.Writes);
    }

    /// <summary>メールの不一致・未確認・連携先メールなしでは招待を消費せず、確認済みの本人が登録できる。</summary>
    [SqlServerFact]
    public async Task RegistrationRequiresVerifiedEmailFromTheSignInProvider()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, "fixture@xn--bcher-kva.example");
        foreach (var (email, verified, providerEmail) in new (string, bool, string?)[]
        {
            ("fixture@bücher.example", false, "fixture@bücher.example"),
            ("other@bücher.example", true, "fixture@bücher.example"),
            ("fixture@bücher.example", true, "other@bücher.example"),
            ("fixture@bücher.example", true, null)
        })
        {
            var uid = Guid.NewGuid().ToString("N");
            host.ApplicantEmails[uid] = (email, verified);
            host.Providers[uid] = [new FirebaseLinkedProvider("microsoft.com", "fixture-subject", providerEmail)];
            await ExpectAcceptProblemAsync(client, host.SignInWithoutAppClaims(uid, "microsoft.com"), token, "email-check",
                HttpStatusCode.Forbidden, "invitation_email_not_verified");
        }
        Assert.Null((await LoadInvitationAsync(db, id)).CandidateFirebaseUid);
        Assert.Empty(host.Writes);

        const string verifiedUid = "verified-fixture";
        host.ApplicantEmails[verifiedUid] = ("fixture@bücher.example", true);
        host.Providers[verifiedUid] = [new FirebaseLinkedProvider("microsoft.com", "verified-subject", "fixture@bücher.example")];
        using var applied = await ApplyAsync(client, host.SignInWithoutAppClaims(verifiedUid, "microsoft.com"), token, "apply");
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(applied, HttpStatusCode.OK)).Status);
    }

    /// <summary>Password registration requires a live verified email and issues only the invited role.</summary>
    [SqlServerFact]
    public async Task PasswordRegistrationRequiresVerifiedInvitationAndBindsUid()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString()) { PasswordLoginEnabled = true };
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string uid = "password-fixture";
        const string email = "password-fixture@example.test";
        var candidate = host.SignInWithoutAppClaims(uid, "password", emailVerified: true);
        Assert.Equal("NotRegistered", (await GetRegistrationAsync(client, candidate)).Status);

        using var issuedResponse = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin.Token,
            key: "issue-password-invitation", body: new { email, initialRole = AppRoles.Writer });
        var issued = await ReadIssuedAsync(issuedResponse, HttpStatusCode.Created);
        var token = ReadToken(issued);
        host.ApplicantEmails[uid] = (email, false);
        await ExpectAcceptProblemAsync(client, candidate, token, "unverified", HttpStatusCode.Forbidden,
            "invitation_email_not_verified");
        host.ApplicantEmails[uid] = ("unrelated@example.test", true);
        await ExpectAcceptProblemAsync(client, candidate, token, "mismatch", HttpStatusCode.Forbidden,
            "invitation_email_not_verified");
        host.ApplicantEmails[uid] = (email, true);
        host.Disabled[uid] = true;
        await ExpectAcceptProblemAsync(client, candidate, token, "disabled", HttpStatusCode.Unauthorized,
            "authentication_required");
        host.Disabled[uid] = false;
        Assert.Null((await LoadInvitationAsync(db, issued.InvitationId)).CandidateFirebaseUid);
        Assert.Empty(host.Writes);

        host.Providers[uid] = [];
        using var response = await ApplyAsync(client, candidate, token, "accept-password-invitation");
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(response, HttpStatusCode.OK)).Status);
        var identity = await db.UserIdentities.AsNoTracking().SingleAsync(row => row.ExternalUserId == uid, Ct);
        Assert.Equal(Issuer, identity.Issuer);
        Assert.Equal(identity.UserId.ToString("D"), host.Claims[uid]["app_user_id"]);
        Assert.Equal(AppRoles.Writer, host.Claims[uid]["role"]);
        var invitation = await LoadInvitationAsync(db, issued.InvitationId);
        Assert.Equal("password", invitation.CandidateProvider);
        Assert.Equal(uid, invitation.CandidateProviderSubject);
    }

    /// <summary>取り消し・期限切れ・紐付け済みの UID と移行対象の変更・Firebase 障害を拒否する。</summary>
    [SqlServerFact]
    public async Task RegistrationRejectsUnavailableInvitationsAndBindings()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock };
        var admin = await host.SeedAsync(db, "fixture-admin");
        var legacy = await host.SeedAsync(db, "fixture-legacy", AppRoles.User, bound: false);
        await db.Users.Where(user => user.UserId == legacy.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(user => user.EntraObjectId, Guid.NewGuid()), Ct);
        using var client = CreateClient(host);
        var (targetId, targeted) = await IssueFixtureAsync(client, admin.Token, "fixture@example.test", legacy.Id);
        await db.UserIdentities.AddAsync(new UserIdentity
        {
            Issuer = Issuer, ExternalUserId = "fixture-already-linked", UserId = legacy.Id
        }, Ct);
        await db.SaveChangesAsync(Ct);
        host.ApplicantEmails["fixture-applicant"] = ("fixture@example.test", true);
        host.ApplicantEmails["fixture-admin"] = ("fixture@example.test", true);
        var candidate = host.SignInWithoutAppClaims("fixture-applicant");
        using var targetUnavailable = await SubmitInvitationAsync(client, candidate, targeted, "target-unavailable", null, []);
        await ExpectProblemAsync(targetUnavailable, HttpStatusCode.Conflict, "invitation_target_unavailable");

        var (id, active) = await IssueFixtureAsync(client, admin.Token, "fixture@example.test");
        await ExpectAcceptProblemAsync(client, admin.Token, active, "already-bound",
            HttpStatusCode.Conflict, "invitation_identity_bound");
        host.FailVerificationForUid = "fixture-applicant";
        await ExpectAcceptProblemAsync(client, candidate, active, "offline",
            HttpStatusCode.ServiceUnavailable, "authorization_unavailable");
        host.FailVerificationForUid = null;
        host.Disabled["fixture-applicant"] = true;
        using var disabled = await SendAsync(client, HttpMethod.Get, RegistrationPath, candidate);
        await ExpectProblemAsync(disabled, HttpStatusCode.Unauthorized, "authentication_required");
        host.Disabled.Clear();

        var row = await db.UserInvitations.AsNoTracking().SingleAsync(invitation => invitation.Id == id, Ct);
        using var revoked = await SendAsync(client, HttpMethod.Delete, $"{InvitationsPath}/{id}", admin.Token,
            key: "revoke-unclaimed", etag: InvitationETag(row));
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        await ExpectAcceptProblemAsync(client, candidate, active, "revoked", HttpStatusCode.Gone, "invitation_unavailable");

        var (_, expired) = await IssueFixtureAsync(client, admin.Token, "fixture@example.test");
        clock.Now += TimeSpan.FromHours(72);
        candidate = host.SignInWithoutAppClaims("fixture-applicant");
        await ExpectAcceptProblemAsync(client, candidate, expired, "expired", HttpStatusCode.Gone, "invitation_unavailable");
        Assert.False(await db.UserInvitations.AnyAsync(invitation => invitation.CandidateFirebaseUid != null, Ct));
        Assert.Equal(legacy.Id, await db.UserInvitations.Where(invitation => invitation.Id == targetId)
            .Select(invitation => invitation.TargetUserId).SingleAsync(Ct));
    }

    /// <summary>別接続の同時登録と再送は一度だけ確定し、監査失敗時はユーザーの作成も取り消す。</summary>
    [SqlServerFact]
    public async Task ParallelRegistrationClaimsOnceAndRollsBackWhenAuditFails()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, "fixture@example.test");
        host.ApplicantEmails["fixture-a"] = ("fixture@example.test", true);
        host.ApplicantEmails["fixture-b"] = ("fixture@example.test", true);
        var a = host.SignInWithoutAppClaims("fixture-a");
        var b = host.SignInWithoutAppClaims("fixture-b");
        host.SynchronizeTwoAuthorizations();
        var requestA = ApplyAsync(client, a, token, "same");
        var requestB = ApplyAsync(client, b, token, "same");
        using var responseA = await requestA;
        using var responseB = await requestB;
        var aWon = responseA.StatusCode == HttpStatusCode.OK;
        var winner = aWon ? a : b;
        await ReadRegistrationAsync(aWon ? responseA : responseB, HttpStatusCode.OK);
        await ExpectProblemAsync(aWon ? responseB : responseA, HttpStatusCode.Gone, "invitation_unavailable");
        Assert.Equal(id, (await GetRegistrationAsync(client, winner)).InvitationId);

        var (_, concurrentToken) = await IssueFixtureAsync(client, admin.Token, "concurrent@example.test");
        host.ApplicantEmails["fixture-concurrent"] = ("concurrent@example.test", true);
        var concurrentCandidate = host.SignInWithoutAppClaims("fixture-concurrent");
        host.SynchronizeTwoAuthorizations();
        var retryA = ApplyAsync(client, concurrentCandidate, concurrentToken, "same");
        var retryB = ApplyAsync(client, concurrentCandidate, concurrentToken, "same");
        using var replyA = await retryA;
        using var replyB = await retryB;
        var first = await ReadRegistrationAsync(replyA, HttpStatusCode.OK);
        var second = await ReadRegistrationAsync(replyB, HttpStatusCode.OK);
        Assert.Equal(first.InvitationId, second.InvitationId);
        Assert.Equal(2, await db.UserAuditLogs.CountAsync(row => row.Action == UserAuditActions.InvitationAccept &&
            row.IsOperationReceipt, Ct));

        var (rollbackId, rollbackToken) = await IssueFixtureAsync(client, admin.Token, "rollback@example.test");
        host.ApplicantEmails["fixture-rollback"] = ("rollback@example.test", true);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE UserAuditLogs ADD CONSTRAINT CK_Fixture_RegistrationAuditFailure
            CHECK (ActorFirebaseUid IS NULL OR ActorFirebaseUid <> N'fixture-rollback');
            """, Ct);
        await ExpectAcceptProblemAsync(client, host.SignInWithoutAppClaims("fixture-rollback"), rollbackToken, "rollback",
            HttpStatusCode.ServiceUnavailable, "database_unavailable");
        Assert.Null((await LoadInvitationAsync(db, rollbackId)).AcceptedAt);
        Assert.False(await db.Users.AnyAsync(user => user.Email == "rollback@example.test", Ct));
        Assert.False(await db.UserIdentities.AnyAsync(identity => identity.ExternalUserId == "fixture-rollback", Ct));
        Assert.Equal(2, host.Writes.Count);
    }

    /// <summary>別の招待と管理操作の排他を保持していても、独立した招待を受諾できる。</summary>
    [SqlServerFact]
    public async Task RegistrationDoesNotWaitForAnUnrelatedInvitationOrAdminLock()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        var (unrelatedId, _) = await IssueFixtureAsync(client, admin.Token, "unrelated@example.test");
        var (id, token) = await IssueFixtureAsync(client, admin.Token, "fixture@example.test");
        host.ApplicantEmails["fixture-applicant"] = ("fixture@example.test", true);

        await using var heldLocks = await db.Database.BeginTransactionAsync(Ct);
        var unrelatedResource = $"UserManager:Invitation:{unrelatedId:D}";
        await db.Database.ExecuteSqlAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'UserManager:AdminChanges',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
            IF @result < 0 THROW 51000, N'管理操作のテスト用ロックを取得できませんでした。', 1;
            EXEC @result = sys.sp_getapplock @Resource = {unrelatedResource},
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
            IF @result < 0 THROW 51000, N'招待のテスト用ロックを取得できませんでした。', 1;
            """, Ct);

        using var accepted = await ApplyAsync(client, host.SignInWithoutAppClaims("fixture-applicant"), token, "accept");
        var registered = await ReadRegistrationAsync(accepted, HttpStatusCode.OK);
        Assert.Equal(id, registered.InvitationId);
        Assert.Equal(UserStatuses.Active, registered.Status);
    }

    /// <summary>同じ招待の受諾と取消が競合しても、一方だけが確定する。</summary>
    [SqlServerFact]
    public async Task ConcurrentRegistrationAndRevocationCannotBothCommit()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        var (id, token) = await IssueFixtureAsync(client, admin.Token, "fixture@example.test");
        var invitation = await LoadInvitationAsync(db, id);
        host.ApplicantEmails["fixture-applicant"] = ("fixture@example.test", true);

        host.SynchronizeTwoAuthorizations();
        var accept = ApplyAsync(client, host.SignInWithoutAppClaims("fixture-applicant"), token, "accept");
        var revoke = SendAsync(client, HttpMethod.Delete, $"{InvitationsPath}/{id}", admin.Token,
            key: "revoke", etag: InvitationETag(invitation));

        using var accepted = await accept;
        using var revoked = await revoke;
        var stored = await LoadInvitationAsync(db, id);
        if (accepted.StatusCode == HttpStatusCode.OK)
        {
            await ExpectProblemAsync(revoked, HttpStatusCode.PreconditionFailed, "etag_mismatch");
            Assert.NotNull(stored.AcceptedAt);
            Assert.Null(stored.RevokedAt);
        }
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
            await ExpectProblemAsync(accepted, HttpStatusCode.Gone, "invitation_unavailable");
            Assert.Null(stored.AcceptedAt);
            Assert.NotNull(stored.RevokedAt);
        }
    }

    /// <summary>同じ正規化メールの招待を並行して受諾しても、ユーザーは一人だけ作成される。</summary>
    [SqlServerFact]
    public async Task ConcurrentRegistrationWithTheSameEmailCreatesOnlyOneUser()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string firstEmail = "fixture@example.test";
        const string secondEmail = "Fixture@example.test";
        var (_, firstToken) = await IssueFixtureAsync(client, admin.Token, firstEmail);
        var (_, secondToken) = await IssueFixtureAsync(client, admin.Token, secondEmail);
        host.ApplicantEmails["fixture-first"] = (firstEmail, true);
        host.ApplicantEmails["fixture-second"] = (secondEmail, true);

        host.SynchronizeTwoAuthorizations();
        var first = ApplyAsync(client, host.SignInWithoutAppClaims("fixture-first"), firstToken, "accept");
        var second = ApplyAsync(client, host.SignInWithoutAppClaims("fixture-second"), secondToken, "accept");
        using var firstResponse = await first;
        using var secondResponse = await second;

        var firstWon = firstResponse.StatusCode == HttpStatusCode.OK;
        await ReadRegistrationAsync(firstWon ? firstResponse : secondResponse, HttpStatusCode.OK);
        await ExpectProblemAsync(firstWon ? secondResponse : firstResponse, HttpStatusCode.Conflict, "invitation_email_in_use");
        Assert.Equal(1, await db.Users.CountAsync(user => user.NormalizedEmail == "FIXTURE@EXAMPLE.TEST", Ct));
        Assert.Equal(1, await db.UserInvitations.CountAsync(invitation => invitation.AcceptedAt != null, Ct));
        Assert.Single(host.Writes);
    }

    /// <summary>従来の承認待ちから登録でき、同期障害後の再送で同じユーザーを有効化する。</summary>
    [SqlServerFact]
    public async Task RegistrationCompletesExistingApplicationAndRetriesClaimsSync()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock, FailClaimsWrite = true };
        var admin = await host.SeedAsync(db, "fixture-admin");
        using var client = CreateClient(host);
        const string uid = "fixture-applicant";
        const string email = "fixture-applicant@example.test";
        host.ApplicantEmails[uid] = (email, true);
        var (id, token, _) = await SeedPendingInvitationAsync(db, client, admin.Token, uid, email);
        var bearer = host.SignInWithoutAppClaims(uid);
        using var missingName = await ApplyAsync(client, bearer, token, "accept", null);
        await ExpectProblemAsync(missingName, HttpStatusCode.BadRequest, "invalid_invitation_input");
        using var accepted = await ApplyAsync(client, bearer, token, "accept", "新しい名前");
        Assert.Equal(UserStatuses.PendingActivation, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
        var registered = await LoadInvitationAsync(db, id);
        Assert.NotNull(registered.AcceptedAt);
        Assert.Null(registered.VerificationChallengeHash);
        Assert.Equal("新しい名前", registered.CandidateUserName);

        var versionTwo = await ReviseInvitationTermsAsync(db);
        host.FailClaimsWrite = false;
        clock.Now += TimeSpan.FromHours(1);
        bearer = host.SignInWithoutAppClaims(uid);
        using var changed = await SubmitInvitationAsync(client, bearer, token, "accept", "新しい名前",
            [versionTwo, InitialInvitationActions[1]]);
        await ExpectProblemAsync(changed, HttpStatusCode.Conflict, "idempotency_key_reused");
        using var unconfirmed = await SubmitInvitationAsync(client, bearer, token, "accept", "新しい名前",
            [InitialInvitationActions[0] with { Confirmed = false }, InitialInvitationActions[1]]);
        await ExpectProblemAsync(unconfirmed, HttpStatusCode.Conflict, "idempotency_key_reused");
        Assert.Single(host.Writes);
        Assert.Equal(UserStatuses.PendingActivation, (await GetRegistrationAsync(client, bearer)).Status);

        using var replay = await ApplyAsync(client, bearer, token, "accept", "新しい名前");
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(replay, HttpStatusCode.OK)).Status);
        Assert.Equal(registered.AcceptedAt, (await LoadInvitationAsync(db, id)).AcceptedAt);
        var userId = await AssertSingleAcceptanceAsync(db, uid, email);
        Assert.Equal(userId.ToString("D"), host.Claims[uid]["app_user_id"]);
        Assert.Equal(2, host.Writes.Count);
    }

    /// <summary>手動メール確認の発行・失効・失敗上限・再発行・単回消費と、受付再送を確認する。</summary>
    [SqlServerFact]
    public async Task MailboxChallengeLocksExpiresRotatesAndIsConsumedOnlyOnce()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        using var logs = new InvitationLogCapture();
        var clock = new InvitationClock();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { Clock = clock, CapturedLogs = logs };
        var admin = await host.SeedAsync(db, "fixture-admin");
        var candidate = host.SignInWithoutAppClaims("fixture-applicant");
        using var client = CreateClient(host);
        var (id, _, challenge) = await SeedPendingInvitationAsync(db, client, admin.Token,
            "fixture-applicant", "fixture@example.test");
        var row = await LoadInvitationAsync(db, id);
        using var forbidden = await SendAsync(client, HttpMethod.Post, $"{InvitationsPath}/{id}/mailbox-challenge",
            candidate, key: "mailbox", etag: InvitationETag(row));
        await ExpectProblemAsync(forbidden, HttpStatusCode.Forbidden, "admin_required");
        var expired = await IssueMailboxAsync(client, admin.Token, row, "expired");
        Assert.True(expired is { Length: 22 } && expired != challenge);
        clock.Now += TimeSpan.FromMinutes(30);
        candidate = host.SignInWithoutAppClaims("fixture-applicant");
        var adminToken = host.SignToken(admin, AppRoles.Admin, version: 2);
        using var tooLate = await VerifyAsync(client, id, candidate, expired!, "late");
        await ExpectProblemAsync(tooLate, HttpStatusCode.Gone, "mailbox_challenge_expired");
        var mailbox = await IssueMailboxAsync(client, adminToken, await LoadInvitationAsync(db, id), "first-code");
        var wrong = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));

        using (var rejected = await VerifyAsync(client, id, candidate, wrong, "wrong"))
            await ExpectProblemAsync(rejected, HttpStatusCode.BadRequest, "mailbox_code_incorrect");
        using (var replay = await VerifyAsync(client, id, candidate, wrong, "wrong"))
            await ExpectProblemAsync(replay, HttpStatusCode.BadRequest, "mailbox_code_incorrect");
        Assert.Equal(1, (await LoadInvitationAsync(db, id)).MailboxFailedAttempts);
        foreach (var i in Enumerable.Range(1, 2))
        {
            using var rejected = await VerifyAsync(client, id, candidate, wrong, $"fail-{i}");
            await ExpectProblemAsync(rejected, HttpStatusCode.BadRequest, "mailbox_code_incorrect");
        }
        using (var rateLimited = await VerifyAsync(client, id, candidate, wrong, "rate-limited"))
            await ExpectProblemAsync(rateLimited, HttpStatusCode.TooManyRequests, "invitation_rate_limited");

        // 別ホストでレート制限の窓を分けても、DB の失敗回数は引き継ぐ。
        await using var secondHost = new ApiHost(db.Database.GetConnectionString()) { Clock = clock };
        using var secondClient = CreateClient(secondHost);
        var secondCandidate = secondHost.SignInWithoutAppClaims("fixture-applicant");
        foreach (var i in Enumerable.Range(3, 2))
        {
            using var rejected = await VerifyAsync(secondClient, id, secondCandidate, wrong, $"fail-{i}");
            await ExpectProblemAsync(rejected, HttpStatusCode.BadRequest, "mailbox_code_incorrect");
        }
        using (var locked = await VerifyAsync(secondClient, id, secondCandidate, mailbox!, "locked"))
            await ExpectProblemAsync(locked, HttpStatusCode.Gone, "mailbox_challenge_locked");
        var lockedRow = await LoadInvitationAsync(db, id);
        Assert.Equal(5, lockedRow.MailboxFailedAttempts);
        Assert.True(lockedRow.MailboxChallengeHash!.AsSpan().SequenceEqual(HashCode(mailbox!)));
        var newCode = await IssueMailboxAsync(client, adminToken, lockedRow, "reissue");
        Assert.True(newCode != mailbox);
        Assert.Null(await IssueMailboxAsync(client, adminToken, lockedRow, "reissue"));

        using var old = await VerifyAsync(secondClient, id, secondCandidate, mailbox!, "old-code");
        await ExpectProblemAsync(old, HttpStatusCode.BadRequest, "mailbox_code_incorrect");
        using var verified = await VerifyAsync(secondClient, id, secondCandidate, newCode!, "verified");
        var verifiedState = await ReadRegistrationAsync(verified, HttpStatusCode.OK);
        Assert.True(verifiedState.MailboxVerified);
        Assert.Equal(UserStatuses.PendingApproval, verifiedState.Status);
        Assert.True((await GetRegistrationAsync(secondClient, secondCandidate)).MailboxVerified);

        await using var thirdHost = new ApiHost(db.Database.GetConnectionString()) { Clock = clock };
        using var thirdClient = CreateClient(thirdHost);
        var thirdCandidate = thirdHost.SignInWithoutAppClaims("fixture-applicant");
        using var verifyReplay = await VerifyAsync(thirdClient, id, thirdCandidate, newCode!, "verified");
        Assert.True((await ReadRegistrationAsync(verifyReplay, HttpStatusCode.OK)).MailboxVerified);
        using var consumed = await VerifyAsync(thirdClient, id, thirdCandidate, newCode!, "consumed");
        await ExpectProblemAsync(consumed, HttpStatusCode.Conflict, "mailbox_challenge_unavailable");
        var stored = await LoadInvitationAsync(db, id);
        Assert.Null(stored.MailboxChallengeHash);
        Assert.Equal("MailboxChallengeConfirmed", stored.VerificationMethod);
        Assert.True(stored.VerificationChallengeHash!.AsSpan().SequenceEqual(HashCode(challenge)));
        var leakedMailboxSecret = logs.Messages.Any(message => message.Contains(expired!) ||
            message.Contains(mailbox!) || message.Contains(newCode!));
        Assert.False(leakedMailboxSecret);
        Assert.Null(stored.AcceptedAt);
        Assert.Empty(host.Writes);
        Assert.Empty(secondHost.Writes);
        Assert.Empty(thirdHost.Writes);
    }

    /// <summary>Firebase 構成でも明示的な有効化なしに事前確認・受諾・状態参照を公開しない。</summary>
    [SqlServerFact]
    public async Task RegistrationEndpointsAreDisabledByDefault()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { InvitationRegistrationEnabled = false };
        using var client = CreateClient(host);
        using var response = await SendAsync(client, HttpMethod.Get, RegistrationPath);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var accept = await SendAsync(client, HttpMethod.Post, AcceptPath);
        Assert.Equal(HttpStatusCode.NotFound, accept.StatusCode);
        using var preview = await SendAsync(client, HttpMethod.Post, PreviewPath);
        Assert.Equal(HttpStatusCode.NotFound, preview.StatusCode);
    }

    private static async Task<(Guid Id, string Token)> IssueFixtureAsync(HttpClient client, string admin, string email,
        Guid? targetUserId = null)
    {
        using var response = await SendAsync(client, HttpMethod.Post, InvitationsPath, admin,
            key: Guid.NewGuid().ToString("N"), body: new { email, targetUserId, initialRole = AppRoles.Admin });
        var issued = await ReadIssuedAsync(response, HttpStatusCode.Created);
        return (issued.InvitationId, ReadToken(issued));
    }

    private static async Task<(Guid Id, string Token, string Challenge)> SeedPendingInvitationAsync(
        UserDbContext db, HttpClient client, string admin, string uid, string email, Guid? target = null)
    {
        var (id, token) = await IssueFixtureAsync(client, admin, email, target);
        var invitation = await LoadInvitationAsync(db, id);
        var challenge = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var claim = new InvitationClaim(Issuer, uid, "google.com", "subject-" + uid,
            HashCode(challenge), invitation.CreatedAt, invitation.CreatedAt.AddMinutes(30))
        {
            UserName = "Fixture",
            EmailMatches = email == uid + "@example.test"
        };
        Assert.True(await new UserInvitationRepository(db).TryClaimAsync(id, invitation.RowVersion, claim, Ct));
        return (id, token, challenge);
    }

    private static async Task<string?> IssueMailboxAsync(HttpClient client, string admin, UserInvitation invitation, string key)
    {
        using var response = await SendAsync(client, HttpMethod.Post, $"{InvitationsPath}/{invitation.Id}/mailbox-challenge",
            admin, key: key, etag: InvitationETag(invitation));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<InvitationMailboxChallengeDto>(Ct))!.Code;
    }

    private static Task<UserInvitation> LoadInvitationAsync(UserDbContext db, Guid id) =>
        db.UserInvitations.AsNoTracking().SingleAsync(invitation => invitation.Id == id, Ct);

    private static async Task<DocumentActionSubmissionDto> ReviseInvitationTermsAsync(UserDbContext db)
    {
        var effectiveAt = DateTime.UtcNow.Date;
        db.DocumentVersions.Add(new DocumentVersion
        {
            Kind = "Terms", Version = 2, Body = "本文", Changes = "改定",
            PublishedAt = effectiveAt, EffectiveAt = effectiveAt, RequiresAction = true
        });
        await db.SaveChangesAsync(Ct);
        return new("Terms", 2, "Agree", true);
    }

    private static async Task<Guid> AssertSingleAcceptanceAsync(UserDbContext db, string uid, string email)
    {
        var userId = await db.Users.Where(user => user.Email == email).Select(user => user.UserId).SingleAsync(Ct);
        var binding = await db.UserIdentities.AsNoTracking().SingleAsync(row => row.ExternalUserId == uid, Ct);
        Assert.Equal(userId, binding.UserId);
        Assert.Equal(1, await db.UserInvitations.CountAsync(row => row.CandidateFirebaseUid == uid && row.AcceptedAt != null, Ct));
        Assert.Equal(1, await db.UserAuditLogs.CountAsync(row =>
            row.Action == UserAuditActions.InvitationAccept && row.IsOperationReceipt && row.ActorFirebaseUid == uid, Ct));
        var history = await db.DocumentActions.Where(row => row.UserId == userId).OrderByDescending(row => row.Kind)
            .Select(row => new DocumentActionSubmissionDto(row.Kind, row.Version, row.Action, true)).ToArrayAsync(Ct);
        Assert.Equal(InitialInvitationActions, history);
        return userId;
    }

    private static async Task AssertRegistrationNotCommittedAsync(UserDbContext db, Guid invitationId, Guid existingUserId)
    {
        var invitation = await LoadInvitationAsync(db, invitationId);
        Assert.Null(invitation.AcceptedAt);
        Assert.Null(invitation.CandidateFirebaseUid);
        Assert.False(await db.Users.AnyAsync(user => user.UserId != existingUserId, Ct));
        Assert.False(await db.UserIdentities.AnyAsync(identity => identity.UserId != existingUserId, Ct));
        Assert.False(await db.ClaimsSyncStates.AnyAsync(state => state.UserId != existingUserId, Ct));
        Assert.False(await db.DocumentActions.AnyAsync(Ct));
        Assert.False(await db.UserAuditLogs.AnyAsync(row => row.Action == UserAuditActions.InvitationAccept &&
            row.IsOperationReceipt, Ct));
    }

    private static Task<HttpResponseMessage> ApplyAsync(HttpClient client, string bearer, string token, string key,
        string? userName = "Fixture") =>
        SubmitInvitationAsync(client, bearer, token, key, userName, InitialInvitationActions);

    private static Task<HttpResponseMessage> SubmitInvitationAsync(HttpClient client, string bearer, string token, string key,
        string? userName, IReadOnlyList<DocumentActionSubmissionDto?>? actions) =>
        SendAsync(client, HttpMethod.Post, AcceptPath, bearer, key: key, body: new { token, userName, actions });

    private static async Task ExpectAcceptProblemAsync(HttpClient client, string bearer, string token, string key,
        HttpStatusCode status, string code)
    {
        using var response = await ApplyAsync(client, bearer, token, key);
        await ExpectProblemAsync(response, status, code);
    }

    private static Task<HttpResponseMessage> VerifyAsync(HttpClient client, Guid id, string bearer, string code, string key) =>
        SendAsync(client, HttpMethod.Post, $"/api/v1/invitations/{id}/verify", bearer, key: key, body: new { code });

    private static async Task<InvitationRegistrationDto> GetRegistrationAsync(HttpClient client, string bearer)
    {
        using var response = await SendAsync(client, HttpMethod.Get, RegistrationPath, bearer);
        var dto = await ReadRegistrationAsync(response, HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("challenge", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("firebaseUid", body, StringComparison.OrdinalIgnoreCase);
        return dto;
    }

    private static async Task<InvitationRegistrationDto> ReadRegistrationAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<InvitationRegistrationDto>(Ct))!;
    }

    private static byte[] HashCode(string code) => SHA256.HashData(Encoding.ASCII.GetBytes(code));
}
