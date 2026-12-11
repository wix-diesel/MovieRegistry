using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces;

/// <summary>Collector内に閉じた旧所有者対応の永続化契約。</summary>
public interface ILegacyUserDataOwnerRepository
{
    /// <summary>内部IDから登録済みの対応を取得する。</summary>
    Task<LegacyUserDataOwner?> FindAsync(Guid appUserId, CancellationToken cancellationToken = default);

    /// <summary>旧所有者IDを既に使用する対応を取得する。</summary>
    Task<LegacyUserDataOwner?> FindByDataOwnerIdAsync(Guid dataOwnerId, CancellationToken cancellationToken = default);

    /// <summary>完全性確認用に全対応を取得する。</summary>
    Task<IReadOnlyList<LegacyUserDataOwner>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>四つの個人テーブルに存在する所有者IDを取得する。</summary>
    Task<IReadOnlyList<Guid>> GetPersonalDataOwnerIdsAsync(CancellationToken cancellationToken = default);

    /// <summary>オフライン保守から確認済み対応を投入する。同じ対応は変更せず返す。</summary>
    Task<LegacyUserDataOwner> AddAsync(LegacyUserDataOwner mapping, CancellationToken cancellationToken = default);
}
