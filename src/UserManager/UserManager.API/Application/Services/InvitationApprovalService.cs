using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>本人確認とユーザー紐付けを確定し、確定後の DB 状態を Claims に配布する。</summary>
public sealed class InvitationApprovalService(UserDataSession db, IUserInvitationRepository invitations, InvitationActivationService activation,
    UserManagementUnitOfWork unitOfWork, IClaimsSyncService claimsSync, TimeProvider clock,
    ILogger<InvitationApprovalService> logger)
{
    /// <summary>指定した版の招待を承認し、受付の再送時には確定済みユーザーの同期だけを再評価する。</summary>
    public async Task<Result<AdminInvitationApprovalDto>> ApproveAsync(ClaimsPrincipal principal, Guid id,
        AdminInvitationApproveDto input, byte[] expectedVersion, string operationId, CancellationToken ct)
    {
        var knownContact = input.VerificationMethod == InvitationChallenge.AdminConfirmed;
        var validProof = knownContact
            ? input.VerificationBasis is "InPerson" or "KnownPhone" or "KnownMessaging" &&
                InvitationChallenge.IsCanonical(input.Code, 16)
            : input.VerificationMethod == InvitationChallenge.MailboxConfirmed &&
                input.VerificationBasis == "InvitationMailbox" && input.Code is null && !input.ConfirmEmailMismatch;
        if (!validProof || input.CandidateUid is not { Length: > 0 and <= 128 } ||
            input.CandidateUid != input.CandidateUid.Trim() || input.CandidateUid.Any(char.IsControl))
            return Reject<AdminInvitationApprovalDto>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_approval");

        var codeHash = input.Code is null ? null : InvitationChallenge.Hash(input.Code);
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            id, expectedVersion, input.CandidateUid, codeHash, input.VerificationMethod,
            input.VerificationBasis, input.ConfirmEmailMismatch
        }));
        var approved = await unitOfWork.ExecuteAsVerifiedFirebaseAdminAsync(principal, async actor =>
        {
            var receipt = await db.ReceiptAsync(actor, UserAuditActions.InvitationApprove, operationId, ct);
            if (receipt is not null)
                return CryptographicOperations.FixedTimeEquals(receipt.RequestHash!, hash)
                    ? Result.FromValue(receipt.TargetUserId)
                    : Reject<Guid>(FirebaseAdminUserErrorKind.Conflict, "idempotency_key_reused");

            return await StageApprovalAsync(principal.FindFirstValue("iss"), actor, id, input, codeHash,
                expectedVersion, operationId, hash, ct);
        }, ct, id);

        if (!approved.IsSuccessful)
            return approved.Error is DbUpdateConcurrencyException
                ? Reject<AdminInvitationApprovalDto>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch")
                : Result.FromException<AdminInvitationApprovalDto>(approved.Error!);

        return Result.FromValue(await SyncCommittedUserAsync(approved.Value, ct));
    }

    private async Task<AdminInvitationApprovalDto> SyncCommittedUserAsync(Guid userId, CancellationToken ct)
    {
        // 業務トランザクションが確定した後だけ、現在の DB 正本を同期する。
        await claimsSync.SyncAsync(userId, ct: ct);
        try
        {
            var current = await db.ReadConsistentAsync(async () =>
            {
                var user = await db.UserAsync(userId, ct, track: false) ??
                    throw new InvalidOperationException("承認済みユーザーが見つかりません。");
                var state = await db.ClaimsAsync(userId, ct, track: false) ??
                    throw new InvalidOperationException("承認済みユーザーの同期状態が見つかりません。");
                return new { user.Status, Sync = state };
            }, ct);
            var sync = AdminClaimsSyncStateDto.From(current.Sync);
            var status = current.Status == UserStatuses.Active && !sync.IsSynced
                ? UserStatuses.PendingActivation : current.Status;
            return new AdminInvitationApprovalDto(userId, status, sync);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            logger.LogWarning("招待の承認確定後に同期状態を確認できませんでした。");
            var unknown = new AdminClaimsSyncStateDto(null, null, ClaimsSyncStatuses.Unknown, ClaimsSyncActions.Claims, null);
            return new AdminInvitationApprovalDto(userId, UserStatuses.PendingActivation, unknown);
        }
    }

    private async Task<Result<Guid>> StageApprovalAsync(string? adminIssuer, Guid actor, Guid id,
        AdminInvitationApproveDto input, byte[]? codeHash, byte[] expectedVersion,
        string operationId, byte[] requestHash, CancellationToken ct)
    {
        var invitation = await invitations.GetAsync(id, ct);
        if (invitation is null)
            return Reject<Guid>(FirebaseAdminUserErrorKind.NotFound, "invitation_not_found");
        if (!invitation.RowVersion.AsSpan().SequenceEqual(expectedVersion))
            return Reject<Guid>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch");

        var now = clock.GetUtcNow().UtcDateTime;
        if (invitation.RevokedAt is not null || invitation.ExpiresAt <= now)
            return Reject<Guid>(FirebaseAdminUserErrorKind.Gone, "invitation_unavailable");
        if (invitation.ApprovedAt is not null || invitation.AcceptedAt is not null)
            return Reject<Guid>(FirebaseAdminUserErrorKind.Conflict, "invitation_already_accepted");

        var issuer = invitation.CandidateIssuer;
        var uid = invitation.CandidateFirebaseUid;
        if (issuer is null || uid is null || invitation.ClaimedAt is null ||
            invitation.CandidateUserName is null || invitation.CandidateProvider is not ("google.com" or "microsoft.com") ||
            string.IsNullOrWhiteSpace(invitation.CandidateProviderSubject) ||
            invitation.InitialRole is not (AppRoles.User or AppRoles.Writer or AppRoles.Admin))
            return Reject<Guid>(FirebaseAdminUserErrorKind.Conflict, "invitation_not_pending");
        if (issuer != adminIssuer || uid != input.CandidateUid)
            return Reject<Guid>(FirebaseAdminUserErrorKind.Forbidden, "invitation_candidate_mismatch");

        if (codeHash is not null)
        {
            if (invitation.VerificationExpiresAt is not { } expiry || expiry <= now)
                return Reject<Guid>(FirebaseAdminUserErrorKind.Gone, "invitation_challenge_expired");
            db.RequireBefore(expiry);
            if (invitation.VerificationChallengeHash is not { } expected ||
                !CryptographicOperations.FixedTimeEquals(expected, codeHash))
                return Reject<Guid>(FirebaseAdminUserErrorKind.Forbidden, "invitation_challenge_incorrect");
            if (invitation.CandidateEmailMatches == false && !input.ConfirmEmailMismatch)
                return Reject<Guid>(FirebaseAdminUserErrorKind.Conflict, "invitation_email_mismatch_confirmation_required");
        }
        else
        {
            if (invitation.CandidateEmailMatches != true || invitation.VerificationMethod != InvitationChallenge.MailboxConfirmed ||
                invitation.VerifiedAt is null || invitation.MailboxChallengeHash is not null)
                return Reject<Guid>(FirebaseAdminUserErrorKind.Conflict, "invitation_mailbox_not_verified");
            if (invitation.MailboxExpiresAt is not { } expiry || expiry <= now)
                return Reject<Guid>(FirebaseAdminUserErrorKind.Gone, "invitation_challenge_expired");
            db.RequireBefore(expiry);
        }

        // 承認は本人確認と紐付けを確定し、文書への同意・確認は本人の操作で記録する。
        var activated = await activation.StageAsync(invitation, issuer, uid, invitation.CandidateUserName,
            codeHash is null ? InvitationChallenge.MailboxConfirmed : InvitationChallenge.AdminConfirmed, now, ct);
        if (!activated.IsSuccessful)
            return Result.FromException<Guid>(activated.Error!);

        var (userId, beforeStatus, desiredVersion) = activated.Value;
        invitation.ApprovedAt = now;
        invitation.ApprovedBy = actor;

        unitOfWork.AddOperationReceipt(new UserAuditLog
        {
            ActorUserId = actor, TargetUserId = userId, Action = UserAuditActions.InvitationApprove,
            ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId,
            Result = UserAuditResults.Success, OperationId = operationId, CreatedAt = now,
            VerificationMethod = input.VerificationMethod, DesiredVersion = desiredVersion,
            BeforeState = beforeStatus, AfterState = UserStatuses.Active,
            Detail = JsonSerializer.Serialize(new
            {
                invitationId = id, input.VerificationBasis, input.ConfirmEmailMismatch,
                invitation.CandidateProvider, invitation.CandidateEmailMatches
            })
        }, requestHash);
        return Result.FromValue(userId);
    }

    private static Result<T> Reject<T>(FirebaseAdminUserErrorKind kind, string code)
        => Result.FromException<T>(new FirebaseAdminUserError(kind, code));
}
