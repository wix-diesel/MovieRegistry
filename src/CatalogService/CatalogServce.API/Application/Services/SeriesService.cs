using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DotNext;
using Microsoft.Extensions.Logging;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// シリーズに関するビジネスロジックを提供するサービスクラス。
    /// リポジトリ呼び出しで発生した例外は <see cref="DotNext.Result{T}"/> にラップして返却します。
    /// </summary>
    public class SeriesService : ISeriesService
    {
        private readonly ILogger<SeriesService> _logger;

        private readonly ISeriesRepository _seriesRepository;

        private readonly SeriesMapper _mapper;

        private readonly IFileStorageService? _fileStorageService;

        public SeriesService(ILogger<SeriesService> logger, ISeriesRepository seriesRepository, SeriesMapper mapper, IFileStorageService? fileStorageService = null)
        {
            _logger = logger;
            _seriesRepository = seriesRepository;
            _mapper = mapper;
            _fileStorageService = fileStorageService;
        }

        /// <summary>
        /// 全シリーズを取得します。
        /// 成功時は <see cref="Result{List{SeriesDTO}}"/> に SeriesDTO のリストを格納して返します。
        /// 失敗時は例外情報を含む Result を返します（例外はスローしません）。
        /// </summary>
        public async Task<Result<List<SeriesDTO>>> GetSeriesAsync()
        {
            try
            {
                var seriesList = await _seriesRepository.GetSeriesAsync().ConfigureAwait(false);
                var dtos = seriesList.Select(_mapper.ToDTO).ToList();
                return Result.FromValue(dtos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving series.");
                return Result.FromException<List<SeriesDTO>>(ex);
            }
        }

        /// <summary>
        /// 指定した ID のシリーズを取得します。
        /// 存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        public async Task<Result<SeriesDTO>> GetSeriesByIdAsync(long id)
        {
            try
            {
                var entity = await _seriesRepository.GetSeriesByIdAsync((int)id).ConfigureAwait(false);
                if (entity == null)
                {
                    var knf = new KeyNotFoundException($"Series with ID {id} not found.");
                    _logger.LogWarning(knf, "Series with ID {SeriesId} not found.", id);
                    return Result.FromException<SeriesDTO>(knf);
                }

                return Result.FromValue(_mapper.ToDTO(entity));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving series with ID {SeriesId}.", id);
                return Result.FromException<SeriesDTO>(ex);
            }
        }

        /// <summary>
        /// 新しいシリーズを追加します。
        /// 成功時は追加された <see cref="SeriesDTO"/> を格納した Result を返します。
        /// 失敗時は例外情報を含む Result を返します。
        /// </summary>
        public async Task<Result<SeriesDTO>> AddSeriesAsync(SeriesDTO SeriesDTO)
        {
            try
            {
                var entity = _mapper.ToEntity(SeriesDTO);
                var added = await _seriesRepository.AddSeriesAsync(entity, SeriesDTO.MovieIds).ConfigureAwait(false);
                var dto = _mapper.ToDTO(added);
                dto.MovieCount = SeriesDTO.MovieIds?.Count ?? 0;
                return Result.FromValue(dto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding a series.");
                return Result.FromException<SeriesDTO>(ex);
            }
        }

        /// <summary>
        /// 収録作品の並び順を保存します。
        /// </summary>
        public async Task<Result<bool>> SetMovieOrderAsync(int seriesId, IReadOnlyList<long> movieIds)
        {
            try
            {
                var updated = await _seriesRepository.SetMovieOrderAsync(seriesId, movieIds).ConfigureAwait(false);
                return Result.FromValue(updated);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "シリーズ {SeriesId} の並び順を保存できませんでした。", seriesId);
                return Result.FromException<bool>(ex);
            }
        }

        /// <summary>
        /// 指定された SeriesDTO の内容で既存シリーズを更新します。
        /// 存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        public async Task<Result<SeriesDTO>> UpdateSeriesAsync(SeriesDTO SeriesDTO)
        {
            try
            {
                var entity = _mapper.ToEntity(SeriesDTO);
                var updated = await _seriesRepository.UpdateSeriesAsync(entity).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(updated));
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "Series with ID {SeriesId} not found for update.", SeriesDTO.Id);
                return Result.FromException<SeriesDTO>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while updating Series with ID {SeriesId}.", SeriesDTO.Id);
                return Result.FromException<SeriesDTO>(ex);
            }
        }

        /// <summary>
        /// 指定した ID のシリーズを削除します。
        /// 成功時は true を格納した Result を返します。存在しない場合やエラー時は例外情報を含む Result を返します。
        /// </summary>
        public async Task<Result<bool>> DeleteSeriesAsync(int id)
        {
            try
            {
                await _seriesRepository.DeleteSeriesAsync(id).ConfigureAwait(false);
                return Result.FromValue(true);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "Series with ID {SeriesId} not found for deletion.", id);
                return Result.FromException<bool>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while deleting Series with ID {SeriesId}.", id);
                return Result.FromException<bool>(ex);
            }
        }

        /// <summary>
        /// 指定したシリーズに画像をアップロードして PosterPath または BackdropPath を更新します。
        /// FileStorage サービスが設定されていない場合はエラーを返します。
        /// </summary>
        /// <param name="imageType">"backdrop" を指定すると BackdropPath を、それ以外は PosterPath を更新する</param>
        public async Task<Result<SeriesDTO>> AddSeriesImageAsync(int seriesId, Stream fileStream, string contentType, string? imageType = null)
        {
            if (_fileStorageService is null)
            {
                var ex = new InvalidOperationException("FileStorage サービスが設定されていません。");
                _logger.LogError(ex, "AddSeriesImageAsync called but IFileStorageService is not registered.");
                return Result.FromException<SeriesDTO>(ex);
            }

            try
            {
                var entity = await _seriesRepository.GetSeriesByIdAsync(seriesId).ConfigureAwait(false);
                if (entity is null)
                {
                    return Result.FromException<SeriesDTO>(new KeyNotFoundException($"Series with ID {seriesId} not found."));
                }

                var normalizedContentType = contentType.Trim().ToLowerInvariant();
                var extension = normalizedContentType switch
                {
                    "image/jpeg" or "image/jpg" => ".jpg",
                    "image/png" => ".png",
                    "image/bmp" => ".bmp",
                    "image/webp" => ".webp",
                    _ => null,
                };
                if (extension is null)
                {
                    return Result.FromException<SeriesDTO>(new ArgumentException("対応していない画像形式です。", nameof(contentType)));
                }

                // 元ファイル名を保存先に使わず、シリーズごとに一意なキーを生成する。
                var storagePath = $"series/{seriesId}/{Guid.NewGuid():N}{extension}";
                var storedUrl = await _fileStorageService.UploadImageAsync(fileStream, storagePath, normalizedContentType).ConfigureAwait(false);
                if (storedUrl is null)
                {
                    var ex = new InvalidOperationException("FileStorage への画像アップロードに失敗しました。");
                    _logger.LogError(ex, "Failed to upload image for series {SeriesId} to FileStorage.", seriesId);
                    return Result.FromException<SeriesDTO>(ex);
                }

                if (string.Equals(imageType, "backdrop", StringComparison.OrdinalIgnoreCase))
                {
                    entity.BackdropPath = storedUrl;
                }
                else
                {
                    entity.PosterPath = storedUrl;
                }

                var updated = await _seriesRepository.UpdateSeriesAsync(entity).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(updated));
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "Series with ID {SeriesId} not found when adding image.", seriesId);
                return Result.FromException<SeriesDTO>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding image for series {SeriesId}.", seriesId);
                return Result.FromException<SeriesDTO>(ex);
            }
        }

    }
}

