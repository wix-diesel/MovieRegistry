using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface ISeriesRepository
    {
        Task<List<Series>> GetSeriesAsync();

        Task<List<Series>> GetSeriesByIdsAsync(IEnumerable<int> ids);

        Task<Series> GetSeriesByIdAsync(int id);

        /// <summary>収録作品と一緒にシリーズを登録します。</summary>
        Task<Series> AddSeriesAsync(Series series, IReadOnlyList<long>? movieIds = null);

        /// <summary>現在の収録作品の並び順を保存します。収録作品が一致しない場合は false を返します。</summary>
        Task<bool> SetMovieOrderAsync(int seriesId, IReadOnlyList<long> movieIds);

        Task<Series> UpdateSeriesAsync(Series series);

        Task DeleteSeriesAsync(int id);
    }
}
