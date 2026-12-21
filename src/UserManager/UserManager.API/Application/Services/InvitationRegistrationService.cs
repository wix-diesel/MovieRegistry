using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>招待された本人の登録と利用状態の確認を扱う。</summary>
public sealed class InvitationRegistrationService(UserDbContext db, IUserInvitationRepository invitations,
    InvitationActivationService activation, UserManagementUnitOfWork unitOfWork, IFirebaseUserAdmin firebase,
    IClaimsSyncService claimsSync, TimeProvider clock, DocumentStatusService documentStatus,
    DocumentActionService documentActions)
{
    /// <summary>本人の招待を読み取り、初回設定に必要な文書操作を判定する。</summary>
    public Task<Result<InvitationPreviewDto>> PreviewAsync(ClaimsPrincipal principal, string? bearer,
        InvitationPreviewRequestDto input, CancellationToken ct)
    {
        if (!InvitationChallenge.IsCanonical(input.Token, 32))
            return Task.FromResult(Deny<InvitationPreviewDto>("invalid_invitation_input", FirebaseAdminUserErrorKind.Validation));

        var tokenHash = InvitationChallenge.Hash(input.Token!);
        return WithApplicantAsync<InvitationPreviewDto>(principal, bearer, null, async (actor, verified) =>
        {
            var provider = FindApplicantProvider(ReadSignInProvider(principal), verified);
            if (provider is null)
                return Deny<InvitationPreviewDto>("invitation_provider_mismatch", FirebaseAdminUserErrorKind.Forbidden);

            var invitation = await db.UserInvitations.AsNoTracking().SingleOrDefaultAsync(row => row.TokenHash == tokenHash, ct);
            if (invitation is null)
                return Deny<InvitationPreviewDto>("invitation_not_found", FirebaseAdminUserErrorKind.NotFound);

            if (IsUnavailable(invitation, actor, clock.GetUtcNow().UtcDateTime) ||
                invitation.AcceptedAt is not null || invitation.ApprovedAt is not null)
                return Deny<InvitationPreviewDto>("invitation_unavailable", FirebaseAdminUserErrorKind.Gone);

            if (CheckInvitee(invitation, actor, provider, GetVerifiedEmail(provider, verified)) is { } error)
                return Result.FromException<InvitationPreviewDto>(error);

            if (invitation.TargetUserId is { } target &&
                !await FirebaseAdminInvitationService.IsMigrationTargetAsync(db, target, ct))
                return Deny<InvitationPreviewDto>("invitation_target_unavailable", FirebaseAdminUserErrorKind.Conflict);

            var status = await documentStatus.GetAsync(invitation.TargetUserId, ct);
            if (!status.IsSuccessful || status.Value.Terms.Status == DocumentActionStatus.Unavailable ||
                status.Value.Privacy.Status == DocumentActionStatus.Unavailable)
                return Deny<InvitationPreviewDto>("document_status_unavailable", FirebaseAdminUserErrorKind.Unavailable);

            return Result.FromValue(new InvitationPreviewDto(invitation.TargetUserId is null ? "New" : "Migration",
                DocumentStatusService.GetRequiredActions(status.Value)));
        }, ct);
    }

    /// <summary>招待先と一致する確認済みアカウントを登録し、確定後に権限を同期する。</summary>
    public Task<Result<InvitationRegistrationDto>> AcceptAsync(ClaimsPrincipal principal, string? bearer,
        InvitationAcceptDto input, string operationId, CancellationToken ct)
    {
        var userName = input.UserName?.Trim();
        if (!InvitationChallenge.IsCanonical(input.Token, 32) || (userName is not null && !IsValidName(userName)))
            return Task.FromResult(Deny("invalid_invitation_input", FirebaseAdminUserErrorKind.Validation));

        var tokenHash = InvitationChallenge.Hash(input.Token!);
        var actions = input.Actions?.OrderByDescending(action => action?.Kind, StringComparer.Ordinal).ToArray();
        var requestHash = HashInput(new { tokenHash, userName, actions });
        return WithApplicantAsync(principal, bearer, UserAuditActions.InvitationAccept,
            async (actor, verified) =>
            {
                var provider = FindApplicantProvider(ReadSignInProvider(principal), verified);
                if (provider is null)
                {
                    var denied = Deny("invitation_provider_mismatch", FirebaseAdminUserErrorKind.Forbidden);
                    await SaveRejectionAsync(actor, UserAuditActions.InvitationAccept, denied, ct);
                    return denied;
                }

                var verifiedEmail = GetVerifiedEmail(provider, verified);
                var result = await WriteAsync(actor, UserAuditActions.InvitationAccept, operationId, requestHash,
                    receipt => AcceptCoreAsync(actor, provider, verifiedEmail, tokenHash,
                        userName, actions, receipt, ct), ct,
                    receipt => MatchesLegacyAcceptanceAsync(actor, receipt, tokenHash, userName, actions, ct));
                if (!result.IsSuccessful || result.Value.Status != UserStatuses.PendingActivation)
                    return result;

                var binding = await FindBindingAsync(actor, ct);
                if (binding is not { RevokedAt: null })
                    return Deny("invitation_identity_bound", FirebaseAdminUserErrorKind.Conflict);

                await claimsSync.SyncAsync(binding.UserId, ct: ct);
                return Result.FromValue(new InvitationRegistrationDto
                {
                    Status = await ReadUserStatusAsync(binding.UserId, ct),
                    InvitationId = result.Value.InvitationId
                });
            }, ct);
    }

    /// <summary>本人の手動メール確認コードを照合し、失敗回数を原子的に記録する。</summary>
    public Task<Result<InvitationRegistrationDto>> VerifyAsync(ClaimsPrincipal principal, string? bearer, Guid id,
        InvitationVerifyDto input, string operationId, CancellationToken ct)
    {
        if (!InvitationChallenge.IsCanonical(input.Code, 16))
            return Task.FromResult(Deny("invalid_mailbox_code", FirebaseAdminUserErrorKind.Validation));

        var codeHash = InvitationChallenge.Hash(input.Code!);
        return WithApplicantAsync(principal, bearer, UserAuditActions.InvitationVerify, (actor, _) =>
            WriteAsync(actor, UserAuditActions.InvitationVerify, operationId, HashInput(new { id, codeHash }),
                receipt => VerifyCoreAsync(actor, id, codeHash, receipt, ct), ct), ct);
    }

    /// <summary>クレームのロールに関係なく、本人の紐付けまたは申請の進行状態を返す。</summary>
    public Task<Result<InvitationRegistrationDto>> GetAsync(ClaimsPrincipal principal, string? bearer, CancellationToken ct) =>
        WithApplicantAsync(principal, bearer, null, async (actor, _) =>
        {
            var binding = await FindBindingAsync(actor, ct);
            var now = clock.GetUtcNow().UtcDateTime;
            var own = OwnInvitations(actor);
            if (binding is { RevokedAt: null })
            {
                var registration = await ReadUserStatusAsync(binding.UserId, ct);
                var completed = await own.Where(invitation => invitation.AcceptedAt != null)
                    .OrderByDescending(invitation => invitation.AcceptedAt).ThenBy(invitation => invitation.Id)
                    .FirstOrDefaultAsync(ct);
                return Result.FromValue(new InvitationRegistrationDto { Status = registration, InvitationId = completed?.Id });
            }

            var current = await own.OrderByDescending(invitation => invitation.RevokedAt == null &&
                    (invitation.ExpiresAt > now || invitation.AcceptedAt != null))
                .ThenByDescending(invitation => invitation.ClaimedAt).ThenBy(invitation => invitation.Id)
                .FirstOrDefaultAsync(ct);
            return Result.FromValue(current is null
                ? new InvitationRegistrationDto { Status = "NotRegistered" }
                : ToDto(current, now));
        }, ct);

    private async Task<Decision> AcceptCoreAsync(Applicant actor, FirebaseLinkedProvider provider, string? verifiedEmail,
        byte[] tokenHash, string? userName, IReadOnlyList<DocumentActionSubmissionDto?>? actions,
        UserAuditLog? receipt, CancellationToken ct)
    {
        var id = await db.UserInvitations.Where(row => row.TokenHash == tokenHash)
            .Select(row => (Guid?)row.Id).SingleOrDefaultAsync(ct);
        var invitation = id is { } invitationId ? await GetInvitationForWriteAsync(invitationId, ct) : null;
        if (invitation is null)
            return new(Deny("invitation_not_found", FirebaseAdminUserErrorKind.NotFound));

        var now = clock.GetUtcNow().UtcDateTime;
        var completed = invitation.AcceptedAt is not null || invitation.ApprovedAt is not null;
        if (IsUnavailable(invitation, actor, now) || (completed && !IsOwner(invitation, actor)))
            return new(Deny("invitation_unavailable", FirebaseAdminUserErrorKind.Gone));

        if (!completed && receipt is null && CheckInvitee(invitation, actor, provider, verifiedEmail) is { } error)
            return new(Result.FromException<InvitationRegistrationDto>(error), invitation.Id);

        if (invitation.TargetUserId is not null && userName is not null)
            return new(Deny("invalid_invitation_input", FirebaseAdminUserErrorKind.Validation), invitation.Id);

        if (completed || receipt is not null)
            return new(Result.FromValue(ToDto(invitation, now)));

        if (await OwnInvitations(actor).AnyAsync(other => other.Id != invitation.Id && other.RevokedAt == null &&
            other.ExpiresAt > now && other.AcceptedAt == null, ct))
            return new(Deny("invitation_already_pending", FirebaseAdminUserErrorKind.Conflict), invitation.Id);

        var activated = await activation.StageAsync(invitation, actor.Issuer, actor.Uid, userName,
            InvitationChallenge.VerifiedProviderEmail, now, ct);
        if (!activated.IsSuccessful)
            return new(Result.FromException<InvitationRegistrationDto>(activated.Error!), invitation.Id);

        var recorded = await documentActions.StageAsync(activated.Value.UserId, actions, "Registration", ct);
        if (!recorded.IsSuccessful)
        {
            var denied = recorded.Error is FirebaseAdminUserError documentError
                ? Result.FromException<InvitationRegistrationDto>(documentError)
                : Deny("document_actions_unavailable", FirebaseAdminUserErrorKind.Unavailable);
            return new(denied, Rollback: true);
        }

        invitation.CandidateIssuer = actor.Issuer;
        invitation.CandidateFirebaseUid = actor.Uid;
        invitation.CandidateProvider = provider.Provider;
        invitation.CandidateProviderSubject = provider.Subject;
        invitation.CandidateEmailMatches = true;
        if (userName is not null)
            invitation.CandidateUserName = userName;
        invitation.ClaimedAt ??= now;
        return new(Result.FromValue(ToDto(invitation, now)), invitation.Id, SaveReceipt: true);
    }

    private async Task<Decision> VerifyCoreAsync(Applicant actor, Guid id, byte[] codeHash, UserAuditLog? receipt,
        CancellationToken ct)
    {
        var invitation = await GetInvitationForWriteAsync(id, ct);
        if (invitation is null || !IsOwner(invitation, actor))
            return new(Deny("invitation_not_found", FirebaseAdminUserErrorKind.NotFound));

        var now = clock.GetUtcNow().UtcDateTime;
        if (invitation.RevokedAt is not null || invitation.ExpiresAt <= now)
            return new(Deny("invitation_unavailable", FirebaseAdminUserErrorKind.Gone), id);
        if (invitation.AcceptedAt is not null || invitation.ApprovedAt is not null)
            return new(Deny("invitation_already_accepted", FirebaseAdminUserErrorKind.Conflict), id);
        if (receipt is not null)
            return new(receipt.Result == UserAuditResults.Success ? Result.FromValue(ToDto(invitation, now))
                : Deny("mailbox_code_incorrect", FirebaseAdminUserErrorKind.Validation));

        if (invitation.MailboxFailedAttempts >= InvitationChallenge.MaximumFailures)
            return new(Deny("mailbox_challenge_locked", FirebaseAdminUserErrorKind.Gone), id);
        if (invitation.MailboxExpiresAt is { } expiry && expiry <= now)
            return new(Deny("mailbox_challenge_expired", FirebaseAdminUserErrorKind.Gone), id);
        if (invitation.MailboxChallengeHash is not { } expected)
            return new(Deny("mailbox_challenge_unavailable", FirebaseAdminUserErrorKind.Conflict), id);

        if (!CryptographicOperations.FixedTimeEquals(expected, codeHash))
        {
            invitation.MailboxFailedAttempts++;
            return new(Deny("mailbox_code_incorrect", FirebaseAdminUserErrorKind.Validation), id, SaveReceipt: true);
        }

        invitation.MailboxChallengeHash = null;
        invitation.VerificationMethod = InvitationChallenge.MailboxConfirmed;
        invitation.VerifiedAt = now;
        return new(Result.FromValue(ToDto(invitation, now)), id, SaveReceipt: true);
    }

    private async Task<UserInvitation?> GetInvitationForWriteAsync(Guid id, CancellationToken ct)
    {
        await unitOfWork.LockInvitationAsync(id, ct);
        return await invitations.GetAsync(id, ct);
    }

    private async Task<Result<T>> WithApplicantAsync<T>(ClaimsPrincipal principal, string? bearer,
        string? action, Func<Applicant, FirebaseVerifiedIdentity, Task<Result<T>>> operation,
        CancellationToken ct)
    {
        var identity = principal.Identities.SingleOrDefault(identity =>
            identity.IsAuthenticated && identity.AuthenticationType == FirebaseHumanDefaults.AuthenticationScheme);
        var uid = identity?.FindFirst("sub")?.Value;
        var issuer = identity?.FindFirst("iss")?.Value;
        if (uid is not { Length: > 0 and <= 128 } || uid != uid.Trim() || issuer is not { Length: > 0 and <= 256 } ||
            string.IsNullOrWhiteSpace(bearer))
            return Deny<T>("authentication_required", FirebaseAdminUserErrorKind.Unauthorized);

        var actor = new Applicant(issuer, uid);
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(5));
            var verified = await firebase.VerifyIdTokenAsync(bearer, budget.Token);
            if (verified.IsSuccessful && verified.Value.Uid == uid)
                return await operation(actor, verified.Value);

            var error = verified.IsSuccessful || verified.Error is FirebaseAdminOperationException
                { Failure: FirebaseAdminFailure.InvalidToken or FirebaseAdminFailure.TokenRevoked or
                    FirebaseAdminFailure.UserDisabled or FirebaseAdminFailure.UserNotFound or FirebaseAdminFailure.InvalidArgument }
                ? Deny("authentication_required", FirebaseAdminUserErrorKind.Unauthorized)
                : Deny("authorization_unavailable", FirebaseAdminUserErrorKind.Unavailable);
            if (action is not null)
                await SaveRejectionAsync(actor, action, error, ct);
            return Result.FromException<T>(error.Error!);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Deny<T>("authorization_unavailable", FirebaseAdminUserErrorKind.Unavailable);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return Deny<T>("database_unavailable", FirebaseAdminUserErrorKind.Unavailable);
        }
    }

    private async Task<Result<InvitationRegistrationDto>> WriteAsync(Applicant actor, string action, string operationId,
        byte[] requestHash, Func<UserAuditLog?, Task<Decision>> stage, CancellationToken ct,
        Func<UserAuditLog, Task<bool>>? matchesLegacyReceipt = null)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var write = await unitOfWork.ExecuteInvitationRegistrationAsync(actor.Issuer, actor.Uid, async () =>
            {
                var receipt = await db.UserAuditLogs.AsNoTracking().SingleOrDefaultAsync(log =>
                    log.IsOperationReceipt && log.ActorIdKind == UserAuditIdKinds.FirebaseUid &&
                    log.ActorFirebaseIssuer == actor.Issuer && log.ActorFirebaseUid == actor.Uid &&
                    log.Action == action && log.OperationId == operationId, ct);
                var decision = receipt is not null &&
                    !CryptographicOperations.FixedTimeEquals(receipt.RequestHash!, requestHash) &&
                    (matchesLegacyReceipt is null || !await matchesLegacyReceipt(receipt))
                    ? new Decision(Deny("idempotency_key_reused", FirebaseAdminUserErrorKind.Conflict))
                    : await stage(receipt);
                // 文書操作が拒否された場合は、ユーザー作成と既存ユーザーへの紐付けも取り消す。
                if (decision.Rollback)
                    return Result.FromException<Decision>(decision.Result.Error!);

                if (decision.SaveReceipt || (!decision.Result.IsSuccessful && receipt is null))
                    db.UserAuditLogs.Add(Audit(actor, action, decision, operationId, requestHash));

                return Result.FromValue(decision);
            }, ct);
            if (write.IsSuccessful)
                return write.Value.Result;
            if (write.Error is not DbUpdateConcurrencyException)
                return Result.FromException<InvitationRegistrationDto>(write.Error!);
        }
        return Deny("invitation_state_changed", FirebaseAdminUserErrorKind.Conflict);
    }

    private async Task<bool> MatchesLegacyAcceptanceAsync(Applicant actor, UserAuditLog receipt, byte[] tokenHash,
        string? userName, DocumentActionSubmissionDto?[]? actions, CancellationToken ct)
    {
        if (!CryptographicOperations.FixedTimeEquals(receipt.RequestHash!, HashInput(new { tokenHash, userName })))
            return false;

        // 旧形式の受付では、登録時の操作を本人の履歴から一意に特定できる場合に限り照合する。
        var binding = await FindBindingAsync(actor, ct);
        if (binding is null || await db.UserIdentities.AnyAsync(identity => identity.UserId == binding.UserId &&
                identity.IdentityProvider == "Firebase" && identity.Id != binding.Id, ct))
            return false;

        var recorded = await db.DocumentActions.AsNoTracking()
            .Where(action => action.UserId == binding.UserId && action.Source == "Registration")
            .OrderByDescending(action => action.Kind)
            .Select(action => new DocumentActionSubmissionDto(action.Kind, action.Version, action.Action, true))
            .ToListAsync(ct);
        return actions is null ? recorded.Count == 0 : actions.SequenceEqual(recorded);
    }

    private Task SaveRejectionAsync(Applicant actor, string action, Result<InvitationRegistrationDto> result, CancellationToken ct)
    {
        db.UserAuditLogs.Add(Audit(actor, action, new Decision(result), null, null));
        return db.SaveChangesAsync(ct);
    }

    private UserAuditLog Audit(Applicant actor, string action, Decision decision, string? operationId, byte[]? requestHash) =>
        new()
        {
            ActorIdKind = UserAuditIdKinds.FirebaseUid, ActorFirebaseIssuer = actor.Issuer, ActorFirebaseUid = actor.Uid,
            TargetIdKind = UserAuditIdKinds.InvitationId, TargetUserId = decision.InvitationId ?? Guid.Empty,
            Action = action, Result = decision.Result.IsSuccessful ? UserAuditResults.Success : UserAuditResults.Failure,
            VerificationMethod = action == UserAuditActions.InvitationAccept && decision.SaveReceipt
                ? InvitationChallenge.VerifiedProviderEmail : null,
            Detail = (decision.Result.Error as FirebaseAdminUserError)?.Code,
            IsOperationReceipt = decision.SaveReceipt, OperationId = decision.SaveReceipt ? operationId : null,
            RequestHash = decision.SaveReceipt ? requestHash : null,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };

    private Task<UserIdentity?> FindBindingAsync(Applicant actor, CancellationToken ct) =>
        db.UserIdentities.AsNoTracking().SingleOrDefaultAsync(binding => binding.IdentityProvider == "Firebase" &&
            binding.Issuer == actor.Issuer && binding.ExternalUserId == actor.Uid &&
            EF.Functions.DataLength(binding.ExternalUserId) == actor.Uid.Length * 2, ct);

    private Task<string> ReadUserStatusAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(user => user.UserId == userId)
            .Select(user => user.Status == UserStatuses.Active && !db.ClaimsSyncStates.Any(sync =>
                sync.UserId == user.UserId && sync.Status == ClaimsSyncStatuses.Synced &&
                sync.SyncedVersion == sync.DesiredVersion && sync.PendingActions == ClaimsSyncActions.None)
                ? UserStatuses.PendingActivation : user.Status).SingleAsync(ct);

    private IQueryable<UserInvitation> OwnInvitations(Applicant actor) =>
        db.UserInvitations.AsNoTracking().Where(invitation => invitation.CandidateIssuer == actor.Issuer &&
            invitation.CandidateFirebaseUid == actor.Uid &&
            EF.Functions.DataLength(invitation.CandidateFirebaseUid) == actor.Uid.Length * 2);

    private static bool IsOwner(UserInvitation invitation, Applicant actor) =>
        invitation.CandidateIssuer == actor.Issuer && invitation.CandidateFirebaseUid == actor.Uid;

    private static bool IsUnavailable(UserInvitation invitation, Applicant actor, DateTime now) =>
        invitation.RevokedAt is not null || (invitation.CandidateFirebaseUid is not null && !IsOwner(invitation, actor)) ||
        (invitation.AcceptedAt is null && invitation.ExpiresAt <= now);

    private static FirebaseAdminUserError? CheckInvitee(UserInvitation invitation, Applicant actor,
        FirebaseLinkedProvider provider, string? verifiedEmail)
    {
        if (IsOwner(invitation, actor) && (invitation.CandidateProvider != provider.Provider ||
            invitation.CandidateProviderSubject != provider.Subject))
            return new(FirebaseAdminUserErrorKind.Forbidden, "invitation_provider_mismatch");

        return verifiedEmail == invitation.Email ? null
            : new(FirebaseAdminUserErrorKind.Forbidden, "invitation_email_not_verified");
    }

    private static string? GetVerifiedEmail(FirebaseLinkedProvider provider, FirebaseVerifiedIdentity verified)
    {
        var providerEmail = FirebaseAdminInvitationService.NormalizeEmail(provider.Email);
        var firebaseEmail = FirebaseAdminInvitationService.NormalizeEmail(verified.Email);
        return verified.EmailVerified && providerEmail == firebaseEmail ? providerEmail : null;
    }

    private static FirebaseLinkedProvider? FindApplicantProvider(string? providerId, FirebaseVerifiedIdentity verified)
    {
        if (providerId == "password")
            return new FirebaseLinkedProvider("password", verified.Uid, verified.Email);

        if (providerId is not ("google.com" or "microsoft.com"))
            return null;

        var providers = verified.Providers.Where(provider => provider.Provider == providerId).Take(2).ToArray();
        return providers.Length == 1 && !string.IsNullOrWhiteSpace(providers[0].Subject) &&
            providers[0].Subject.Length <= 256 ? providers[0] : null;
    }

    private static string? ReadSignInProvider(ClaimsPrincipal principal)
    {
        if (principal.FindFirst("firebase")?.Value is not { } claim)
            return null;
        // FirebaseHuman は署名検証時に JSON 構造と許可済みプロバイダーを確認済み。
        using var document = JsonDocument.Parse(claim);
        return document.RootElement.GetProperty("sign_in_provider").GetString();
    }

    private static bool IsValidName(string? name) => name is { Length: > 0 and <= 100 } && !name.Any(char.IsControl);

    private static InvitationRegistrationDto ToDto(UserInvitation invitation, DateTime now)
    {
        var status = invitation.RevokedAt is not null ? "Revoked"
            : invitation.AcceptedAt is not null || invitation.ApprovedAt is not null ? UserStatuses.PendingActivation
            : invitation.ExpiresAt <= now ? "Expired" : UserStatuses.PendingApproval;
        return new InvitationRegistrationDto
        {
            InvitationId = invitation.Id,
            Status = status,
            VerificationExpiresAt = status == UserStatuses.PendingApproval && invitation.VerificationExpiresAt is { } expiry
                ? DateTime.SpecifyKind(expiry, DateTimeKind.Utc) : null,
            MailboxVerified = status == UserStatuses.PendingApproval && invitation.VerificationMethod == InvitationChallenge.MailboxConfirmed &&
                invitation.VerifiedAt is not null && invitation.MailboxExpiresAt > now
        };
    }

    private static Result<InvitationRegistrationDto> Deny(string code, FirebaseAdminUserErrorKind kind) =>
        Deny<InvitationRegistrationDto>(code, kind);

    private static Result<T> Deny<T>(string code, FirebaseAdminUserErrorKind kind) =>
        Result.FromException<T>(new FirebaseAdminUserError(kind, code));

    private static byte[] HashInput<T>(T input) => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input));

    private sealed record Applicant(string Issuer, string Uid);
    private sealed record Decision(Result<InvitationRegistrationDto> Result, Guid? InvitationId = null,
        bool SaveReceipt = false, bool Rollback = false);
}
