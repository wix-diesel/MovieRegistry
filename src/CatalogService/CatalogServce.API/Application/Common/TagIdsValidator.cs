using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Common
{
    /// <summary>
    /// 映画・人物へのタグ割り当て時の検証を行う共通ヘルパー。
    /// </summary>
    public static class TagIdsValidator
    {
        /// <summary>
        /// タグIDリストを検証します。重複を除去し、全件が存在すること・全件の Kind が期待値と一致することを確認します。
        /// 検証に失敗した場合は理由を含む例外を返します（成功時は null）。重複除去後の ID リストもあわせて返します。
        /// </summary>
        /// <param name="tagRepository">タグの存在・種別を照会するリポジトリ</param>
        /// <param name="tagIds">検証対象のタグID一覧</param>
        /// <param name="expectedKind">許容する種別</param>
        public static async Task<(Exception? Error, List<long> NormalizedIds)> ValidateAsync(
            TagRepository tagRepository, List<long> tagIds, TagKind expectedKind)
        {
            var distinctIds = tagIds.Distinct().ToList();
            if (distinctIds.Count == 0)
            {
                return (null, distinctIds);
            }

            var found = await tagRepository.GetTagsByIdsAsync(distinctIds).ConfigureAwait(false);
            var foundIds = found.Select(t => t.Id).ToHashSet();
            var missingIds = distinctIds.Where(id => !foundIds.Contains(id)).ToList();
            if (missingIds.Count > 0)
            {
                return (new ArgumentException($"指定されたタグ (Id={string.Join(",", missingIds)}) は存在しません。", nameof(tagIds)), distinctIds);
            }

            var mismatchedKind = found.Where(t => t.Kind != expectedKind).ToList();
            if (mismatchedKind.Count > 0)
            {
                return (new ArgumentException($"種別が {expectedKind} でないタグ (Id={string.Join(",", mismatchedKind.Select(t => t.Id))}) は指定できません。", nameof(tagIds)), distinctIds);
            }

            return (null, distinctIds);
        }
    }
}
