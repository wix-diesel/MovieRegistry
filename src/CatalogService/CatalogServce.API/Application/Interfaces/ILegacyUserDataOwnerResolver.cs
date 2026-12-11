using DotNext;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces;

/// <summary>内部IDの解決と、オフライン移行の検証を提供する。</summary>
public interface ILegacyUserDataOwnerResolver
{
    /// <summary>対応済みユーザーは旧OID、それ以外は内部IDを返す。完全性gate通過後に利用する。</summary>
    Task<Result<Guid>> ResolveAsync(Guid appUserId, CancellationToken cancellationToken = default);

    /// <summary>期待した対応が投入済みか確認する。異なる対応への変更は失敗とする。</summary>
    Task<Result<bool>> IsMigratedAsync(Guid appUserId, Guid dataOwnerId, CancellationToken cancellationToken = default);

    /// <summary>信頼できる全旧ユーザー対応・新規ユーザー一覧とCollectorの全所有者を照合する。</summary>
    Task<Result<bool>> VerifyMigrationAsync(IReadOnlyCollection<LegacyUserDataOwner> expectedLegacyOwners,
        IReadOnlyCollection<Guid> newAppUserIds, CancellationToken cancellationToken = default);
}
