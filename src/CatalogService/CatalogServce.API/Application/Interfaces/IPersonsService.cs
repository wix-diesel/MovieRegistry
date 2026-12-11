using System.Collections.Generic;
using System.Threading.Tasks;
using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface IPersonsService
    {
        Task<Result<PersonsListDto>> GetPersonsAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null);
        Task<Result<int>> GetPersonCountAsync();
        Task<Result<PersonsListDto>> SearchPersonsByNameAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null);
        /// <summary>TMDB 人物 ID に対応する内部 ID を一括取得する。</summary>
        Task<Result<Dictionary<string, long>>> GetPersonIdsByTmdbIdsAsync(string[] ids, CancellationToken cancellationToken);

        /// <summary>TMDB ID が未登録で、名前が一致する人物の内部 ID を取得する。</summary>
        Task<Result<long?>> FindPersonIdWithoutTmdbIdAsync(string name, CancellationToken cancellationToken);

        Task<Result<PersonDetailDto>> GetPersonByIdAsync(long id);
        Task<Result<PersonDetailDto>> AddPersonAsync(PersonRegisterDto dto);
        Task<Result<List<PersonDetailDto>>> AddPersonsAsync(List<PersonRegisterDto> dtos);
        Task<Result<PersonDetailDto>> UpdatePersonAsync(PersonUpdateDto dto);
        Task<Result<bool>> DeletePersonAsync(long id);
        Task<Result<PersonDetailDto>> GetPersonByExternalIdAsync(ExternalProvider provider, string externalId);
        Task<Result<PersonMovieCreditsDto>> GetMoviesByPersonIdAsync(long personId, Guid? userId = null);

        /// <summary>
        /// 指定した人物に画像をアップロードして追加します。
        /// </summary>
        Task<Result<ImageDto>> AddPersonImageAsync(long personId, Stream fileStream, string fileName, string contentType);
    }
}
