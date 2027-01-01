namespace UserManager.API.Application.Mappers;

/// <summary>
/// User エンティティと DTO の変換を行うマッパー。
/// </summary>
public class UserMapper
{
    /// <summary>
    /// エンティティ → レスポンス DTO
    /// </summary>
    public UserDto ToDto(User entity) => new()
    {
        UserId = entity.UserId,
        Email = entity.Email,
        UserName = entity.UserName,
        ThumbnailBlobName = GetThumbnailBlobName(entity),
        ThumbnailUrl = entity.ThumbnailUrl != null
            ? $"/api/v1/users/{entity.UserId}/thumbnail?v={entity.UpdatedAt.Ticks}"
            : null,
    };

    internal static string? GetThumbnailBlobName(User entity) =>
        entity.ThumbnailUrl switch
        {
            null => null,
            var name when name.StartsWith($"thumbnails/{entity.UserId:D}/", StringComparison.Ordinal) => name,
            _ => $"thumbnails/{entity.UserId:D}"
        };

    internal UserDto ToFirebaseDto(User entity, ClaimsSyncState? sync)
    {
        var dto = ToDto(entity);
        dto.Role = entity.Role;
        dto.Status = entity.Status;
        dto.ClaimsSync = AdminClaimsSyncStateDto.From(sync);
        dto.ETag = FormatETag(entity.RowVersion);
        return dto;
    }

    internal static string FormatETag(byte[] rowVersion) => $"\"{Convert.ToBase64String(rowVersion)}\"";
}
