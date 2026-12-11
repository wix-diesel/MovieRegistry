using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Data;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// ユーザーの映画所有情報に関するデータアクセスを提供するリポジトリ。
    /// </summary>
    public class UserMovieOwnershipRepository : IUserMovieOwnershipRepository
    {
        private readonly MovieDbContext _context;

        public UserMovieOwnershipRepository(MovieDbContext context)
        {
            _context = context;
        }

        /// <summary>映画の存在と所有状態を再確認し、未所有分のみを1トランザクションで保存します。</summary>
        public async Task<(HashSet<long> Added, HashSet<long> NotFound)> BulkAddIfMissingAsync(Guid userId, IEnumerable<long> movieIds)
        {
            var ids = movieIds.Distinct().Order().ToArray();
            if (ids.Length == 0) return ([], []);

            for (var attempt = 0; ; attempt++)
            {
                await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);
                var additions = new List<UserMovieOwnership>();
                try
                {
                    var existingMovieIds = await _context.Movies.Where(m => ids.Contains(m.Id))
                        .Select(m => m.Id).ToHashSetAsync().ConfigureAwait(false);
                    var ownedIds = await GetOwnedMovieIdsAsync(userId, ids).ConfigureAwait(false);
                    var addedIds = existingMovieIds.Except(ownedIds).ToHashSet();
                    additions = addedIds.Select(id => new UserMovieOwnership { UserId = userId, MovieId = id }).ToList();
                    _context.UserMovieOwnerships.AddRange(additions);
                    await _context.SaveChangesAsync().ConfigureAwait(false);
                    await transaction.CommitAsync().ConfigureAwait(false);
                    return (addedIds, ids.Except(existingMovieIds).ToHashSet());
                }
                catch (Exception ex) when (attempt < 2 && IsOwnershipConflict(ex))
                {
                    foreach (var addition in additions) _context.Entry(addition).State = EntityState.Detached;
                    // using の破棄で未確定トランザクションを戻し、次の試行で所有状態を再読込する。
                }
            }
        }

        private static bool IsOwnershipConflict(Exception exception) =>
            exception is SqlException { Number: 2601 or 2627 or 1205 } ||
            exception is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 or 1205 } };

        /// <summary>
        /// 指定ユーザーの指定映画の所有情報を取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<UserMovieOwnership?> GetAsync(Guid userId, long movieId)
        {
            return await _context.UserMovieOwnerships
                .SingleOrDefaultAsync(o => o.UserId == userId && o.MovieId == movieId)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 所有情報を追加または更新します（Upsert）。
        /// </summary>
        public async Task<UserMovieOwnership> UpsertAsync(UserMovieOwnership ownership)
        {
            var existing = await _context.UserMovieOwnerships
                .SingleOrDefaultAsync(o => o.UserId == ownership.UserId && o.MovieId == ownership.MovieId)
                .ConfigureAwait(false);

            if (existing == null)
            {
                _context.UserMovieOwnerships.Add(ownership);
            }
            else
            {
                existing.Memo = ownership.Memo;
                existing.UpdatedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync().ConfigureAwait(false);
            return existing ?? ownership;
        }

        /// <summary>
        /// 所有情報を削除します。存在しない場合は何もしません。
        /// </summary>
        public async Task DeleteAsync(Guid userId, long movieId)
        {
            var existing = await _context.UserMovieOwnerships
                .SingleOrDefaultAsync(o => o.UserId == userId && o.MovieId == movieId)
                .ConfigureAwait(false);

            if (existing != null)
            {
                _context.UserMovieOwnerships.Remove(existing);
                await _context.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 指定した所有情報リストを一括で追加または更新します（Bulk Upsert）。
        /// 事前に映画 ID の存在確認を行い、存在しない ID は NotFoundMovieIds に返します。
        /// 有効な ID に対しては既存レコードをまとめて取得し、単一の SaveChangesAsync で保存します。
        /// </summary>
        public async Task<(IList<UserMovieOwnership> Saved, IList<long> NotFoundMovieIds)> BulkUpsertAsync(
            Guid userId, IEnumerable<UserMovieOwnership> ownerships)
        {
            var ownershipList = ownerships.ToList();
            var requestedMovieIds = ownershipList.Select(o => o.MovieId).ToList();

            // 1. 対象の映画 ID が実際に存在するか一括確認
            var existingMovieIds = await _context.Movies
                .Where(m => requestedMovieIds.Contains(m.Id))
                .Select(m => m.Id)
                .ToHashSetAsync()
                .ConfigureAwait(false);

            var notFoundIds = requestedMovieIds.Where(id => !existingMovieIds.Contains(id)).ToList();
            var validOwnerships = ownershipList.Where(o => existingMovieIds.Contains(o.MovieId)).ToList();

            if (validOwnerships.Count == 0)
            {
                return (Array.Empty<UserMovieOwnership>(), notFoundIds);
            }

            // 2. 対象ユーザーの既存所有情報を一括取得
            var validMovieIds = validOwnerships.Select(o => o.MovieId).ToList();
            var existingOwnerships = await _context.UserMovieOwnerships
                .Where(o => o.UserId == userId && validMovieIds.Contains(o.MovieId))
                .ToDictionaryAsync(o => o.MovieId)
                .ConfigureAwait(false);

            // 3. 挿入 / 更新の判定（EF Core の変更追跡を利用）
            var savedOwnerships = new List<UserMovieOwnership>(validOwnerships.Count);
            foreach (var ownership in validOwnerships)
            {
                if (existingOwnerships.TryGetValue(ownership.MovieId, out var existing))
                {
                    existing.Memo = ownership.Memo;
                    existing.UpdatedAt = DateTime.UtcNow;
                    savedOwnerships.Add(existing);
                }
                else
                {
                    _context.UserMovieOwnerships.Add(ownership);
                    savedOwnerships.Add(ownership);
                }
            }

            // 4. 単一の SaveChangesAsync で一括保存
            await _context.SaveChangesAsync().ConfigureAwait(false);

            return (savedOwnerships, notFoundIds);
        }

        /// <summary>
        /// 指定ユーザーが所有している映画 ID を、指定した映画 ID リストの中から一括取得します。
        /// </summary>
        public async Task<HashSet<long>> GetOwnedMovieIdsAsync(Guid userId, IEnumerable<long> movieIds)
        {
            var idList = movieIds.ToList();
            if (idList.Count == 0)
            {
                return new HashSet<long>();
            }

            return await _context.UserMovieOwnerships
                .AsNoTracking()
                .Where(o => o.UserId == userId && idList.Contains(o.MovieId))
                .Select(o => o.MovieId)
                .ToHashSetAsync()
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 指定ユーザーが所有している映画の総数を取得します。
        /// </summary>
        public async Task<int> CountByUserAsync(Guid userId)
        {
            return await _context.UserMovieOwnerships
                .AsNoTracking()
                .CountAsync(o => o.UserId == userId)
                .ConfigureAwait(false);
        }
    }
}
