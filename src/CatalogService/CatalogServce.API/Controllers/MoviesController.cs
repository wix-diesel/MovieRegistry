using Microsoft.AspNetCore.RateLimiting;
using MovieRegistry.Catalog.API.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using System.Collections.Generic;
using System;
using System.Threading.Tasks;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// 映画（Movies）に対する HTTP エンドポイントを提供するコントローラ。
    /// サービスが返す <see cref="DotNext.Result{T}"/> を評価して適切な HTTP ステータスを返却します。
    /// </summary>
    [Route("api/v1/movies")]
    [ApiController]
    public class MoviesController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly IMovieService _movieService;
        private readonly ILogger<MoviesController> _logger;
        private readonly IImageService? _imageService;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public MoviesController(UserContextHelper userContext, IMovieService movieService, ILogger<MoviesController> logger, IImageService? imageService = null)
        {
            _userContext = userContext;
            _movieService = movieService;
            _logger = logger;
            _imageService = imageService;
        }

        /// <summary>
        /// 指定した ID の映画詳細を取得します。
        /// 成功時は 200 OK、見つからない場合は 404 Not Found、その他は 400 Bad Request を返します。
        /// </summary>
        [HttpGet("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<MovieDetailDto>> GetMovieAsync(long id)
        {
            var result = await _movieService.GetMovieByIdAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 映画詳細ページの初期表示に必要なコア詳細を取得します。
        /// 外部レビュースコアと配信情報は含めません。
        /// </summary>
        [HttpGet("{id:long}/core")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<MovieDetailDto>> GetMovieCoreDetailAsync(long id)
        {
            var result = await _movieService.GetMovieCoreDetailAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 指定した ID の映画に紐づく外部レビュースコアだけを取得します。
        /// </summary>
        [HttpGet("{id:long}/review-scores")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<MovieExternalReviewScoresDto>> GetMovieReviewScoresAsync(long id)
        {
            var result = await _movieService.GetMovieReviewScoresAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 指定した ID の映画に紐づく配信情報だけを取得します。
        /// </summary>
        [HttpGet("{id:long}/watch-providers")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<MovieWatchProvidersResponseDto>> GetMovieWatchProvidersAsync(long id)
        {
            var result = await _movieService.GetMovieWatchProvidersAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 映画のサマリー一覧をページング付きで取得します。query が指定された場合はタイトル（原題または邦題）で絞り込みます。
        /// 成功時は 200 OK と MoviesList（ページネーション情報を含む）、失敗時は 400 Bad Request を返します。
        /// </summary>
        /// <param name="query">タイトル検索クエリ（省略時は全件取得）。</param>
        /// <param name="skip">スキップする件数（オフセット）。既定値は 0。</param>
        /// <param name="take">取得する最大件数。既定値は 50。</param>
        /// <param name="sortBy">ソート基準フィールド。title / releasedDate / id / createdAt / reviewScore。</param>
        /// <param name="sortOrder">ソート順序。asc または desc。</param>
        /// <param name="genreId">ジャンルIDでのフィルタ。query が指定されていない場合に使用されます。</param>
        /// <param name="seriesId">シリーズIDでのフィルタ。query が指定されていない場合に使用されます。</param>
        /// <param name="ownedOnly">true の場合、現在のユーザーが所有している映画のみを返します（要認証）。</param>
        /// <param name="wishlistOnly">true の場合、現在のユーザーが Wishlist に登録している映画のみを返します（要認証）。</param>
        /// <param name="tagId">タグIDでのフィルタ。query が指定されている場合も併用できます。</param>
        [HttpGet("search")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<MoviesList>> SearchMoviesAsync(
            [FromQuery] string? query,
            [FromQuery] int skip = 0,
            [FromQuery] int take = 50,
            [FromQuery] string? sortBy = null,
            [FromQuery] string? sortOrder = null,
            [FromQuery] int? genreId = null,
            [FromQuery] int? seriesId = null,
            [FromQuery] bool ownedOnly = false,
            [FromQuery] bool wishlistOnly = false,
            [FromQuery] long? tagId = null)
        {
            if (skip < 0)
            {
                return BadRequest("Skip parameter must be non-negative.");
            }

            if (take <= 0)
            {
                return BadRequest("Take parameter must be positive.");
            }

            if (tagId.HasValue && tagId.Value <= 0)
            {
                return BadRequest("TagId parameter must be positive.");
            }

            // sortBy/sortOrder は query の有無にかかわらず共通バリデーション
            if (sortBy != null &&
                !string.Equals(sortBy, "title", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "releasedDate", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "id", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "createdAt", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "reviewScore", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "wishlistedAt", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Invalid sortBy. Allowed values are 'title', 'releasedDate', 'id', 'createdAt', 'reviewScore', or 'wishlistedAt'.");
            }

            // wishlistedAt ソートは wishlistOnly=true のときのみ意味を持つため、契約を明確にするために必須とする
            if (string.Equals(sortBy, "wishlistedAt", StringComparison.OrdinalIgnoreCase) && !wishlistOnly)
            {
                return BadRequest("sortBy=wishlistedAt requires wishlistOnly=true.");
            }

            if (sortOrder != null &&
                !string.Equals(sortOrder, "asc", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Invalid sortOrder. Allowed values are 'asc' or 'desc'.");
            }

            var (owner, error) = await _userContext.ResolveOptionalAsync(this);
            if (error is not null) return error;
            var userId = owner?.DataOwnerId;

            // reviewScore ソート・所有フィルタ・Wishlist フィルタにはユーザーID が必須
            if (userId is null &&
                (ownedOnly || wishlistOnly || string.Equals(sortBy, "reviewScore", StringComparison.OrdinalIgnoreCase)))
            {
                return Unauthorized("ユーザーIDクレームが取得できませんでした。");
            }

            // query が指定されている場合はタイトル検索を行う
            if (!string.IsNullOrWhiteSpace(query))
            {
                var searchResult = await _movieService.SearchMoviesByTitleAsync(query, skip, take, sortBy, sortOrder, userId, ownedOnly, wishlistOnly, tagId).ConfigureAwait(false);
                if (searchResult.IsSuccessful)
                {
                    return Ok(searchResult.Value);
                }
                return BadRequest(searchResult.Error);
            }

            // query が指定されていない場合は一覧取得（ソート・フィルタ対応）
            var result = await _movieService.GetMoviesAsync(skip, take, sortBy, sortOrder, genreId, seriesId, userId, ownedOnly, wishlistOnly, tagId).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 新しい映画を登録します。入力は MovieCreateDto を受け取ります。
        /// 成功時は 201 Created（Location ヘッダに取得エンドポイント）を返します。失敗時は 400 Bad Request を返します。
        /// </summary>
        [HttpPost]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<MovieDetailDto>> CreateMovieAsync([FromBody] MovieCreateDto dto)
        {
            var result = await _movieService.AddMovieAsync(dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 指定 ID の映画を更新します。
        /// リクエストの ID とボディの Id を一致させます（dto.Id は int? 型のためキャストします）。
        /// 成功時は 200 OK、見つからない場合は 404、その他は 400 を返します。
        /// </summary>
        [HttpPut("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<MovieDetailDto>> UpdateMovieAsync(long id, [FromBody] MovieUpdateDto dto)
        {
            // MovieUpsertDto.Id は int? のため、ここでキャストして設定する
            dto.Id = Convert.ToInt32(id);

            var result = await _movieService.UpdateMovieAsync(dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 指定 ID の映画の基本情報（邦題・原題・公開日・上映時間・製作国・言語・ジャンル・シリーズ・タグ・説明）のみを更新します。
        /// クレジット・外部ID・画像には影響しません。seriesIds・tagIds が未指定（null）の場合はそれぞれの既存の関連を保持します。
        /// tagIds に不存在の ID・種別が movie でないタグ ID が含まれる場合は 400 を返します。
        /// 成功時は 200 OK と更新後の詳細、見つからない場合は 404、バリデーションエラーは 400 を返します。
        /// </summary>
        [HttpPatch("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<MovieDetailDto>> UpdateMovieBasicInfoAsync(long id, [FromBody] MovieBasicInfoUpdateDto dto)
        {
            var result = await _movieService.UpdateMovieBasicInfoAsync(id, dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error?.Message);
        }

        /// <summary>
        /// 指定 ID の映画にクレジットを1件追加します。
        /// 成功時は 200 OK と更新後の詳細、映画が存在しない場合は 404、
        /// 同一（PersonId, Role）のクレジットが既に存在する場合は 409、その他のバリデーションエラーは 400 を返します。
        /// </summary>
        [HttpPost("{id:long}/credits")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<MovieDetailDto>> AddCreditAsync(long id, [FromBody] MovieCreditInputDto dto)
        {
            var result = await _movieService.AddCreditAsync(id, dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound(result.Error.Message);
            }
            if (result.Error is ConflictException)
            {
                return Conflict(result.Error.Message);
            }
            return BadRequest(result.Error?.Message);
        }

        /// <summary>
        /// 複合キー（映画ID・人物ID・ロール）で特定したクレジットを削除します。
        /// role は大文字小文字を区別しない CreditRole の文字列値です。
        /// 成功時は 204 No Content、role が不正な場合は 400、映画またはクレジットが存在しない場合は 404 を返します。
        /// </summary>
        [HttpDelete("{id:long}/credits/{personId:long}/{role}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> RemoveCreditAsync(long id, long personId, string role)
        {
            if (!Enum.TryParse<CreditRole>(role, true, out var roleEnum))
            {
                return BadRequest($"Invalid role: {role}. Valid values are: {string.Join(", ", Enum.GetNames(typeof(CreditRole)))}");
            }

            var result = await _movieService.RemoveCreditAsync(id, personId, roleEnum).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return NoContent();
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound(result.Error.Message);
            }
            return BadRequest(result.Error?.Message);
        }

        /// <summary>
        /// 指定 ID の映画に外部サービスIDを1件追加します。URL はバックエンドが生成します。
        /// 成功時は 200 OK と更新後の詳細、映画が存在しない場合は 404、
        /// 同一プロバイダーの外部IDが既に登録済みの場合は 409、バリデーションエラーは 400 を返します。
        /// </summary>
        [HttpPost("{id:long}/external-ids")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<MovieDetailDto>> AddExternalIdAsync(long id, [FromBody] ExternalServiceIdRegisterDTO dto)
        {
            var result = await _movieService.AddExternalIdAsync(id, dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound(result.Error.Message);
            }
            if (result.Error is ConflictException)
            {
                return Conflict(result.Error.Message);
            }
            return BadRequest(result.Error?.Message);
        }

        /// <summary>
        /// 指定した映画に紐付く外部サービスIDを削除します。
        /// 成功時は 204 No Content、映画または外部IDが存在しない（または当該映画に紐付かない）場合は 404 を返します。
        /// </summary>
        [HttpDelete("{id:long}/external-ids/{externalServiceIdId:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> RemoveExternalIdAsync(long id, long externalServiceIdId)
        {
            var result = await _movieService.RemoveExternalIdAsync(id, externalServiceIdId).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return NoContent();
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound(result.Error.Message);
            }
            return BadRequest(result.Error?.Message);
        }

        /// <summary>
        /// 指定 ID の映画を削除します。
        /// 成功時は 204 No Content、見つからない場合は 404、その他は 400 を返します。
        /// </summary>
        [HttpDelete("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> DeleteAsync(long id)
        {
            var result = await _movieService.DeleteMovieAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return NoContent();
            }
            if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 外部プロバイダーIDを使用して映画詳細を取得します。
        /// 成功時は 200 OK、見つからない場合は 404 Not Found、その他は 400 Bad Request を返します。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：tmdb, imdb）</param>
        /// <param name="externalId">外部サービス側のID</param>
        [HttpGet("external/{provider}/{externalId}")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<MovieDetailDto>> GetMovieByExternalIdAsync(string provider, string externalId)
        {
            // Parse provider string to enum
            if (!Enum.TryParse<ExternalProvider>(provider, true, out var providerEnum))
            {
                return BadRequest($"Invalid provider: {provider}. Valid values are: {string.Join(", ", Enum.GetNames(typeof(ExternalProvider)))}");
            }

            var result = await _movieService.GetMovieByExternalIdAsync(providerEnum, externalId).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Movie not found with provider={provider} and externalId={externalId}");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 指定した映画に画像ファイルをアップロードして追加します。
        /// 原本を非公開領域に保存し、Function による非同期変換を受け付けます。
        /// </summary>
        [HttpPost("{id:long}/images")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        [Consumes("multipart/form-data")]
        [EnableRateLimiting(ImageUploadLimits.PolicyName)]
        [RequestSizeLimit(ImageUploadLimits.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = ImageUploadLimits.MaxFileBytes,
            ValueCountLimit = 8, ValueLengthLimit = 4096, KeyLengthLimit = 128,
            MultipartHeadersCountLimit = 8, MultipartHeadersLengthLimit = 4096)]
        [ProducesResponseType(413)]
        [ProducesResponseType(429)]
        [ProducesResponseType(typeof(ImageDto), 202)]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        [ProducesResponseType(503)]
        public async Task<ActionResult<ImageDto>> AddMovieImageAsync(long id, IFormFile file, [FromForm] string? description = null)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest("No file uploaded.");
            }

            const long maxFileSizeBytes = ImageUploadLimits.MaxFileBytes;
            if (file.Length > maxFileSizeBytes)
            {
                return BadRequest($"File size exceeds the maximum allowed size of {maxFileSizeBytes / (1024 * 1024)} MB.");
            }

            if (_imageService is null)
            {
                _logger.LogError("AddMovieImageAsync called but IImageService is not registered. MovieId={MovieId}", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image upload failed. The storage service may be unavailable.");
            }

            var result = await _imageService.SaveMovieImageFromFileAsync(id, file, description).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Accepted($"/api/v1/images/{result.Value.Id}/processing", result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else if (result.Error is ArgumentException)
            {
                return BadRequest(result.Error.Message);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to add image for movie {MovieId}.", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image upload failed. The storage service may be unavailable.");
            }
        }

        /// <summary>
        /// 指定した映画に外部サービスの画像 URL を登録します。
        /// </summary>
        [HttpPost("{id:long}/images/external")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        [ProducesResponseType(typeof(ImageDto), 200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<ImageDto>> AddMovieExternalImageAsync(long id, [FromBody] ExternalImageRegisterDto dto)
        {
            if (dto is null || string.IsNullOrWhiteSpace(dto.Url))
            {
                return BadRequest("url は必須です。");
            }

            if (_imageService is null)
            {
                _logger.LogError("AddMovieExternalImageAsync called but IImageService is not registered. MovieId={MovieId}", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image service is unavailable.");
            }

            var result = await _imageService.SaveMovieExternalUrlAsync(id, dto.Url, dto.Description).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else if (result.Error is ArgumentException)
            {
                return BadRequest(result.Error.Message);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to add external image for movie {MovieId}.", id);
                return BadRequest(result.Error?.Message ?? "外部URL登録に失敗しました。");
            }
        }

        /// <summary>
        /// 指定した映画の画像の種別（Description）を更新します。
        /// </summary>
        [HttpPatch("{id:long}/images/{imageId:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        [ProducesResponseType(typeof(ImageDto), 200)]
        [ProducesResponseType(404)]
        [ProducesResponseType(503)]
        public async Task<ActionResult<ImageDto>> UpdateMovieImageAsync(long id, long imageId, [FromBody] UpdateImageDescriptionDto dto)
        {
            if (_imageService is null)
            {
                _logger.LogError("UpdateMovieImageAsync called but IImageService is not registered. MovieId={MovieId}", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image service is unavailable.");
            }

            var result = await _imageService.UpdateMovieImageDescriptionAsync(id, imageId, dto?.Description).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound(result.Error.Message);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to update image {ImageId} for movie {MovieId}.", imageId, id);
                return BadRequest(result.Error?.Message ?? "画像の更新に失敗しました。");
            }
        }

        /// <summary>
        /// 指定した映画の画像を削除します。
        /// ストレージ管理画像の場合はストレージ上のファイルも削除します。
        /// 成功時は 204 No Content、映画または画像が存在しない（または当該映画に紐付かない）場合は 404 を返します。
        /// </summary>
        [HttpDelete("{id:long}/images/{imageId:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        [ProducesResponseType(204)]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<IActionResult> DeleteMovieImageAsync(long id, long imageId)
        {
            if (_imageService is null)
            {
                _logger.LogError("DeleteMovieImageAsync called but IImageService is not registered. MovieId={MovieId}", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image service is unavailable.");
            }

            var result = await _imageService.DeleteMovieImageAsync(id, imageId).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return NoContent();
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound(result.Error.Message);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to delete image {ImageId} for movie {MovieId}.", imageId, id);
                return BadRequest(result.Error?.Message ?? "画像の削除に失敗しました。");
            }
        }
    }
}
