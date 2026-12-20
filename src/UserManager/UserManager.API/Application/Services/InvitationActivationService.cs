using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>招待の消費、本人の紐付け、権限同期の予約を同じトランザクションで行う。</summary>
public sealed class InvitationActivationService(UserDbContext db, IUserRepository users)
{
    internal async Task<Result<Activation>> StageAsync(UserInvitation invitation, string issuer, string uid,
        string? newUserName, string verificationMethod, DateTime now, CancellationToken ct)
    {
        if (invitation.TargetUserId is null && newUserName is null)
            return Result.FromException<Activation>(
                new FirebaseAdminUserError(FirebaseAdminUserErrorKind.Validation, "invalid_invitation_input"));

        // 失効済みの紐付けも UID の再利用を禁止する。
        if (await db.UserIdentities.AnyAsync(identity => identity.IdentityProvider == "Firebase" &&
            identity.Issuer == issuer && identity.ExternalUserId == uid, ct))
            return Reject("invitation_identity_bound");

        User user;
        ClaimsSyncState? state = null;
        string? beforeStatus = null;
        if (invitation.TargetUserId is { } target)
        {
            // 移行先の状態を確認してから紐付けを確定するまで、同じユーザーの更新を待たせる。
            var targetUser = await db.UserForUpdate(target).SingleOrDefaultAsync(ct);
            if (targetUser is null || !await FirebaseAdminInvitationService.IsMigrationTargetAsync(db, target, ct))
                return Reject("invitation_target_unavailable");
            user = targetUser;
            beforeStatus = user.Status;
            state = await db.ClaimsSyncStates.SingleOrDefaultAsync(row => row.UserId == target, ct);
            if (state?.DesiredVersion == FirebaseAdminUserService.MaxClaimsVersion)
                return Reject("claims_version_exhausted");
        }
        else
        {
            if (await users.GetByNormalizedEmailAsync(invitation.Email) is not null)
                return Reject("invitation_email_in_use");

            user = new User { Email = invitation.Email, UserName = newUserName!, CreatedAt = now };
            db.Users.Add(user);
        }

        user.Role = invitation.InitialRole;
        user.Status = UserStatuses.Active;
        user.UpdatedAt = now;
        if (invitation.TargetUserId is null)
        {
            // 同じトランザクション内で DB 採番の GUID を取得する。
            await db.SaveChangesAsync(ct);
        }
        db.UserIdentities.Add(new UserIdentity { UserId = user.UserId, Issuer = issuer, ExternalUserId = uid, CreatedAt = now });
        if (state is null)
        {
            state = new ClaimsSyncState { UserId = user.UserId };
            db.ClaimsSyncStates.Add(state);
        }

        state.DesiredVersion++;
        state.Status = ClaimsSyncStatuses.Pending;
        state.PendingActions = ClaimsSyncActions.Claims;
        state.LastErrorCode = null;
        FirebaseAdminUserService.QueueSync(state, now);

        invitation.AcceptedAt = now;
        invitation.VerificationMethod = verificationMethod;
        if (verificationMethod != InvitationChallenge.MailboxConfirmed)
            invitation.VerifiedAt = now;
        invitation.VerificationChallengeHash = null;
        invitation.MailboxChallengeHash = null;

        return Result.FromValue(new Activation(user.UserId, beforeStatus, state.DesiredVersion));
    }

    private static Result<Activation> Reject(string code) =>
        Result.FromException<Activation>(new FirebaseAdminUserError(FirebaseAdminUserErrorKind.Conflict, code));

    internal sealed record Activation(Guid UserId, string? BeforeStatus, long DesiredVersion);
}
