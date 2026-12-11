using DotNext;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーの映画所有情報サービスのインターフェース。
    /// </summary>
    public interface IUserMovieOwnershipService
    {
        /// <summary>複数種別の ID を解決し、所有登録の可否を確認します。</summary>
        Task<Result<List<OwnershipImportResultDto>>> PreviewImportAsync(Guid userId, IReadOnlyList<OwnershipImportItemDto> items);

        /// <summary>ID を再確認し、未所有の映画だけを追加します。</summary>
        Task<Result<List<OwnershipImportResultDto>>> AddImportAsync(Guid userId, IReadOnlyList<OwnershipImportItemDto> items);

        /// <summary>
        /// 指定ユーザーの指定映画の所有情報を取得します。存在しない場合は null を返します。
        /// </summary>
        Task<Result<UserMovieOwnershipDto?>> GetAsync(Guid userId, long movieId);

        /// <summary>
        /// 所有情報を追加または更新します（Upsert）。
        /// </summary>
        Task<Result<UserMovieOwnershipDto>> UpsertAsync(Guid userId, long movieId, string? memo);

        /// <summary>
        /// 所有情報を削除します。
        /// </summary>
        Task<Result<bool>> DeleteAsync(Guid userId, long movieId);

        /// <summary>
        /// 指定した映画 ID とメモのリストに対して所有情報を一括で追加または更新します。
        /// 存在しない映画 ID は結果の NotFound リストに含まれます。
        /// </summary>
        Task<Result<BulkUpsertMovieOwnershipResultDto>> BulkUpsertAsync(Guid userId, IEnumerable<BulkMovieOwnershipItem> items);

        /// <summary>
        /// TMDB ID とメモのリストを受け取り、TMDB ID を MovieCollector 内部 ID に解決した上で
        /// 所有情報を一括で追加または更新します。
        /// MovieCollector に登録されていない TMDB ID は結果の NotFound リストに含まれます。
        /// </summary>
        Task<Result<BulkUpsertMovieOwnershipResultDto>> BulkUpsertByTmdbIdAsync(Guid userId, IEnumerable<BulkTmdbOwnershipItem> items);
    }
}
