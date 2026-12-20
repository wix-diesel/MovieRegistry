using System.Data.Common;
using System.Security.Cryptography;
using DotNext;
using Microsoft.EntityFrameworkCore;
using MovieCollector.Shared.Authorization;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>フレンドコードと相互登録の成立・解除を管理する。</summary>
public sealed class FriendService(UserDbContext db, UserManagementUnitOfWork changes)
{
    private IQueryable<User> ActiveUsers => db.Users.AsNoTracking().Where(u => u.Status == UserStatuses.Active);

    internal Task<Result<string>> GetCodeAsync(Guid actor, bool regenerate, CancellationToken ct) =>
        changes.ExecuteFriendChangeAsync(async () =>
        {
            if (!await ActiveUsers.AnyAsync(u => u.UserId == actor, ct))
                return Invalid<string>();

            var current = await db.FriendCodes.SingleOrDefaultAsync(c => c.UserId == actor, ct);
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
            var target = await (from c in db.FriendCodes
                                join u in ActiveUsers on c.UserId equals u.UserId
                                where c.Code == code
                                select c.UserId).SingleOrDefaultAsync(ct);
            if (target == Guid.Empty || target == actor || !await ActiveUsers.AnyAsync(u => u.UserId == actor, ct))
                return Invalid<bool>();

            var registrations = db.FriendRegistrations;
            if (!await registrations.AnyAsync(r => r.UserId == actor && r.FriendId == target, ct))
                registrations.Add(new FriendRegistration { UserId = actor, FriendId = target });

            return Result.FromValue(await registrations.AnyAsync(r => r.UserId == target && r.FriendId == actor, ct));
        }, ct);
    }

    internal Task<Result<bool>> RemoveAsync(Guid actor, Guid target, CancellationToken ct) =>
        changes.ExecuteFriendChangeAsync(async () =>
        {
            var pair = await db.FriendRegistrations.Where(r =>
                (r.UserId == actor && r.FriendId == target) ||
                (r.UserId == target && r.FriendId == actor)).ToListAsync(ct);
            // 未成立の相手側の登録有無を応答で明かさない。
            if (pair.Any(r => r.UserId == actor))
                db.FriendRegistrations.RemoveRange(pair);
            return Result.FromValue(true);
        }, ct);

    /// <summary>相互登録が成立し、現在も双方が有効なフレンドの識別子と表示名のみを返す。</summary>
    public async Task<Result<FriendIdentity[]>> ListAsync(Guid actor, CancellationToken ct)
    {
        try
        {
            var friends = await (from outgoing in db.FriendRegistrations
                                 join u in ActiveUsers on outgoing.FriendId equals u.UserId
                                 where outgoing.UserId == actor && u.UserId != actor &&
                                     ActiveUsers.Any(a => a.UserId == actor) &&
                                     db.FriendRegistrations.Any(r => r.UserId == u.UserId && r.FriendId == actor)
                                 orderby u.UserName, u.UserId
                                 select new FriendIdentity(u.UserId, Alias(u.UserName))).ToArrayAsync(ct);
            return Result.FromValue(friends);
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
