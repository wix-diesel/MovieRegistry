namespace UserManager.API.Application.Interfaces;

/// <summary>
/// 監査ログのリポジトリ（追記専用）。
/// </summary>
public interface IUserAuditLogRepository
{
    /// <summary>
    /// 監査ログを 1 件追記します。
    /// </summary>
    Task AddAsync(UserAuditLog log);
}
