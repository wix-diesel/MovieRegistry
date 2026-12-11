using DotNext;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// 人物・映画画像の保存・登録・削除を担うサービス実装。
    /// </summary>
    public class ImageService : IImageService
    {
        private readonly ILogger<ImageService> _logger;
        private readonly IPersonsRepository _personsRepo;
        private readonly IMovieRepository _movieRepo;
        private readonly IMovieCacheService _movieCache;
        private readonly IFileStorageService _fileStorageService;
        private readonly IImageUploadDispatcher _imageUploadDispatcher;
        private readonly IHttpContextAccessor _httpContextAccessor;

        /// <summary>
        /// <see cref="ImageService"/> のコンストラクタ。
        /// </summary>
        public ImageService(
            ILogger<ImageService> logger,
            IPersonsRepository personsRepo,
            IMovieRepository movieRepo,
            IMovieCacheService movieCache,
            IFileStorageService fileStorageService,
            IImageUploadDispatcher imageUploadDispatcher,
            IHttpContextAccessor httpContextAccessor)
        {
            _logger = logger;
            _personsRepo = personsRepo;
            _movieRepo = movieRepo;
            _movieCache = movieCache;
            _fileStorageService = fileStorageService;
            _imageUploadDispatcher = imageUploadDispatcher;
            _httpContextAccessor = httpContextAccessor;
        }

        /// <inheritdoc />
        public async Task<Result<ImageDto>> SaveFromFileAsync(long personId, Microsoft.AspNetCore.Http.IFormFile file)
        {
            Domain.Entities.Image? image = null;
            try
            {
                await using var stream = await RawImageUpload.ReadAsync(file,
                    _httpContextAccessor.HttpContext?.RequestAborted ?? default).ConfigureAwait(false);

                // DB-first: まずDBにImageレコードを保存してIDを取得する
                image = await _personsRepo.CreatePersonImageAsync(personId, ImageSource.LocalStorage).ConfigureAwait(false);

                var storedUrl = await _imageUploadDispatcher.StageAsync(stream, file.ContentType, "persons", personId, image,
                    _httpContextAccessor.HttpContext?.RequestAborted ?? default).ConfigureAwait(false);

                if (storedUrl is null)
                {
                    // ストレージ保存失敗 → DBレコードをロールバックする
                    await _personsRepo.DeleteImageByIdAsync(image.Id).ConfigureAwait(false);
                    var ex = new InvalidOperationException("ストレージへの画像保存に失敗しました。");
                    _logger.LogError(ex, "PersonId={PersonId} の画像保存中にストレージエラーが発生しました。", personId);
                    return Result.FromException<ImageDto>(ex);
                }

                // DBのPathを更新する
                await _personsRepo.UpdateImagePathAsync(image.Id, storedUrl).ConfigureAwait(false);

                var dto = new ImageDto
                {
                    Id = image.Id,
                    Path = storedUrl,
                    ProcessingStatus = "Pending",
                    Description = image.Description,
                    Source = ImageSource.LocalStorage.ToString(),
                };
                return Result.FromValue(dto);
            }
            catch (ArgumentException ex) when (image is null)
            {
                return Result.FromException<ImageDto>(ex);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "PersonId={PersonId} の人物が見つかりませんでした。", personId);
                return Result.FromException<ImageDto>(ex);
            }
            catch (Exception ex)
            {
                // DBレコードが作成済みの場合はロールバックする
                if (image is not null)
                {
                    try
                    {
                        await _personsRepo.DeleteImageByIdAsync(image.Id).ConfigureAwait(false);
                    }
                    catch (Exception rollbackEx)
                    {
                        _logger.LogError(rollbackEx, "DBロールバック中にエラーが発生しました。ImageId={ImageId}", image.Id);
                    }
                }

                _logger.LogError(ex, "PersonId={PersonId} の画像保存中にエラーが発生しました。", personId);
                return Result.FromException<ImageDto>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<ImageDto>> SaveExternalUrlAsync(long personId, string url)
        {
            if (!Uri.IsWellFormedUriString(url, UriKind.Absolute))
            {
                return Result.FromException<ImageDto>(
                    new ArgumentException($"無効な URL 形式です: {url}"));
            }

            try
            {
                var image = await _personsRepo.CreatePersonImageAsync(personId, ImageSource.External).ConfigureAwait(false);
                await _personsRepo.UpdateImagePathAsync(image.Id, url).ConfigureAwait(false);

                var dto = new ImageDto
                {
                    Id = image.Id,
                    Path = url,
                    Description = image.Description,
                    Source = ImageSource.External.ToString(),
                };
                return Result.FromValue(dto);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "PersonId={PersonId} の人物が見つかりませんでした。", personId);
                return Result.FromException<ImageDto>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PersonId={PersonId} の外部URL登録中にエラーが発生しました。", personId);
                return Result.FromException<ImageDto>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<ImageDto>> SaveMovieImageFromFileAsync(long movieId, Microsoft.AspNetCore.Http.IFormFile file, string? description = null)
        {
            Domain.Entities.Image? image = null;
            try
            {
                await using var stream = await RawImageUpload.ReadAsync(file,
                    _httpContextAccessor.HttpContext?.RequestAborted ?? default).ConfigureAwait(false);

                // DB-first: まずDBにImageレコードを保存してIDを取得する
                image = await _movieRepo.CreateMovieImageAsync(movieId, ImageSource.LocalStorage, description).ConfigureAwait(false);

                var storedUrl = await _imageUploadDispatcher.StageAsync(stream, file.ContentType, "movies", movieId, image,
                    _httpContextAccessor.HttpContext?.RequestAborted ?? default).ConfigureAwait(false);

                if (storedUrl is null)
                {
                    // ストレージ保存失敗 → DBレコードをロールバックする
                    await _movieRepo.DeleteImageByIdAsync(image.Id).ConfigureAwait(false);
                    var ex = new InvalidOperationException("ストレージへの画像保存に失敗しました。");
                    _logger.LogError(ex, "MovieId={MovieId} の画像保存中にストレージエラーが発生しました。", movieId);
                    return Result.FromException<ImageDto>(ex);
                }

                // DBのPathを更新する
                await _movieRepo.UpdateImagePathAsync(image.Id, storedUrl).ConfigureAwait(false);
                await InvalidateMovieCacheAsync(movieId).ConfigureAwait(false);

                var dto = new ImageDto
                {
                    Id = image.Id,
                    Path = storedUrl,
                    ProcessingStatus = "Pending",
                    Description = image.Description,
                    Source = ImageSource.LocalStorage.ToString(),
                };
                return Result.FromValue(dto);
            }
            catch (ArgumentException ex) when (image is null)
            {
                return Result.FromException<ImageDto>(ex);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "MovieId={MovieId} の映画が見つかりませんでした。", movieId);
                return Result.FromException<ImageDto>(ex);
            }
            catch (Exception ex)
            {
                // DBレコードが作成済みの場合はロールバックする
                if (image is not null)
                {
                    try
                    {
                        await _movieRepo.DeleteImageByIdAsync(image.Id).ConfigureAwait(false);
                    }
                    catch (Exception rollbackEx)
                    {
                        _logger.LogError(rollbackEx, "DBロールバック中にエラーが発生しました。ImageId={ImageId}", image.Id);
                    }
                }

                _logger.LogError(ex, "MovieId={MovieId} の画像保存中にエラーが発生しました。", movieId);
                return Result.FromException<ImageDto>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<ImageDto>> SaveMovieExternalUrlAsync(long movieId, string url, string? description = null)
        {
            if (!Uri.IsWellFormedUriString(url, UriKind.Absolute))
            {
                return Result.FromException<ImageDto>(
                    new ArgumentException($"無効な URL 形式です: {url}"));
            }

            try
            {
                var image = await _movieRepo.CreateMovieImageAsync(movieId, ImageSource.External, description).ConfigureAwait(false);
                await _movieRepo.UpdateImagePathAsync(image.Id, url).ConfigureAwait(false);
                await InvalidateMovieCacheAsync(movieId).ConfigureAwait(false);

                var dto = new ImageDto
                {
                    Id = image.Id,
                    Path = url,
                    Description = image.Description,
                    Source = ImageSource.External.ToString(),
                };
                return Result.FromValue(dto);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "MovieId={MovieId} の映画が見つかりませんでした。", movieId);
                return Result.FromException<ImageDto>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MovieId={MovieId} の外部URL登録中にエラーが発生しました。", movieId);
                return Result.FromException<ImageDto>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<ImageDto>> UpdateMovieImageDescriptionAsync(long movieId, long imageId, string? description)
        {
            try
            {
                var image = await _movieRepo.GetMovieImageByIdAsync(movieId, imageId).ConfigureAwait(false);
                if (image is null)
                {
                    return Result.FromException<ImageDto>(
                        new KeyNotFoundException($"Image (Id={imageId}) is not linked to movie (Id={movieId})."));
                }

                await _movieRepo.UpdateImageDescriptionAsync(imageId, description).ConfigureAwait(false);
                await InvalidateMovieCacheAsync(movieId).ConfigureAwait(false);

                var dto = new ImageDto
                {
                    Id = image.Id,
                    Path = image.Path,
                    ProcessingStatus = image.ProcessingStatus,
                    ProcessingError = image.ProcessingError,
                    Description = description,
                    Source = image.Source.ToString(),
                };
                return Result.FromValue(dto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MovieId={MovieId} の画像種別更新中にエラーが発生しました。ImageId={ImageId}", movieId, imageId);
                return Result.FromException<ImageDto>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<bool>> DeleteMovieImageAsync(long movieId, long imageId)
        {
            try
            {
                var image = await _movieRepo.GetMovieImageByIdAsync(movieId, imageId).ConfigureAwait(false);
                if (image is null)
                {
                    return Result.FromException<bool>(
                        new KeyNotFoundException($"Image (Id={imageId}) is not linked to movie (Id={movieId})."));
                }

                // DBレコードを先に削除し、ストレージ管理画像はファイルも削除する
                await _movieRepo.DeleteImageByIdAsync(imageId).ConfigureAwait(false);

                if (image.Source == ImageSource.LocalStorage)
                {
                    var deleted = await _fileStorageService.DeleteImageAsync(image.Path).ConfigureAwait(false);
                    if (!deleted)
                    {
                        // DBレコードは削除済みのため、ストレージ削除失敗はログのみで成功扱いとする
                        _logger.LogWarning("ストレージ上の画像削除に失敗しました。ImageId={ImageId}, Path={Path}", imageId, image.Path);
                    }
                }

                await InvalidateMovieCacheAsync(movieId).ConfigureAwait(false);
                return Result.FromValue(true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MovieId={MovieId} の画像削除中にエラーが発生しました。ImageId={ImageId}", movieId, imageId);
                return Result.FromException<bool>(ex);
            }
        }

        /// <summary>
        /// 画像変更後に映画詳細キャッシュを無効化します。
        /// </summary>
        private async Task InvalidateMovieCacheAsync(long movieId)
        {
            var externalIds = await _movieRepo.GetExternalIdsByMovieIdAsync(movieId).ConfigureAwait(false);
            await _movieCache.InvalidateAsync(movieId, externalIds).ConfigureAwait(false);
        }
    }
}
