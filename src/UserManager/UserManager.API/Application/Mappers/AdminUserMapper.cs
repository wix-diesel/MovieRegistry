namespace UserManager.API.Application.Mappers;

/// <summary>
/// User エンティティと管理用 DTO の変換を行うマッパー。
/// </summary>
public class AdminUserMapper
{
    /// <summary>
    /// エンティティ → 一覧行 DTO
    /// </summary>
    public AdminUserListItemDto ToListItem(User entity) => new()
    {
        UserId = entity.UserId,
        Email = entity.Email,
        UserName = entity.UserName,
        ThumbnailUrl = entity.ThumbnailUrl != null
            ? $"/api/v1/users/{entity.UserId}/thumbnail?v={entity.UpdatedAt.Ticks}"
            : null,
        Role = entity.Role,
        CanInvite = entity.CanInvite,
        Status = entity.Status,
        CreatedAt = entity.CreatedAt,
        LastLoginAt = entity.LastLoginAt,
    };
}
