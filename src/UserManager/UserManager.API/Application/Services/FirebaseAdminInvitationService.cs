using System.Globalization;
using System.Net.Mail;
using System.Linq.Expressions;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotNext;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Mappers;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>招待の発行・閲覧・取消・再発行と成功監査を管理する。</summary>
public sealed class FirebaseAdminInvitationService(UserDataSession db, IUserInvitationRepository invitations,
    UserManagementUnitOfWork unitOfWork, TimeProvider clock, IOptions<AdminInvitationOptions> options)
{
    private const string Issued = "Issued";
    private const string Expired = "Expired";
    private const string Revoked = "Revoked";
    private const string Accepted = "Accepted";

    /// <summary>秘密値を読み取らずに招待の概要を返し、閲覧を監査する。</summary>
    public Task<Result<AdminInvitationListDto>> ListAsync(ClaimsPrincipal principal, string? status,
        int page, int pageSize, CancellationToken ct)
    {
        if (status is not (null or Issued or Expired or Revoked or Accepted or UserStatuses.PendingApproval))
            return Task.FromResult(Reject<AdminInvitationListDto>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_status"));

        return unitOfWork.ExecuteAsVerifiedFirebaseAdminAsync(principal, async actorId =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            page = Math.Max(1, page);
            pageSize = pageSize < 1 ? 20 : Math.Min(pageSize, 100);
            Expression<Func<UserInvitation, bool>> filter = status switch
            {
                Accepted => row => row.AcceptedAt != null,
                Revoked => row => row.AcceptedAt == null && row.RevokedAt != null,
                Expired => row => row.AcceptedAt == null && row.RevokedAt == null && row.ExpiresAt <= now,
                UserStatuses.PendingApproval => row => row.AcceptedAt == null && row.RevokedAt == null &&
                    row.ExpiresAt > now && row.ClaimedAt != null,
                Issued => row => row.AcceptedAt == null && row.RevokedAt == null &&
                    row.ExpiresAt > now && row.ClaimedAt == null,
                _ => _ => true
            };
            var total = await db.CountAsync(filter, ct);
            var offset = (long)(page - 1) * pageSize;
            var invitationsForList = offset >= total ? [] : await db.QueryAsync(filter, ct,
                order: rows => rows.OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id)
                    .Skip((int)offset).Take(pageSize));
            var items = invitationsForList.Select(invitation => new
            {
                invitation.Id, invitation.Email, invitation.InitialRole, invitation.TargetUserId,
                invitation.CreatedAt, invitation.ExpiresAt, invitation.RowVersion,
                invitation.CandidateFirebaseUid, invitation.CandidateEmailMatches, invitation.CandidateProvider,
                invitation.VerificationExpiresAt,
                MailboxVerifiedUntil = invitation.VerificationMethod == InvitationChallenge.MailboxConfirmed &&
                    invitation.VerifiedAt != null ? invitation.MailboxExpiresAt : null,
                Status = invitation.AcceptedAt != null ? Accepted
                    : invitation.RevokedAt != null ? Revoked
                    : invitation.ExpiresAt <= now ? Expired
                    : invitation.ClaimedAt != null ? UserStatuses.PendingApproval : Issued
            });
            db.UserAuditLogs.Add(Audit(actorId, UserAuditActions.InvitationList, now));
            return Result.FromValue(new AdminInvitationListDto(items.Select(row => new AdminInvitationListItemDto(
                row.Id, MaskEmail(row.Email), row.InitialRole, row.TargetUserId,
                row.Status, AsUtc(row.CreatedAt), AsUtc(row.ExpiresAt), UserMapper.FormatETag(row.RowVersion))
                {
                    CandidateUid = row.Status == UserStatuses.PendingApproval ? row.CandidateFirebaseUid : null,
                    CandidateEmailMatches = row.Status == UserStatuses.PendingApproval ? row.CandidateEmailMatches : null,
                    CandidateProvider = row.Status == UserStatuses.PendingApproval ? row.CandidateProvider : null,
                    VerificationExpiresAt = row.Status == UserStatuses.PendingApproval && row.VerificationExpiresAt is { } expiry
                        ? AsUtc(expiry) : null,
                    MailboxVerifiedUntil = row.Status == UserStatuses.PendingApproval && row.MailboxVerifiedUntil is { } mailboxExpiry
                        ? AsUtc(mailboxExpiry) : null
                }).ToArray(),
                page, pageSize, total));
        }, ct);
    }

    /// <summary>管理者が指定した既存ユーザー ID を固定し、初回だけ URL を返す。</summary>
    public async Task<Result<AdminInvitationIssuedDto>> IssueAsync(
        ClaimsPrincipal principal, AdminInvitationCreateDto input, string operationId, CancellationToken ct)
    {
        var email = NormalizeEmail(input.Email);
        if (email is null || input.InitialRole is not (AppRoles.User or AppRoles.Writer or AppRoles.Admin) ||
            input.TargetUserId == Guid.Empty || input.ExpiresIn is <= 0)
            return Reject<AdminInvitationIssuedDto>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_input");

        var hash = Hash(new { email, input.InitialRole, input.TargetUserId, input.ExpiresIn });
        var result = await AcceptAsync(principal, UserAuditActions.InvitationIssue, operationId, hash, null, async actorId =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var hours = input.ExpiresIn ?? options.Value.DefaultExpiresInHours;
            if (hours >= (DateTime.MaxValue - now).TotalHours)
                return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_expiry");
            if (input.TargetUserId is { } target)
            {
                if (!await db.Users.AnyAsync(user => user.UserId == target, ct))
                    return Reject<InvitationChange>(FirebaseAdminUserErrorKind.NotFound, "user_not_found");
                if (!await IsMigrationTargetAsync(db, target, ct))
                    return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Conflict, "invitation_target_unavailable");
            }

            return Result.FromValue(StageIssue(actorId, email, input.InitialRole, input.TargetUserId, now, now.AddHours(hours)));
        }, ct);
        return ToIssuedResult(result);
    }

    /// <summary>認可済みの本人に一般ユーザー向けの招待発行可否を返す。</summary>
    public async Task<Result<bool>> CanInviteAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!Guid.TryParse(principal.FindFirstValue("app_user_id"), out var id))
            return Reject<bool>(FirebaseAdminUserErrorKind.Forbidden, "invitation_permission_required");
        try
        {
            var user = await db.UserAsync(id, ct, track: false);
            return Result.FromValue(user is { CanInvite: true, Status: UserStatuses.Active } && user.Role != AppRoles.Admin);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or TimeoutException)
        {
            return Reject<bool>(FirebaseAdminUserErrorKind.Unavailable, "database_unavailable");
        }
    }

    /// <summary>発行権限を持つ利用者が、新規ユーザー専用の招待を発行する。</summary>
    public async Task<Result<AdminInvitationIssuedDto>> IssueAsUserAsync(
        ClaimsPrincipal principal, string? address, string operationId, CancellationToken ct)
    {
        var email = NormalizeEmail(address);
        if (email is null)
            return Reject<AdminInvitationIssuedDto>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_input");

        var result = await AcceptAsync(principal, UserAuditActions.UserInvitationIssue, operationId, Hash(new { email }),
            null, actorId =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var hours = options.Value.DefaultExpiresInHours;
                if (hours >= (DateTime.MaxValue - now).TotalHours)
                    return Task.FromResult(Reject<InvitationChange>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_expiry"));
                return Task.FromResult(Result.FromValue(StageIssue(actorId, email, AppRoles.User, null, now, now.AddHours(hours))));
            }, ct);
        return ToIssuedResult(result);
    }

    /// <summary>指定された版の招待を取り消し、同じ受付の再送でも 204 を返せるようにする。</summary>
    public async Task<Result<bool>> RevokeAsync(ClaimsPrincipal principal, Guid id, string? reason,
        byte[] expectedVersion, string operationId, CancellationToken ct)
    {
        reason = reason?.Trim();
        if (reason?.Length > 512)
            return Reject<bool>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_reason");

        var hash = Hash(new { id, expectedVersion, reason });
        var result = await AcceptAsync(principal, UserAuditActions.InvitationRevoke, operationId, hash, id, async _ =>
        {
            var source = await GetChangeableAsync(id, expectedVersion, ct);
            if (!source.IsSuccessful)
                return Result.FromException<InvitationChange>(source.Error!);

            source.Value.RevokedAt ??= clock.GetUtcNow().UtcDateTime;
            return Result.FromValue(new InvitationChange(source.Value));
        }, ct);
        return result.IsSuccessful ? Result.FromValue(true) : Result.FromException<bool>(result.Error!);
    }

    /// <summary>旧招待の無効化、置換先と成功監査を一度に確定する。</summary>
    public async Task<Result<AdminInvitationIssuedDto>> ReissueAsync(ClaimsPrincipal principal, Guid id,
        byte[] expectedVersion, string operationId, CancellationToken ct)
    {
        var hash = Hash(new { id, expectedVersion });
        var result = await AcceptAsync(principal, UserAuditActions.InvitationReissue, operationId, hash, id, async actorId =>
        {
            var source = await GetChangeableAsync(id, expectedVersion, ct);
            if (!source.IsSuccessful)
                return Result.FromException<InvitationChange>(source.Error!);

            var sourcePrefix = id.ToString("D") + "/";
            if (await db.UserAuditLogs.AnyAsync(log => log.IsOperationReceipt &&
                log.Action == UserAuditActions.InvitationReissue && log.Detail!.StartsWith(sourcePrefix), ct))
                return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Conflict, "invitation_already_reissued");

            var old = source.Value;
            if (old.TargetUserId is { } target && !await IsMigrationTargetAsync(db, target, ct))
                return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Conflict, "invitation_target_unavailable");

            var now = clock.GetUtcNow().UtcDateTime;
            var hours = options.Value.DefaultExpiresInHours;
            if (hours >= (DateTime.MaxValue - now).TotalHours)
                return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_expiry");
            old.RevokedAt ??= now;
            return Result.FromValue(StageIssue(actorId, old.Email, old.InitialRole, old.TargetUserId, now, now.AddHours(hours)));
        }, ct);
        return ToIssuedResult(result);
    }

    /// <summary>申請に手動メール確認コードを作り、管理者に一度だけ返す。</summary>
    public async Task<Result<InvitationMailboxChallengeDto>> IssueMailboxChallengeAsync(ClaimsPrincipal principal,
        Guid id, byte[] expectedVersion, string operationId, CancellationToken ct)
    {
        var result = await AcceptAsync(principal, UserAuditActions.InvitationMailboxIssue, operationId,
            Hash(new { id, expectedVersion }), id, async _ =>
            {
                var source = await GetChangeableAsync(id, expectedVersion, ct);
                if (!source.IsSuccessful)
                    return Result.FromException<InvitationChange>(source.Error!);

                var invitation = source.Value;
                var now = clock.GetUtcNow().UtcDateTime;
                if (invitation.RevokedAt is not null || invitation.ExpiresAt <= now)
                    return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Gone, "invitation_unavailable");
                if (invitation.CandidateFirebaseUid is null || invitation.ClaimedAt is null)
                    return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Conflict, "invitation_not_pending");

                var code = InvitationChallenge.Generate();
                invitation.MailboxChallengeHash = InvitationChallenge.Hash(code);
                invitation.MailboxExpiresAt = InvitationChallenge.ExpiresAt(invitation, now);
                invitation.MailboxFailedAttempts = 0;
                if (invitation.VerificationMethod == InvitationChallenge.MailboxConfirmed)
                {
                    invitation.VerificationMethod = null;
                    invitation.VerifiedAt = null;
                }
                return Result.FromValue(new InvitationChange(invitation) { MailboxCode = code });
            }, ct);
        return result.IsSuccessful ? Result.FromValue(new InvitationMailboxChallengeDto
        {
            InvitationId = id,
            Email = result.Value.Invitation.Email,
            ExpiresAt = result.Value.Invitation.MailboxExpiresAt is { } expiry ? AsUtc(expiry) : null,
            Code = result.Value.MailboxCode
        }) : Result.FromException<InvitationMailboxChallengeDto>(result.Error!);
    }

    private async Task<Result<InvitationChange>> AcceptAsync(ClaimsPrincipal principal, string action, string operationId,
        byte[] hash, Guid? sourceId, Func<Guid, Task<Result<InvitationChange>>> stage, CancellationToken ct)
    {
        async Task<Result<InvitationChange>> ApplyAsync(Guid actorId)
        {
            var receipt = await db.ReceiptAsync(actorId, action, operationId, ct);
            if (receipt is not null)
            {
                if (!receipt.RequestHash!.AsSpan().SequenceEqual(hash))
                    return Reject<InvitationChange>(FirebaseAdminUserErrorKind.Conflict, "idempotency_key_reused");

                var detail = receipt.Detail!;
                var id = Guid.Parse(detail[(detail.LastIndexOf('/') + 1)..]);
                var existing = await invitations.GetAsync(id, ct);
                return existing is null ? NotFound<InvitationChange>() : Result.FromValue(new InvitationChange(existing));
            }

            var staged = await stage(actorId);
            if (staged.IsSuccessful)
            {
                var invitation = staged.Value.Invitation;
                var audit = Audit(actorId, action, clock.GetUtcNow().UtcDateTime, invitation.TargetUserId);
                audit.OperationId = operationId;
                // 再発行の受付には旧 ID と新 ID を残す。連絡先、秘密値、自由入力は監査に記録しない。
                audit.Detail = action == UserAuditActions.InvitationReissue
                    ? $"{sourceId:D}/{invitation.Id:D}"
                    : invitation.Id.ToString("D");
                unitOfWork.AddOperationReceipt(audit, hash);
            }
            return staged;
        }

        var result = action == UserAuditActions.UserInvitationIssue
            ? await unitOfWork.ExecuteAsInviterAsync(principal, ApplyAsync, ct)
            : await unitOfWork.ExecuteAsVerifiedFirebaseAdminAsync(principal, ApplyAsync, ct, sourceId);

        return !result.IsSuccessful && result.Error is DbUpdateConcurrencyException
            ? Reject<InvitationChange>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch")
            : result;
    }

    private async Task<Result<UserInvitation>> GetChangeableAsync(Guid id, byte[] version, CancellationToken ct)
    {
        var existing = await invitations.GetAsync(id, ct);
        if (existing is null)
            return NotFound<UserInvitation>();
        if (!existing.RowVersion.AsSpan().SequenceEqual(version))
            return Reject<UserInvitation>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch");
        if (existing.AcceptedAt is not null || existing.ApprovedAt is not null)
            return Reject<UserInvitation>(FirebaseAdminUserErrorKind.Conflict, "invitation_already_accepted");
        return Result.FromValue(existing);
    }

    internal static async Task<bool> IsMigrationTargetAsync(UserDataSession db, Guid id, CancellationToken ct)
    {
        var user = await db.UserAsync(id, ct, track: false);
        return user is { EntraObjectId: not null, Status: UserStatuses.Active or UserStatuses.Pending } &&
            await CosmosIdentityRepository.FindForUserAsync(db, id, ct) is null;
    }

    private InvitationChange StageIssue(Guid actor, string email, string initialRole, Guid? target,
        DateTime now, DateTime expiry)
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var invitation = new UserInvitation
        {
            Id = Guid.NewGuid(), Email = email, InitialRole = initialRole, TargetUserId = target,
            TokenHash = SHA256.HashData(Encoding.ASCII.GetBytes(token)),
            CreatedBy = actor, CreatedAt = now, ExpiresAt = expiry
        };
        invitations.Add(invitation);
        return new InvitationChange(invitation, options.Value.CreateUrl(token));
    }

    private static Result<AdminInvitationIssuedDto> ToIssuedResult(Result<InvitationChange> result) =>
        result.IsSuccessful ? Result.FromValue(new AdminInvitationIssuedDto
        {
            InvitationId = result.Value.Invitation.Id,
            ExpiresAt = AsUtc(result.Value.Invitation.ExpiresAt),
            Url = result.Value.Url
        }) : Result.FromException<AdminInvitationIssuedDto>(result.Error!);

    internal static string? NormalizeEmail(string? input)
    {
        var email = input?.Trim();
        if (email is not { Length: > 0 and <= 256 } || email.Any(char.IsControl) ||
            !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            return null;

        try
        {
            var domain = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(parsed.Host).ToLowerInvariant();
            var normalized = parsed.User + "@" + domain;
            return normalized.Length <= 256 ? normalized : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string MaskEmail(string email)
    {
        var separator = email.LastIndexOf('@');
        return separator < 0 ? "***" : "***" + email[separator..];
    }

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static byte[] Hash<T>(T input) => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input));

    private static UserAuditLog Audit(Guid actor, string action, DateTime now, Guid? target = null) => new()
    {
        ActorUserId = actor, TargetUserId = target ?? Guid.Empty, Action = action, Result = UserAuditResults.Success,
        ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId, CreatedAt = now
    };

    private static Result<T> NotFound<T>()
        => Reject<T>(FirebaseAdminUserErrorKind.NotFound, "invitation_not_found");

    private static Result<T> Reject<T>(FirebaseAdminUserErrorKind kind, string code)
        => Result.FromException<T>(new FirebaseAdminUserError(kind, code));

    private sealed class InvitationChange(UserInvitation invitation, string? url = null)
    {
        internal UserInvitation Invitation { get; } = invitation;
        internal string? Url { get; } = url;
        internal string? MailboxCode { get; init; }
    }
}
