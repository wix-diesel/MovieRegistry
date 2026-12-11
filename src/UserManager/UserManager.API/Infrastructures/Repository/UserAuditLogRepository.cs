namespace UserManager.API.Infrastructures.Repository;

/// <summary>
/// 監査ログのデータアクセス（追記専用。UPDATE/DELETE は行わない）。
/// </summary>
public class UserAuditLogRepository : IUserAuditLogRepository
{
    private readonly UserDbContext _context;

    public UserAuditLogRepository(UserDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// 監査ログを 1 件追記します。
    /// </summary>
    public async Task AddAsync(UserAuditLog log)
    {
        _context.UserAuditLogs.Add(log);
        await _context.SaveChangesAsync().ConfigureAwait(false);
    }
}
