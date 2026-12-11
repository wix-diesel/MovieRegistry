using MovieRegistry.Catalog.API.Models;
using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// ジャンルに関するビジネスロジックを提供するサービスクラス。
    /// リポジトリ処理で発生した例外は <see cref="DotNext.Result{T}"/> にラップして返却します。
    /// </summary>
    public class GenreService : IGenreService
    {
        private readonly ILogger<GenreService> _logger;

        private readonly GenreRepository _genreRepository;

        private readonly GenreMapper _genreMapper;

        public GenreService(ILogger<GenreService> logger, GenreRepository genreRepository, GenreMapper genreMapper)
        {
            _logger = logger;
            _genreRepository = genreRepository;
            _genreMapper = genreMapper;
        }

        /// <summary>
        /// 全ジャンルを取得します。
        /// 正常時は <see cref="Result{List{GenreDTO}}"/> にジャンル一覧を格納して返します。
        /// 失敗時は例外情報を含む Result を返します（例外はスローしません）。
        /// </summary>
        public async Task<Result<List<GenreDTO>>> GetGenreDTOsAsync()
        {
            try
            {
                var genres = await _genreRepository.GetGenresAsync().ConfigureAwait(false);
                var genreDTOs = _genreMapper.ToDTO(genres);
                return Result.FromValue(genreDTOs);
            }
            catch (Exception ex)
            {
                // 取得時の予期しないエラーはログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while retrieving genres.");
                return Result.FromException<List<GenreDTO>>(ex);
            }
        }

        /// <summary>
        /// ジャンルを取得します。query が指定された場合は DB クエリ内で名前の部分一致フィルタを行います。
        /// </summary>
        /// <param name="query">ジャンル名の検索文字列（省略時は全件取得）。</param>
        public async Task<Result<List<GenreDTO>>> SearchGenreDTOsAsync(string? query = null)
        {
            try
            {
                var genres = await _genreRepository.SearchGenresAsync(query).ConfigureAwait(false);
                var genreDTOs = _genreMapper.ToDTO(genres);
                return Result.FromValue(genreDTOs);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while searching genres with query: {Query}.", query);
                return Result.FromException<List<GenreDTO>>(ex);
            }
        }

        /// <summary>
        /// 新しいジャンルを追加します。
        /// 成功時は追加された <see cref="GenreDTO"/> を格納した Result を返します。
        /// 失敗時は例外情報を含む Result を返します。
        /// </summary>
        /// <param name="genreDTO">追加するジャンル情報</param>
        public async Task<Result<GenreDTO>> AddGenreAsync(GenreDTO genreDTO)
        {
            try
            {
                var genre = _genreMapper.ToEntity(genreDTO);
                var addedGenre = await _genreRepository.AddGenreAsync(genre).ConfigureAwait(false);
                var addedGenreDTO = _genreMapper.ToDTO(addedGenre);
                return Result.FromValue(addedGenreDTO);
            }
            catch (Exception ex)
            {
                // 追加時のエラーをログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while adding a genre.");
                return Result.FromException<GenreDTO>(ex);
            }
        }

        /// <summary>
        /// 複数のジャンルを一括で追加します。
        /// 成功時は追加された <see cref="GenreDTO"/> のリストを格納した Result を返します。
        /// 失敗時は例外情報を含む Result を返します。
        /// </summary>
        /// <param name="genreDTOs">追加するジャンル情報のリスト</param>
        public async Task<Result<List<GenreDTO>>> AddGenresAsync(List<GenreDTO> genreDTOs)
        {
            if (genreDTOs is null || genreDTOs.Count == 0)
            {
                var ane = new ArgumentException("genreDTOs cannot be null or empty.", nameof(genreDTOs));
                _logger.LogError(ane, "AddGenresAsync called with null or empty genreDTOs.");
                return Result.FromException<List<GenreDTO>>(ane);
            }

            try
            {
                var entities = genreDTOs.Select(dto => _genreMapper.ToEntity(dto)).ToList();
                var added = await _genreRepository.AddGenresAsync(entities).ConfigureAwait(false);
                return Result.FromValue(_genreMapper.ToDTO(added));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding genres.");
                return Result.FromException<List<GenreDTO>>(ex);
            }
        }

        /// <summary>
        /// 指定したジャンル情報で既存のジャンルを更新します。
        /// 存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        /// <param name="genreDTO">更新対象のジャンル（Id を含むこと）</param>
        public async Task<Result<GenreDTO>> UpdateGenreAsync(GenreDTO genreDTO)
        {
            var genre = _genreMapper.ToEntity(genreDTO);
            try
            {
                var updatedGenre = await _genreRepository.UpdateGenreAsync(genre).ConfigureAwait(false);
                var updatedGenreDTO = _genreMapper.ToDTO(updatedGenre);
                return Result.FromValue(updatedGenreDTO);
            }
            catch (KeyNotFoundException ex)
            {
                // 対象が存在しないケースは 404 相当としてコントローラで扱うため、例外を Result に保持して返す
                _logger.LogError(ex, "Genre with ID {GenreId} not found for update.", genreDTO.Id);
                return Result.FromException<GenreDTO>(ex);
            }
            catch (Exception ex)
            {
                // その他のエラーはログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while updating Genre with ID {GenreId}.", genreDTO.Id);
                return Result.FromException<GenreDTO>(ex);
            }
        }

        /// <summary>
        /// 指定した ID のジャンルを削除します。
        /// 成功時は true を格納した Result を返します。存在しない場合やエラー時は例外情報を含む Result を返します。
        /// </summary>
        /// <param name="genreId">削除対象のジャンル ID</param>
        public async Task<Result<bool>> DeleteGenreAsync(int genreId)
        {
            try
            {
                await _genreRepository.DeleteGenreAsync(genreId).ConfigureAwait(false);
                // 成功時は true を返す
                return Result.FromValue(true);
            }
            catch (KeyNotFoundException ex)
            {
                // 対象が存在しない場合は KeyNotFoundException をラップして返す
                _logger.LogError(ex, "Genre with ID {GenreId} not found for deletion.", genreId);
                return Result.FromException<bool>(ex);
            }
            catch (Exception ex)
            {
                // その他のエラーはログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while deleting Genre with ID {GenreId}.", genreId);
                return Result.FromException<bool>(ex);
            }
        }
    }
}
