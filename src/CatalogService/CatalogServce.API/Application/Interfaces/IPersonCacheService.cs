using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 人物詳細の取得・保存・無効化を行うキャッシュサービスのインターフェース。
    /// </summary>
    public interface IPersonCacheService
    {
        /// <summary>
        /// 内部 ID をキーとして人物詳細をキャッシュから取得します。
        /// キャッシュミスの場合は null を返します。
        /// </summary>
        Task<PersonDetailDto?> GetByIdAsync(long id);

        /// <summary>
        /// 外部プロバイダー ID をキーとして人物詳細をキャッシュから取得します。
        /// キャッシュミスの場合は null を返します。
        /// </summary>
        Task<PersonDetailDto?> GetByExternalIdAsync(ExternalProvider provider, string externalId);

        /// <summary>
        /// 内部 ID をキーとして人物詳細をキャッシュに保存します。
        /// </summary>
        Task SetByIdAsync(long id, PersonDetailDto dto);

        /// <summary>
        /// 外部プロバイダー ID をキーとして人物詳細をキャッシュに保存します。
        /// </summary>
        Task SetByExternalIdAsync(ExternalProvider provider, string externalId, PersonDetailDto dto);

        /// <summary>
        /// 内部 ID および外部プロバイダー ID に紐づくキャッシュをすべて削除します。
        /// </summary>
        Task InvalidateAsync(long personId, IEnumerable<ExternalServiceId> externalIds);
    }
}
