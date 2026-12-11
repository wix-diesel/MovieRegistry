using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface ISeriesService
    {
        Task<Result<List<SeriesDTO>>> GetSeriesAsync();
        Task<Result<SeriesDTO>> GetSeriesByIdAsync(long id);
        Task<Result<SeriesDTO>> AddSeriesAsync(SeriesDTO SeriesDTO);
        Task<Result<SeriesDTO>> UpdateSeriesAsync(SeriesDTO SeriesDTO);
        Task<Result<bool>> DeleteSeriesAsync(int id);

        /// <summary>現在の収録作品の並び順を保存します。</summary>
        Task<Result<bool>> SetMovieOrderAsync(int seriesId, IReadOnlyList<long> movieIds);

        /// <summary>
        /// 指定したシリーズに画像をアップロードして PosterPath または BackdropPath を更新します。
        /// FileStorage サービスが設定されていない場合はエラーを返します。
        /// </summary>
        /// <param name="imageType">"backdrop" を指定すると BackdropPath を、それ以外は PosterPath を更新する</param>
        Task<Result<SeriesDTO>> AddSeriesImageAsync(int seriesId, Stream fileStream, string contentType, string? imageType = null);
    }
}
