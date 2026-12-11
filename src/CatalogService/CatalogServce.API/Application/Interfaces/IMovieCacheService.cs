using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 映画詳細の取得・保存・無効化を行うキャッシュサービスのインターフェース。
    /// </summary>
    public interface IMovieCacheService
    {
        /// <summary>
        /// 内部 ID をキーとして映画詳細をキャッシュから取得します。
        /// キャッシュミスの場合は null を返します。
        /// </summary>
        Task<MovieDetailDto?> GetByIdAsync(long id);

        /// <summary>
        /// 外部プロバイダー ID をキーとして映画詳細をキャッシュから取得します。
        /// キャッシュミスの場合は null を返します。
        /// </summary>
        Task<MovieDetailDto?> GetByExternalIdAsync(ExternalProvider provider, string externalId);

        /// <summary>
        /// 内部 ID をキーとして映画詳細をキャッシュに保存します。
        /// </summary>
        Task SetByIdAsync(long id, MovieDetailDto dto);

        /// <summary>
        /// 外部プロバイダー ID をキーとして映画詳細をキャッシュに保存します。
        /// </summary>
        Task SetByExternalIdAsync(ExternalProvider provider, string externalId, MovieDetailDto dto);

        /// <summary>
        /// 内部 ID および外部プロバイダー ID に紐づくキャッシュをすべて削除します。
        /// </summary>
        Task InvalidateAsync(long movieId, IEnumerable<ExternalServiceId> externalIds);
    }
}
