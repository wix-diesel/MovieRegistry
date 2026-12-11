using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// 名前をキーとするマスタデータの一括追加処理を提供する。
    /// ジャンル・タグ・制作会社で同じロジックが重複していたため共通化した。
    /// </summary>
    public static class NamedEntityBulkAdd
    {
        /// <summary>
        /// 名前をキーに既存レコードを解決しつつ一括で追加します。
        /// 既に同名のレコードがある場合は新規作成せず既存を返します。
        /// 名前が空または空白のみのエンティティは無視されます。
        /// </summary>
        /// <remarks>
        /// 既存レコードとの照合は DB 側のクエリで行うため、大文字小文字を区別するかは
        /// データベースのコレーション設定に従います（SQL Server の既定は区別しない）。
        /// 同一入力内の重複判定はメモリ上で行うため、常に大文字小文字を区別しません。
        /// </remarks>
        /// <param name="db">保存に使う DbContext</param>
        /// <param name="set">対象のエンティティセット</param>
        /// <param name="entities">追加候補のエンティティ</param>
        /// <param name="scopeFilter">
        /// 既存レコードの検索範囲を絞り込む追加条件（例: タグの種別スコープ）。
        /// 指定した場合、この条件を満たすレコードのみを既存として扱います。
        /// </param>
        /// <returns>
        /// 既存または新規のエンティティのリスト。名前が空・空白のみの要素は除外されるため、
        /// 入力と件数が一致するとは限りません。除外されなかった要素については入力順を保ちます。
        /// </returns>
        public static async Task<List<TEntity>> ExecuteAsync<TEntity>(
            DbContext db,
            DbSet<TEntity> set,
            IEnumerable<TEntity>? entities,
            System.Linq.Expressions.Expression<Func<TEntity, bool>>? scopeFilter = null)
            where TEntity : class, INamedEntity
        {
            if (entities is null)
            {
                return new List<TEntity>();
            }

            var candidates = entities
                .Where(entity => entity is not null && !string.IsNullOrWhiteSpace(entity.Name))
                .ToList();

            if (candidates.Count == 0)
            {
                return new List<TEntity>();
            }

            var names = candidates
                .Select(entity => entity.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var existingQuery = set.Where(entity => names.Contains(entity.Name));
            if (scopeFilter is not null)
            {
                existingQuery = existingQuery.Where(scopeFilter);
            }

            var existing = await existingQuery
                .ToListAsync()
                .ConfigureAwait(false);

            // 同名レコードが複数ある場合は先頭を採用する
            var byName = existing
                .GroupBy(entity => entity.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            var result = new List<TEntity>(candidates.Count);
            var toAdd = new List<TEntity>();

            foreach (var candidate in candidates)
            {
                if (byName.TryGetValue(candidate.Name, out var found))
                {
                    result.Add(found);
                    continue;
                }

                toAdd.Add(candidate);
                // 同じ入力内に同名が複数あった場合に二重登録しない
                byName[candidate.Name] = candidate;
                result.Add(candidate);
            }

            if (toAdd.Count > 0)
            {
                await set.AddRangeAsync(toAdd).ConfigureAwait(false);
                await db.SaveChangesAsync().ConfigureAwait(false);
            }

            return result;
        }
    }
}
