using System.Collections.Generic;
using System.Threading.Tasks;
using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface IGenreService
    {
        Task<Result<List<GenreDTO>>> GetGenreDTOsAsync();
        /// <summary>
        /// ジャンルを取得します。query が指定された場合は名前で部分一致フィルタを行います。
        /// </summary>
        Task<Result<List<GenreDTO>>> SearchGenreDTOsAsync(string? query = null);
        Task<Result<GenreDTO>> AddGenreAsync(GenreDTO genreDTO);
        Task<Result<List<GenreDTO>>> AddGenresAsync(List<GenreDTO> genreDTOs);
        Task<Result<GenreDTO>> UpdateGenreAsync(GenreDTO genreDTO);
        Task<Result<bool>> DeleteGenreAsync(int genreId);
    }
}
