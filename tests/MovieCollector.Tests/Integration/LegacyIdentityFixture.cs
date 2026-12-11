using UserManager.API.Domain.Entities;

namespace MovieCollector.Tests.Integration;

/// <summary>内部GUIDと旧所有者OIDが一致しない、架空の既存ユーザー。</summary>
internal sealed record LegacyIdentityFixture(Guid AppUserId, Guid DataOwnerId)
{
    internal static readonly LegacyIdentityFixture Owner = new(
        Guid.Parse("10000000-0000-0000-0000-000000000001"),
        Guid.Parse("00000000-0000-0000-0000-000000000001"));

    internal static readonly LegacyIdentityFixture Other = new(
        Guid.Parse("10000000-0000-0000-0000-000000000002"),
        Guid.Parse("00000000-0000-0000-0000-000000000002"));

    internal User CreateProfile() => new()
    {
        UserId = AppUserId, EntraObjectId = DataOwnerId,
        Email = $"{AppUserId:N}@example.invalid", UserName = "架空の移行対象",
    };
}
