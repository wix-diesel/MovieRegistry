using System.Security.Claims;
using DotNext;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Mappers;

namespace UserManager.API.Application.Services;

public partial class UserService
{
    private static readonly TimeSpan LoginRecordInterval = TimeSpan.FromHours(1);

    /// <inheritdoc />
    public Task<Result<UserDto?>> GetFirebaseProfileAsync(ClaimsIdentity identity, bool recordLogin, CancellationToken ct) =>
        WithFirebaseProfileAsync(identity, async (profile, token) =>
        {
            await RequireDocumentsAsync(profile.User.UserId, token);
            var now = DateTime.UtcNow;
            if (recordLogin && profile.User.Status == UserStatuses.Active &&
                (profile.User.LastLoginAt is null || profile.User.LastLoginAt <= now - LoginRecordInterval))
            {
                // プロフィールの更新日時と画像のキャッシュキーは維持する。
                profile.User.LastLoginAt = now;
                try
                {
                    await _db.SaveChangesAsync(token);
                }
                catch (DbUpdateConcurrencyException)
                {
                    // 別リクエストが先に更新した場合は、現在のプロフィールを読み直す。
                    _db.Entry(profile.User).State = EntityState.Detached;
                    var current = await FindFirebaseProfileAsync(identity, token);
                    if (current is null)
                        return null;
                    if (current.User.UserId != profile.User.UserId)
                        await RequireDocumentsAsync(current.User.UserId, token);
                    return _mapper.ToFirebaseDto(current.User, current.Sync);
                }
            }

            return _mapper.ToFirebaseDto(profile.User, profile.Sync);
        }, ct);

    private async Task RequireDocumentsAsync(Guid userId, CancellationToken ct)
    {
        var status = await _documents.CheckUserAsync(userId, ct);
        if (status != DocumentAuthorizationStatus.Allowed)
            throw new ProfileDocumentAuthorizationException(status);
    }

    /// <inheritdoc />
    public Task<Result<UserDto?>> UpdateFirebaseProfileAsync(ClaimsIdentity identity, UserUpdateDto input,
        string? ifMatch, CancellationToken ct) =>
        WithFirebaseProfileAsync(identity, async (profile, token) =>
        {
            var user = profile.User;
            if (!IsProfileOwner(identity, user))
                return null;

            if (ifMatch is not null && ifMatch != UserMapper.FormatETag(user.RowVersion))
                throw new DbUpdateConcurrencyException();

            if (user.UserName != input.UserName || user.Email != input.Email)
            {
                user.UserName = input.UserName;
                user.Email = input.Email;
                try
                {
                    await SaveProfileChangeAsync(user, UserAuditActions.ProfileUpdate, token);
                }
                catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
                {
                    throw new ProfileContactConflictException();
                }
            }

            return _mapper.ToFirebaseDto(user, profile.Sync);
        }, ct);

    /// <inheritdoc />
    public Task<Result<UserDto?>> UploadFirebaseThumbnailAsync(ClaimsIdentity identity, Stream stream,
        string contentType, CancellationToken ct) =>
        WithFirebaseProfileAsync(identity, async (profile, token) =>
        {
            var user = profile.User;
            if (!IsProfileOwner(identity, user))
                return null;

            var blobName = $"thumbnails/{user.UserId}";
            await using var transaction = await _db.Database.BeginTransactionAsync(token);
            user.ThumbnailUrl = blobName;
            // 更新競合や監査の確定失敗は、固定キーへの上書き前に検出する。
            await SaveProfileChangeAsync(user, UserAuditActions.ThumbnailUpdate, token);
            await _thumbnailStorage.UploadAsync(blobName, stream, contentType, token);
            // コミットの結果が不明でも、既存の参照先となる Blob は削除しない。
            await transaction.CommitAsync(token);
            return _mapper.ToFirebaseDto(user, profile.Sync);
        }, ct);

    private async Task<Result<UserDto?>> WithFirebaseProfileAsync(ClaimsIdentity identity,
        Func<FirebaseProfile, CancellationToken, Task<UserDto?>> operation, CancellationToken ct)
    {
        using var lookupBudget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lookupBudget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var profile = await FindFirebaseProfileAsync(identity, lookupBudget.Token);
            return Result.FromValue(profile is null ? null : await operation(profile, ct));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (ex is not (DbUpdateConcurrencyException or ProfileContactConflictException or ProfileDocumentAuthorizationException))
                _logger.LogWarning("Firebase プロフィールの処理に失敗しました。");
            return Result.FromException<UserDto?>(ex);
        }
    }

    private async Task<FirebaseProfile?> FindFirebaseProfileAsync(ClaimsIdentity identity, CancellationToken ct)
    {
        var issuer = identity.FindFirst("iss")?.Value;
        var uid = identity.FindFirst("sub")?.Value;
        if (!identity.IsAuthenticated || identity.AuthenticationType != FirebaseHumanDefaults.AuthenticationScheme ||
            string.IsNullOrEmpty(issuer) || string.IsNullOrEmpty(uid))
            return null;

        var profile = await (
            from binding in _db.UserIdentities
            where binding.IdentityProvider == "Firebase" && binding.Issuer == issuer &&
                  binding.ExternalUserId == uid && binding.RevokedAt == null
            join user in _db.Users on binding.UserId equals user.UserId
            join sync in _db.ClaimsSyncStates on user.UserId equals sync.UserId into states
            from sync in states.DefaultIfEmpty()
            select new FirebaseProfile(binding, user, sync)).AsTracking().SingleOrDefaultAsync(ct);

        // SQL の比較では無視される末尾空白も、外部 ID では区別する。
        return profile is not null && profile.Binding.IdentityProvider == "Firebase" &&
            profile.Binding.Issuer == issuer && profile.Binding.ExternalUserId == uid ? profile : null;
    }

    private static bool IsProfileOwner(ClaimsIdentity identity, User user) =>
        user.Status == UserStatuses.Active &&
        Guid.TryParse(identity.FindFirst("app_user_id")?.Value, out var userId) && user.UserId == userId;

    private Task SaveProfileChangeAsync(User user, string action, CancellationToken ct)
    {
        user.UpdatedAt = DateTime.UtcNow;
        _db.UserAuditLogs.Add(new UserAuditLog
        {
            Action = action,
            ActorUserId = user.UserId,
            ActorIdKind = UserAuditIdKinds.InternalUserId,
            TargetUserId = user.UserId,
            TargetIdKind = UserAuditIdKinds.InternalUserId,
            Result = UserAuditResults.Success
        });
        return _db.SaveChangesAsync(ct);
    }

    private sealed record FirebaseProfile(UserIdentity Binding, User User, ClaimsSyncState? Sync);
}

internal sealed class ProfileContactConflictException : Exception;
