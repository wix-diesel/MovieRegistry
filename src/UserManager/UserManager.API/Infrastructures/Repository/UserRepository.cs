using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>
/// ユーザーに関するデータアクセスを提供するリポジトリ。
/// </summary>
public class UserRepository : IUserRepository
{
    private readonly UserDbContext _context;

    public UserRepository(UserDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// 内部 UserId（PK）でユーザーを取得します。存在しない場合は null を返します。
    /// </summary>
    public async Task<User?> GetByIdAsync(Guid userId)
    {
        return await _context.Users
            .SingleOrDefaultAsync(u => u.UserId == userId)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Entra OID でユーザーを取得します。ログイン突合に使用します。存在しない場合は null を返します。
    /// </summary>
    public async Task<User?> GetByEntraObjectIdAsync(Guid entraObjectId)
    {
        return await _context.Users
            .SingleOrDefaultAsync(u => u.EntraObjectId == entraObjectId)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// ユーザーを追加します。
    /// </summary>
    public async Task<User> CreateAsync(User user)
    {
        _context.Users.Add(user);
        await _context.SaveChangesAsync().ConfigureAwait(false);
        return user;
    }

    /// <summary>
    /// ユーザーを更新します。
    /// </summary>
    public async Task<User> UpdateAsync(User user)
    {
        user.UpdatedAt = DateTime.UtcNow;
        _context.Users.Update(user);
        await _context.SaveChangesAsync().ConfigureAwait(false);
        return user;
    }

    /// <summary>
    /// メールアドレスでユーザーを取得します。存在しない場合は null を返します。
    /// </summary>
    public async Task<User?> GetByEmailAsync(string email)
    {
        return await _context.Users
            .SingleOrDefaultAsync(u => u.Email == email)
            .ConfigureAwait(false);
    }

    /// <summary>DB の計算列と同じ正規化式で連絡先を検索する。</summary>
    public async Task<User?> GetByNormalizedEmailAsync(string email)
    {
        return await _context.Users
            .FromSqlInterpolated($"SELECT * FROM [Users] WHERE [NormalizedEmail] = UPPER(LTRIM(RTRIM({email})) COLLATE Latin1_General_100_CI_AS_SC) COLLATE Latin1_General_100_BIN2")
            .SingleOrDefaultAsync()
            .ConfigureAwait(false);
    }

    /// <summary>
    /// ユーザー一覧をページング取得します。登録日時の降順で返し、総件数も返します。
    /// </summary>
    public async Task<(IReadOnlyList<User> Items, int TotalCount)> GetPagedAsync(int page, int pageSize)
    {
        var total = await _context.Users.CountAsync().ConfigureAwait(false);
        var items = await _context.Users
            .OrderByDescending(u => u.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync()
            .ConfigureAwait(false);
        return (items, total);
    }

    /// <summary>
    /// アクティブ数（Status==Active かつ LastLoginAt が閾値以降）を算出します。
    /// </summary>
    public async Task<int> CountActiveAsync(DateTime threshold)
    {
        // LastLoginAt が null の場合は条件を満たさず自然に除外される
        return await _context.Users
            .CountAsync(u => u.Status == UserStatuses.Active && u.LastLoginAt >= threshold)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 登録待ち（Pending）数を算出します。
    /// </summary>
    public async Task<int> CountPendingAsync()
    {
        return await _context.Users
            .CountAsync(u => u.Status == UserStatuses.Pending)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 指定ロールのユーザー数を算出します（最後の Admin 判定に使用）。
    /// </summary>
    public async Task<int> CountByRoleAsync(string role)
    {
        return await _context.Users
            .CountAsync(u => u.Role == role)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// ユーザーを削除します。所有データへのカスケードは行いません。
    /// </summary>
    public async Task DeleteAsync(User user)
    {
        _context.Users.Remove(user);
        await _context.SaveChangesAsync().ConfigureAwait(false);
    }
}
