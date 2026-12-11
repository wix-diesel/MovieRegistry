using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface IPersonsRepository
    {
        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        Task<List<Person>> GetPersonsAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null);

        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        Task<int> GetPersonCountAsync(long? tagId = null);

        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        Task<int> GetSearchPersonCountAsync(string query, long? tagId = null);

        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        Task<List<Person>> SearchPersonsByNameAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null);

        /// <summary>TMDB 人物 ID に対応する内部 ID を一括取得する。</summary>
        Task<Dictionary<string, long>> GetPersonIdsByTmdbIdsAsync(string[] ids, CancellationToken cancellationToken);

        /// <summary>TMDB ID が未登録で、名前が一致する人物の内部 ID を取得する。</summary>
        Task<long?> FindPersonIdWithoutTmdbIdAsync(string name, CancellationToken cancellationToken);

        Task<Person> GetPersonByIdAsync(long id);

        Task<Person> AddPersonAsync(Person person);

        Task<List<Person>> AddPersonsAsync(IEnumerable<Person> persons);

        Task<Person> UpdatePersonAsync(Person person);

        Task DeletePersonAsync(long id);

        Task<Person> GetPersonByExternalIdAsync(ExternalProvider provider, string externalId);

        Task<List<MovieCredit>> GetMoviesByPersonIdAsync(long personId);

        /// <summary>
        /// 指定した人物に画像を追加します。成功時は追加した Image エンティティを返します。
        /// </summary>
        Task<Domain.Entities.Image> AddPersonImageAsync(long personId, string imageUrl);

        /// <summary>
        /// 指定した人物に画像レコードを作成します（Path は後から更新します）。
        /// </summary>
        Task<Domain.Entities.Image> CreatePersonImageAsync(long personId, Domain.Entities.ImageSource source);

        /// <summary>
        /// 指定した画像レコードの Path を更新します。
        /// </summary>
        Task UpdateImagePathAsync(long imageId, string path);

        /// <summary>
        /// 指定した画像レコードを削除します（ストレージロールバック用）。
        /// </summary>
        Task DeleteImageByIdAsync(long imageId);

        /// <summary>
        /// 指定した ID の画像エンティティを取得します。見つからない場合は null を返します。
        /// </summary>
        Task<Domain.Entities.Image?> GetImageByIdAsync(long imageId);

        /// <summary>
        /// 指定した人物のタグ割り当てを、指定した ID の集合で置き換えます。
        /// </summary>
        Task SetPersonTagsAsync(long personId, IEnumerable<long> tagIds);
    }
}
