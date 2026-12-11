using DotNext;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// PersonsRepository を利用して Person の追加/取得/更新/削除を提供するサービス。
    /// 戻り値は DotNext.Result{T} を利用。リスト取得は PersonSummaryDto、個別操作は PersonDetailDto を返す。
    /// </summary>
    public class PersonsService : IPersonsService
    {
        private readonly ILogger<PersonsService> _logger;
        private readonly IPersonsRepository _personsRepo;
        private readonly PersonMapper _mapper;
        private readonly IFileStorageService? _fileStorageService;
        private readonly IPersonCacheService _cache;
        private readonly IImageService? _imageService;
        private readonly IUserMovieOwnershipRepository? _ownershipRepository;
        private readonly IUserMovieReviewRepository? _reviewRepository;
        private readonly TagRepository _tagRepository;

        public PersonsService(ILogger<PersonsService> logger, IPersonsRepository personsRepo, PersonMapper mapper, IPersonCacheService cache, TagRepository tagRepository, IFileStorageService? fileStorageService = null, IImageService? imageService = null, IUserMovieOwnershipRepository? ownershipRepository = null, IUserMovieReviewRepository? reviewRepository = null)
        {
            _logger = logger;
            _personsRepo = personsRepo;
            _mapper = mapper;
            _cache = cache;
            _tagRepository = tagRepository;
            _fileStorageService = fileStorageService;
            _imageService = imageService;
            _ownershipRepository = ownershipRepository;
            _reviewRepository = reviewRepository;
        }

        /// <summary>
        /// 全 Person を取得して PersonsListDto で返します。
        /// </summary>
        public async Task<Result<PersonsListDto>> GetPersonsAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null)
        {
            try
            {
                var persons = await _personsRepo.GetPersonsAsync(skip, take, sortBy, sortOrder, userId, tagId).ConfigureAwait(false);
                var totalCount = await _personsRepo.GetPersonCountAsync(tagId).ConfigureAwait(false);
                var dtoList = persons.Select(p => MapToSummaryDto(p)).ToList();

                var result = new PersonsListDto
                {
                    Page = take == 0 ? 1 : (skip / take) + 1,
                    TotalPage = take == 0 || totalCount == 0 ? 1 : (int)Math.Ceiling((double)totalCount / take),
                    TotalResults = totalCount,
                    Results = dtoList
                };
                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving persons.");
                return Result.FromException<PersonsListDto>(ex);
            }
        }

        /// <summary>
        /// 全 Person の件数を返します。
        /// </summary>
        public async Task<Result<int>> GetPersonCountAsync()
        {
            try
            {
                var count = await _personsRepo.GetPersonCountAsync().ConfigureAwait(false);
                return Result.FromValue(count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving person count.");
                return Result.FromException<int>(ex);
            }
        }

        /// <summary>
        /// 名前で Person を検索して PersonsListDto で返します。
        /// 検索は Name と EnglishName の部分一致で行います。
        /// </summary>
        /// <param name="query">検索文字列</param>
        /// <param name="skip">スキップ件数。既定値 0。</param>
        /// <param name="take">取得最大件数。既定値 50。</param>
        public async Task<Result<PersonsListDto>> SearchPersonsByNameAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                var ane = new ArgumentException("Search query cannot be null or empty.", nameof(query));
                _logger.LogError(ane, "SearchPersonsByNameAsync called with null or empty query.");
                return Result.FromException<PersonsListDto>(ane);
            }

            try
            {
                var persons = await _personsRepo.SearchPersonsByNameAsync(query, skip, take, sortBy, sortOrder, userId, tagId).ConfigureAwait(false);
                var totalCount = await _personsRepo.GetSearchPersonCountAsync(query, tagId).ConfigureAwait(false);
                var dtoList = persons.Select(p => MapToSummaryDto(p)).ToList();

                var result = new PersonsListDto
                {
                    Page = take == 0 ? 1 : (skip / take) + 1,
                    TotalPage = take == 0 || totalCount == 0 ? 1 : (int)Math.Ceiling((double)totalCount / take),
                    TotalResults = totalCount,
                    Results = dtoList
                };
                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while searching persons with query: {Query}.", query);
                return Result.FromException<PersonsListDto>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<Dictionary<string, long>>> GetPersonIdsByTmdbIdsAsync(string[] ids, CancellationToken cancellationToken)
        {
            try
            {
                return Result.FromValue(await _personsRepo.GetPersonIdsByTmdbIdsAsync(ids, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "TMDB 人物 ID の一括照合に失敗しました。");
                return Result.FromException<Dictionary<string, long>>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<long?>> FindPersonIdWithoutTmdbIdAsync(string name, CancellationToken cancellationToken)
        {
            try
            {
                return Result.FromValue(await _personsRepo.FindPersonIdWithoutTmdbIdAsync(name, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "TMDB ID が未登録の人物の照合に失敗しました。");
                return Result.FromException<long?>(ex);
            }
        }

        /// <summary>
        /// 指定 ID の Person を取得して PersonDetailDto で返します。
        /// キャッシュにヒットした場合はキャッシュから返します。
        /// 存在しない場合は KeyNotFoundException を Result に含めて返します。
        /// </summary>
        public async Task<Result<PersonDetailDto>> GetPersonByIdAsync(long id)
        {
            try
            {
                // キャッシュから取得を試みる
                var cachedDto = await _cache.GetByIdAsync(id).ConfigureAwait(false);
                if (cachedDto is not null)
                {
                    _logger.LogDebug("人物詳細をキャッシュから取得しました。PersonId={PersonId}", id);
                    return Result.FromValue(cachedDto);
                }

                var person = await _personsRepo.GetPersonByIdAsync(id).ConfigureAwait(false);
                var dto = ToNormalizedDetailDto(person);

                // キャッシュに保存する
                await _cache.SetByIdAsync(id, dto).ConfigureAwait(false);

                return Result.FromValue(dto);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "Person with ID {PersonId} not found.", id);
                return Result.FromException<PersonDetailDto>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving person with ID {PersonId}.", id);
                return Result.FromException<PersonDetailDto>(ex);
            }
        }

        /// <summary>
        /// 新しい Person を追加します。成功時は追加結果の PersonDetailDto を返します。
        /// </summary>
        public async Task<Result<PersonDetailDto>> AddPersonAsync(PersonRegisterDto dto)
        {
            if (dto is null)
            {
                var ane = new ArgumentNullException(nameof(dto));
                _logger.LogError(ane, "AddPersonAsync called with null dto.");
                return Result.FromException<PersonDetailDto>(ane);
            }

            try
            {
                var entity = _mapper.ToEntity(dto);
                var added = await _personsRepo.AddPersonAsync(entity).ConfigureAwait(false);
                var resultDto = ToNormalizedDetailDto(added);
                return Result.FromValue(resultDto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding a person.");
                return Result.FromException<PersonDetailDto>(ex);
            }
        }

        /// <summary>
        /// 複数の Person を一括で追加します。成功時は追加結果の PersonDetailDto のリストを返します。
        /// </summary>
        public async Task<Result<List<PersonDetailDto>>> AddPersonsAsync(List<PersonRegisterDto> dtos)
        {
            if (dtos is null || dtos.Count == 0)
            {
                var ane = new ArgumentException("dtos cannot be null or empty.", nameof(dtos));
                _logger.LogError(ane, "AddPersonsAsync called with null or empty dtos.");
                return Result.FromException<List<PersonDetailDto>>(ane);
            }

            try
            {
                var entities = dtos.Select(dto => _mapper.ToEntity(dto)).ToList();
                var added = await _personsRepo.AddPersonsAsync(entities).ConfigureAwait(false);
                var resultDtos = added.Select(p => ToNormalizedDetailDto(p)).ToList();
                return Result.FromValue(resultDtos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding persons.");
                return Result.FromException<List<PersonDetailDto>>(ex);
            }
        }

        /// <summary>
        /// 既存 Person を更新します。成功時は更新後の PersonDetailDto を返します。
        /// 存在しない場合は KeyNotFoundException を Result に含めて返します。
        /// </summary>
        public async Task<Result<PersonDetailDto>> UpdatePersonAsync(PersonUpdateDto dto)
        {
            if (dto is null)
            {
                var ane = new ArgumentNullException(nameof(dto));
                _logger.LogError(ane, "UpdatePersonAsync called with null dto.");
                return Result.FromException<PersonDetailDto>(ane);
            }

            try
            {
                // 更新前の外部IDを退避し、変更・削除されたキーもキャッシュ無効化できるようにする
                var existing = await _personsRepo.GetPersonByIdAsync(dto.Id).ConfigureAwait(false);

                // タグは保存前に検証する（存在しない ID・種別不一致は 400 として扱う）
                List<long>? normalizedTagIds = null;
                if (dto.TagIds is not null)
                {
                    var (tagError, normalized) = await TagIdsValidator.ValidateAsync(_tagRepository, dto.TagIds, TagKind.Person).ConfigureAwait(false);
                    if (tagError is not null)
                    {
                        return Result.FromException<PersonDetailDto>(tagError);
                    }
                    normalizedTagIds = normalized;
                }

                var preUpdateExternalIds = existing?.ExternalIds?.ToList() ?? [];
                var existingImages = existing?.Images?.ToList() ?? [];
                foreach (var requestedImage in dto.ImageUrls ?? [])
                {
                    if (requestedImage.Id is not > 0) continue;
                    var storedImage = existingImages.FirstOrDefault(image => image.Id == requestedImage.Id);
                    if (storedImage is null ||
                        (storedImage.Source == ImageSource.LocalStorage && storedImage.Path != requestedImage.Path))
                    {
                        return Result.FromException<PersonDetailDto>(new ArgumentException("管理画像の保存先を変更することはできません。"));
                    }
                }
                var requestedImageIds = dto.ImageUrls?
                    .Where(v => v.Id.HasValue)
                    .Select(v => v.Id!.Value)
                    .ToHashSet() ?? [];
                var removedImages = existingImages
                    .Where(v => v.Id > 0 && !requestedImageIds.Contains(v.Id))
                    .ToList();

                // 削除対象が LocalStorage 画像の場合は、DB 更新前にストレージ側も削除する
                // External 画像は DB レコードのみ削除し、ストレージには触れない
                foreach (var removedImage in removedImages)
                {
                    if (removedImage.Source != ImageSource.LocalStorage)
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(removedImage.Path))
                    {
                        continue;
                    }

                    if (_fileStorageService is null)
                    {
                        var ex = new InvalidOperationException("FileStorage 画像の削除に必要なサービスが設定されていません。FileStorageService の設定を確認してください。");
                        _logger.LogError(ex, "Failed to delete FileStorage image before updating person {PersonId}. ImagePath: {ImagePath}", dto.Id, removedImage.Path);
                        return Result.FromException<PersonDetailDto>(ex);
                    }

                    var deleted = await _fileStorageService.DeleteImageAsync(removedImage.Path).ConfigureAwait(false);
                    if (!deleted)
                    {
                        var ex = new InvalidOperationException($"FileStorage の画像削除に失敗しました。ImagePath={removedImage.Path}");
                        _logger.LogError(ex, "Failed to delete FileStorage image before updating person {PersonId}.", dto.Id);
                        return Result.FromException<PersonDetailDto>(ex);
                    }
                }

                var entity = _mapper.ToEntity(dto);
                var updated = await _personsRepo.UpdatePersonAsync(entity).ConfigureAwait(false);

                // タグは指定された場合のみ同期する（null は既存維持、空配列は全解除）
                if (normalizedTagIds is not null)
                {
                    await _personsRepo.SetPersonTagsAsync(dto.Id, normalizedTagIds).ConfigureAwait(false);
                    updated = await _personsRepo.GetPersonByIdAsync(dto.Id).ConfigureAwait(false);
                }

                var resultDto = ToNormalizedDetailDto(updated);

                // 更新前後の外部IDをまとめてキャッシュ無効化する（変更・削除されたキーも確実に無効化）
                var allExternalIds = preUpdateExternalIds.Union(updated.ExternalIds ?? []).ToList();
                await _cache.InvalidateAsync(dto.Id, allExternalIds).ConfigureAwait(false);

                return Result.FromValue(resultDto);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "Person with ID {PersonId} not found for update.", dto.Id);
                return Result.FromException<PersonDetailDto>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while updating person with ID {PersonId}.", dto.Id);
                return Result.FromException<PersonDetailDto>(ex);
            }
        }

        /// <summary>
        /// 指定 ID の Person を削除します。成功時は true を返します。
        /// 存在しない場合は KeyNotFoundException を Result に含めて返します。
        /// </summary>
        public async Task<Result<bool>> DeletePersonAsync(long id)
        {
            try
            {
                // 削除前に外部IDリストを取得しておく（削除後はアクセスできないため）
                Person? existing = null;
                try
                {
                    existing = await _personsRepo.GetPersonByIdAsync(id).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "削除前の人物取得に失敗しました。PersonId={PersonId}", id);
                }

                await _personsRepo.DeletePersonAsync(id).ConfigureAwait(false);

                // 削除後にキャッシュを無効化する（内部IDおよび外部プロバイダーID）
                await _cache.InvalidateAsync(id, existing?.ExternalIds ?? Enumerable.Empty<ExternalServiceId>()).ConfigureAwait(false);

                return Result.FromValue(true);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "Person with ID {PersonId} not found for deletion.", id);
                return Result.FromException<bool>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while deleting person with ID {PersonId}.", id);
                return Result.FromException<bool>(ex);
            }
        }

        /// <summary>
        /// 外部プロバイダーIDを使用して人物詳細を取得します。
        /// キャッシュにヒットした場合はキャッシュから返します。
        /// 人物が見つからない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：Tmdb, Imdb）</param>
        /// <param name="externalId">外部サービス側のID</param>
        public async Task<Result<PersonDetailDto>> GetPersonByExternalIdAsync(ExternalProvider provider, string externalId)
        {
            try
            {
                // キャッシュから取得を試みる
                var cachedDto = await _cache.GetByExternalIdAsync(provider, externalId).ConfigureAwait(false);
                if (cachedDto is not null)
                {
                    _logger.LogDebug("人物詳細をキャッシュから取得しました。Provider={Provider}, ExternalId={ExternalId}", provider, externalId);
                    return Result.FromValue(cachedDto);
                }

                var person = await _personsRepo.GetPersonByExternalIdAsync(provider, externalId).ConfigureAwait(false);
                var personDto = ToNormalizedDetailDto(person);

                // キャッシュに保存する
                await _cache.SetByExternalIdAsync(provider, externalId, personDto).ConfigureAwait(false);

                return Result.FromValue(personDto);
            }
            catch (InvalidOperationException ioEx)
            {
                var knf = new KeyNotFoundException($"Person not found with provider={provider} and externalId={externalId}", ioEx);
                _logger.LogError(knf, "Person not found with provider={Provider} and externalId={ExternalId}.", provider, externalId);
                return Result.FromException<PersonDetailDto>(knf);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving person with provider={Provider} and externalId={ExternalId}.", provider, externalId);
                return Result.FromException<PersonDetailDto>(ex);
            }
        }

        /// <summary>
        /// 指定した人物が関わった映画のクレジット情報を返します。
        /// キャスト（演者）とスタッフに分類して返します。
        /// </summary>
        public async Task<Result<PersonMovieCreditsDto>> GetMoviesByPersonIdAsync(long personId, Guid? userId = null)
        {
            try
            {
                var credits = await _personsRepo.GetMoviesByPersonIdAsync(personId).ConfigureAwait(false);

                var result = new PersonMovieCreditsDto();

                foreach (var group in credits.Where(c => c.Role == CreditRole.Cast).GroupBy(c => c.MovieId))
                {
                    var first = group.First();
                    var movie = first.Movie;
                    result.Cast.Add(new PersonCastMovieCreditDto
                    {
                        MovieId = movie.Id,
                        MovieTitle = movie.Title,
                        MovieOriginalTitle = movie.OriginalTitle,
                        MovieImageUrl = movie.Images.FirstOrDefault()?.Path,
                        CharacterName = string.Join(" / ", group.Select(c => c.CharacterName).Where(n => !string.IsNullOrEmpty(n)).Distinct()),
                        ReleaseYear = GetReleaseYear(movie)
                    });
                }

                foreach (var group in credits.Where(c => c.Role != CreditRole.Cast).GroupBy(c => c.MovieId))
                {
                    var first = group.First();
                    var movie = first.Movie;
                    result.Crew.Add(new PersonCrewMovieCreditDto
                    {
                        MovieId = movie.Id,
                        MovieTitle = movie.Title,
                        MovieOriginalTitle = movie.OriginalTitle,
                        MovieImageUrl = movie.Images.FirstOrDefault()?.Path,
                        Job = string.Join(" / ", group.Select(c => c.Role.ToString()).Distinct()),
                        ReleaseYear = GetReleaseYear(movie)
                    });
                }

                await EnrichWithUserContextAsync(result, userId).ConfigureAwait(false);

                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving movies for person {PersonId}.", personId);
                return Result.FromException<PersonMovieCreditsDto>(ex);
            }
        }

        /// <summary>
        /// クレジット一覧にユーザー固有情報（所有状態・レビュースコア）を付与します。
        /// userId が null・リポジトリ未注入・クレジットが空の場合は何もしません。
        /// </summary>
        private async Task EnrichWithUserContextAsync(PersonMovieCreditsDto credits, Guid? userId)
        {
            if (userId is null || _ownershipRepository is null || _reviewRepository is null)
            {
                return;
            }

            var movieIds = credits.Cast.Select(c => c.MovieId)
                .Concat(credits.Crew.Select(c => c.MovieId))
                .Distinct()
                .ToList();

            if (movieIds.Count == 0)
            {
                return;
            }

            var ownedMovieIds = await _ownershipRepository.GetOwnedMovieIdsAsync(userId.Value, movieIds).ConfigureAwait(false);
            var reviewScores = await _reviewRepository.GetByMovieIdsAsync(userId.Value, movieIds).ConfigureAwait(false);

            foreach (var cast in credits.Cast)
            {
                cast.Owned = ownedMovieIds.Contains(cast.MovieId);
                cast.ReviewScore = reviewScores.TryGetValue(cast.MovieId, out var score) ? score : null;
            }

            foreach (var crew in credits.Crew)
            {
                crew.Owned = ownedMovieIds.Contains(crew.MovieId);
                crew.ReviewScore = reviewScores.TryGetValue(crew.MovieId, out var score) ? score : null;
            }
        }

        private PersonSummaryDto MapToSummaryDto(Person person)
        {
            var dto = _mapper.ToSummaryDto(person);
            var primaryPath = person.Images?.FirstOrDefault()?.Path;
            dto.PrimaryImageUrl = primaryPath is null ? null : NormalizeDockerUrl(primaryPath);
            return dto;
        }

        /// <summary>
        /// Person を PersonDetailDto に変換し、画像 URL の host.docker.internal を localhost に正規化します。
        /// </summary>
        private PersonDetailDto ToNormalizedDetailDto(Person person)
        {
            var dto = _mapper.ToDetailDto(person);
            foreach (var img in dto.ImageUrls)
            {
                img.Path = NormalizeDockerUrl(img.Path);
            }
            return dto;
        }

        /// <summary>
        /// Docker 開発環境の host.docker.internal をブラウザからアクセス可能な localhost に変換します。
        /// </summary>
        private static string NormalizeDockerUrl(string url) =>
            url.Replace("host.docker.internal", "localhost", StringComparison.OrdinalIgnoreCase);

        private static int? GetReleaseYear(Movie movie)
        {
            var releasedDate = movie.ReleasedDate;
            if (releasedDate == default)
            {
                return null;
            }

            return releasedDate.Year;
        }

        /// <summary>
        /// 指定した人物に画像をアップロードして追加します。
        /// ImageService に処理を委譲します。
        /// </summary>
        public async Task<Result<ImageDto>> AddPersonImageAsync(long personId, Stream fileStream, string fileName, string contentType)
        {
            if (_imageService is null)
            {
                var ex = new InvalidOperationException("ImageService が設定されていません。");
                _logger.LogError(ex, "AddPersonImageAsync called but IImageService is not registered.");
                return Result.FromException<ImageDto>(ex);
            }

            // IFormFile のインターフェースに合わせたラッパーを作成する
            var mockFile = new StreamFormFile(fileStream, fileName, contentType);
            var result = await _imageService.SaveFromFileAsync(personId, mockFile).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                return result;
            }

            // キャッシュを無効化する
            IEnumerable<ExternalServiceId> externalIds = Enumerable.Empty<ExternalServiceId>();
            try
            {
                var person = await _personsRepo.GetPersonByIdAsync(personId).ConfigureAwait(false);
                externalIds = person?.ExternalIds ?? Enumerable.Empty<ExternalServiceId>();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load external IDs before cache invalidation after adding image for person {PersonId}.", personId);
            }

            try
            {
                await _cache.InvalidateAsync(personId, externalIds).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to invalidate cache after adding image for person {PersonId}.", personId);
            }

            return result;
        }

        /// <summary>
        /// Stream と fileName から IFormFile を作成するための内部ラッパー。
        /// </summary>
        private sealed class StreamFormFile : Microsoft.AspNetCore.Http.IFormFile
        {
            private readonly Stream _stream;
            public string ContentType { get; }
            public string ContentDisposition => $"form-data; name=\"file\"; filename=\"{FileName}\"";
            public Microsoft.AspNetCore.Http.IHeaderDictionary Headers => new Microsoft.AspNetCore.Http.HeaderDictionary();
            public long Length => _stream.Length;
            public string Name => "file";
            public string FileName { get; }

            public StreamFormFile(Stream stream, string fileName, string contentType)
            {
                _stream = stream;
                FileName = fileName;
                ContentType = contentType;
            }

            public void CopyTo(Stream target) => _stream.CopyTo(target);
            public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) => _stream.CopyToAsync(target, cancellationToken);
            public Stream OpenReadStream() => _stream;
        }
    }
}
