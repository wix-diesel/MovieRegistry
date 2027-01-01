using System.Data.Common;
using System.Security.Cryptography;
using DotNext;
using MovieCollector.Shared.Authorization;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>フレンドコードと相互登録の成立・解除を管理する。</summary>
public sealed class FriendService(UserDataSession db, UserManagementUnitOfWork changes)
{
    private async Task<User?> ActiveAsync(Guid id, CancellationToken ct)
    {
        var user = await db.UserAsync(id, ct, track: false);
        return user?.Status == UserStatuses.Active ? user : null;
    }

    private Task<FriendRegistration?> DirectionAsync(Guid actor, Guid target, CancellationToken ct, bool track = false) =>
        db.FindAsync(UserDataKeys.Friend(actor, target), (FriendRegistration r) => r.UserId == actor &&
            r.FriendId == target, ct, track);

    internal Task<Result<string>> GetCodeAsync(Guid actor, bool regenerate, CancellationToken ct) =>
        changes.ExecuteFriendChangeAsync(async () =>
        {
            if (await ActiveAsync(actor, ct) is null)
                return Invalid<string>();

            var current = await db.FindAsync(UserDataKeys.Code(actor), (FriendCode c) => c.UserId == actor, ct);
            if (current is not null && !regenerate)
                return Result.FromValue(current.Code);

            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
            if (current is null)
                db.FriendCodes.Add(new FriendCode { UserId = actor, Code = code });
            else
                current.Code = code;
            return Result.FromValue(code);
        }, ct);

    internal Task<Result<bool>> RegisterAsync(Guid actor, string input, CancellationToken ct)
    {
        var code = input.Trim().ToUpperInvariant();
        if (code.Length != 16 || !code.All(char.IsAsciiHexDigit))
            return Task.FromResult(Invalid<bool>());

        return changes.ExecuteFriendChangeAsync(async () =>
        {
            var found = await db.FindUniqueAsync("friend-code", [code], (FriendCode c) => c.Code == code, ct);
            if (found is null || found.UserId == actor || await ActiveAsync(actor, ct) is null ||
                await ActiveAsync(found.UserId, ct) is null)
                return Invalid<bool>();

            var target = found.UserId;
            if (await DirectionAsync(actor, target, ct) is null)
                db.FriendRegistrations.Add(new FriendRegistration { UserId = actor, FriendId = target });

            return Result.FromValue(await DirectionAsync(target, actor, ct) is not null);
        }, ct);
    }

    internal Task<Result<bool>> RemoveAsync(Guid actor, Guid target, CancellationToken ct) =>
        changes.ExecuteFriendChangeAsync(async () =>
        {
            // 未成立の相手側の登録有無を応答で明かさない。
            if (await DirectionAsync(actor, target, ct, track: true) is { } own)
            {
                db.Remove(own);
                if (await DirectionAsync(target, actor, ct, track: true) is { } reverse && !ReferenceEquals(own, reverse))
                    db.Remove(reverse);
            }
            return Result.FromValue(true);
        }, ct);

    /// <summary>相互登録が成立し、現在も双方が有効なフレンドの識別子と表示名のみを返す。</summary>
    public async Task<Result<FriendIdentity[]>> ListAsync(Guid actor, CancellationToken ct)
    {
        try
        {
            return Result.FromValue(await db.ReadConsistentAsync(async () =>
            {
                if (await ActiveAsync(actor, ct) is null)
                    return [];
                var outgoing = await db.QueryAsync((FriendRegistration r) => r.UserId == actor, ct);
                List<User> friends = [];
                foreach (var link in outgoing)
                {
                    if (link.FriendId != actor && await DirectionAsync(link.FriendId, actor, ct) is not null &&
                        await ActiveAsync(link.FriendId, ct) is { } active)
                        friends.Add(active);
                }

                return friends.OrderBy(u => u.UserName, StringComparer.Ordinal).ThenBy(u => u.UserId)
                    .Select(u => new FriendIdentity(u.UserId, Alias(u.UserName))).ToArray();
            }, ct));
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException)
        {
            return Result.FromException<FriendIdentity[]>(ex);
        }
    }

    private static string Alias(string? name) =>
        string.IsNullOrWhiteSpace(name) || name.Contains('@') ? "フレンド" : name.Trim();

    private static Result<T> Invalid<T>() => Result.FromException<T>(new ArgumentException("コードが無効です。"));
}
