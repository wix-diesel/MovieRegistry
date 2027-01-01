namespace UserManager.API.Infrastructures.Repository;

/// <summary>
/// 監査ログのデータアクセス（追記専用。UPDATE/DELETE は行わない）。
/// </summary>
public class UserAuditLogRepository : IUserAuditLogRepository
{
    private readonly UserDataSession _context;

    /// <summary>監査ログを保存するセッションを受け取る。</summary>
    public UserAuditLogRepository(UserDataSession context)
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
