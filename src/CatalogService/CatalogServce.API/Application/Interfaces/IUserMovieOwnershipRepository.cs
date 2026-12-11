using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーの映画所有情報リポジトリのインターフェース。
    /// </summary>
    public interface IUserMovieOwnershipRepository
    {
        /// <summary>未所有分だけを追加し、追加済み ID と存在しない映画 ID を返します。</summary>
        Task<(HashSet<long> Added, HashSet<long> NotFound)> BulkAddIfMissingAsync(Guid userId, IEnumerable<long> movieIds);

        /// <summary>
        /// 指定ユーザーの指定映画の所有情報を取得します。存在しない場合は null を返します。
        /// </summary>
        Task<UserMovieOwnership?> GetAsync(Guid userId, long movieId);

        /// <summary>
        /// 所有情報を追加または更新します（Upsert）。
        /// </summary>
        Task<UserMovieOwnership> UpsertAsync(UserMovieOwnership ownership);

        /// <summary>
        /// 所有情報を削除します。存在しない場合は何もしません。
        /// </summary>
        Task DeleteAsync(Guid userId, long movieId);

        /// <summary>
        /// 指定した所有情報リストを一括で追加または更新します（Bulk Upsert）。
        /// 存在しない映画 ID は NotFoundMovieIds に含まれます。
        /// </summary>
        Task<(IList<UserMovieOwnership> Saved, IList<long> NotFoundMovieIds)> BulkUpsertAsync(
            Guid userId, IEnumerable<UserMovieOwnership> ownerships);

        /// <summary>
        /// 指定ユーザーが所有している映画 ID を、指定した映画 ID リストの中から一括取得します。
        /// </summary>
        Task<HashSet<long>> GetOwnedMovieIdsAsync(Guid userId, IEnumerable<long> movieIds);

        /// <summary>
        /// 指定ユーザーが所有している映画の総数を取得します。
        /// </summary>
        Task<int> CountByUserAsync(Guid userId);
    }
}
