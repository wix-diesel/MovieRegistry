using System.Security.Claims;
using DotNext;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Mappers;
using UserManager.API.Infrastructures.Repository;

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
                    _db.Detach(profile.User);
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
            if (!IsProfileOwner(identity, user) || _db.InTransaction && _db is CosmosUserDataSession &&
                !HasCurrentClaims(identity, profile))
                return null;
            if (_db is CosmosUserDataSession)
                await RequireDocumentsAsync(user.UserId, token);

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
                catch (DbUpdateException ex) when (ex is UniqueReservationConflictException ||
                    ex.InnerException is SqlException { Number: 2601 or 2627 })
                {
                    throw new ProfileContactConflictException();
                }
            }

            return _mapper.ToFirebaseDto(user, profile.Sync);
        }, ct, write: true);

    /// <inheritdoc />
    public async Task<Result<UserDto?>> UploadFirebaseThumbnailAsync(ClaimsIdentity identity, Stream stream,
        string contentType, CancellationToken ct)
    {
        var versioned = _db is CosmosUserDataSession;
        string? previousBlob = null;
        var result = await WithFirebaseProfileAsync(identity, async (profile, token) =>
        {
            var user = profile.User;
            if (!IsProfileOwner(identity, user) || _db.InTransaction && versioned && !HasCurrentClaims(identity, profile))
                return null;
            if (versioned)
            {
                await RequireDocumentsAsync(user.UserId, token);
                previousBlob = UserMapper.GetThumbnailBlobName(user);
            }

            var blobName = versioned ? $"thumbnails/{user.UserId:D}/{Guid.NewGuid():N}" : $"thumbnails/{user.UserId:D}";
            await using var transaction = _db.InTransaction ? null : await _db.BeginAsync(token);
            user.ThumbnailUrl = blobName;
            // 固定キーを使う経路では、保存失敗を Blob の上書き前に検出する。
            await SaveProfileChangeAsync(user, UserAuditActions.ThumbnailUpdate, token);
            await _thumbnailStorage.UploadAsync(blobName, stream, contentType, token);
            if (transaction is not null)
                await transaction.CommitAsync(token);
            return _mapper.ToFirebaseDto(user, profile.Sync);
        }, ct, write: true);

        // 新しい参照先の確定が確認できたときだけ、差し替え前の Blob を回収する。
        if (result.IsSuccessful && result.Value is not null && previousBlob is not null)
        {
            using var cleanupBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await _thumbnailStorage.DeleteAsync(previousBlob, cleanupBudget.Token);
            }
            catch (Exception)
            {
                _logger.LogWarning("差し替え前のサムネイルを削除できませんでした。");
            }
        }

        return result;
    }

    private async Task<Result<UserDto?>> WithFirebaseProfileAsync(ClaimsIdentity identity,
        Func<FirebaseProfile, CancellationToken, Task<UserDto?>> operation, CancellationToken ct, bool write = false)
    {
        using var lookupBudget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lookupBudget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await using var transaction = write && _db is CosmosUserDataSession
                ? await _db.BeginAsync(lookupBudget.Token) : null;
            var profile = await FindFirebaseProfileAsync(identity, lookupBudget.Token);
            var dto = profile is null ? null : await operation(profile, ct);
            if (transaction is not null && dto is not null)
            {
                await transaction.CommitAsync(ct);
                dto.ETag = UserMapper.FormatETag(profile!.User.RowVersion);
            }
            return Result.FromValue(dto);
        }
        catch (UniqueReservationConflictException)
        {
            return Result.FromException<UserDto?>(new ProfileContactConflictException());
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

        var profile = await _db.ReadConsistentAsync(async () =>
        {
            var binding = await CosmosIdentityRepository.FindByUidAsync(_db, issuer, uid, ct, active: true);
            if (binding is null)
                return null;
            var user = await _db.UserAsync(binding.UserId, ct, track: false);
            return user is null ? null : new FirebaseProfile(binding, user,
                await _db.ClaimsAsync(binding.UserId, ct, track: false));
        }, ct);
        if (profile is null)
            return null;

        var tracked = await _db.UserAsync(profile.User.UserId, ct);
        if (tracked is null || !tracked.RowVersion.AsSpan().SequenceEqual(profile.User.RowVersion))
            throw new DbUpdateConcurrencyException();
        return profile with { User = tracked };
    }

    private static bool HasCurrentClaims(ClaimsIdentity identity, FirebaseProfile profile) =>
        profile.Sync is { Status: ClaimsSyncStatuses.Synced, PendingActions: ClaimsSyncActions.None } sync &&
        sync.SyncedVersion == sync.DesiredVersion && long.TryParse(identity.FindFirst("claims_version")?.Value, out var version) &&
        version == sync.DesiredVersion && identity.FindFirst("role")?.Value == profile.User.Role &&
        (profile.User.SessionValidAfter is not { } cutoff ||
            long.TryParse(identity.FindFirst("auth_time")?.Value, out var authTime) &&
            authTime is >= 0 and <= 253_402_300_799 && DateTimeOffset.FromUnixTimeSeconds(authTime).UtcDateTime >= cutoff);

    private static bool IsProfileOwner(ClaimsIdentity identity, User user) =>
        user.Status == UserStatuses.Active &&
        Guid.TryParse(identity.FindFirst("app_user_id")?.Value, out var userId) && user.UserId == userId;

    private Task SaveProfileChangeAsync(User user, string action, CancellationToken ct)
    {
        user.UpdatedAt = DateTime.UtcNow;
        _db.Add(new UserAuditLog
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
