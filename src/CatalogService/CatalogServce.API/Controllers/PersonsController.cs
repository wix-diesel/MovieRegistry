using Microsoft.AspNetCore.RateLimiting;
using MovieRegistry.Catalog.API.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Models;

namespace MovieRegistry.Catalog.API.Controllers
{
    [Route("api/v1/persons")]
    [ApiController]
    public class PersonsController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly ILogger<PersonsController> _logger;
        private readonly IPersonsService _personsService;
        private readonly IImageService? _imageService;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public PersonsController(UserContextHelper userContext, ILogger<PersonsController> logger, IPersonsService personsService, IImageService? imageService = null)
        {
            _userContext = userContext;
            _logger = logger;
            _personsService = personsService;
            _imageService = imageService;
        }

        // GET api/v1/persons/count
        [HttpGet("count")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<int>> GetPersonCountAsync()
        {
            var result = await _personsService.GetPersonCountAsync().ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to get person count.");
                return BadRequest(result.Error);
            }
        }

        // GET api/v1/persons/search?query={query}&skip={skip}&take={take}&sortBy={sortBy}&sortOrder={sortOrder}&tagId={tagId}
        [HttpGet("search")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<PersonsListDto>> SearchPersonsAsync(
            [FromQuery] string? query,
            [FromQuery] int skip = 0,
            [FromQuery] int take = 50,
            [FromQuery] string? sortBy = null,
            [FromQuery] string? sortOrder = null,
            [FromQuery] long? tagId = null)
        {
            // skip/take のバリデーション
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

            // sortBy/sortOrder の共通バリデーション（query の有無に関わらず適用）
            var sortValidation = ValidatePersonSortParameters(sortBy, sortOrder);
            if (sortValidation != null)
            {
                return sortValidation;
            }

            // reviewScore ソートにはユーザーID が必要（query の有無に関わらず解決）
            Guid? userId = null;
            if (string.Equals(sortBy, "reviewScore", StringComparison.OrdinalIgnoreCase))
            {
                var (owner, error) = await _userContext.ResolveAsync(this);
                if (error != null) return error;
                userId = owner.DataOwnerId;
            }

            // query が指定されている場合は名前検索を行う（ソート対応）
            if (!string.IsNullOrWhiteSpace(query))
            {
                var searchResult = await _personsService.SearchPersonsByNameAsync(query, skip, take, sortBy, sortOrder, userId, tagId).ConfigureAwait(false);
                if (searchResult.IsSuccessful)
                {
                    return Ok(searchResult.Value);
                }
                else
                {
                    _logger.LogError(searchResult.Error, "Failed to search persons with query: {Query}.", query);
                    return BadRequest(searchResult.Error);
                }
            }

            // query が指定されていない場合は一覧取得（ソート対応）
            var result = await _personsService.GetPersonsAsync(skip, take, sortBy, sortOrder, userId, tagId).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to get persons.");
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// sortBy/sortOrder パラメータのバリデーションを行います。
        /// 不正な値がある場合は BadRequest を返します。問題なければ null を返します。
        /// </summary>
        private ActionResult? ValidatePersonSortParameters(string? sortBy, string? sortOrder)
        {
            if (!string.IsNullOrEmpty(sortBy) &&
                !string.Equals(sortBy, "name", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "createdAt", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "reviewScore", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Invalid sortBy value. Allowed values are 'name', 'createdAt', or 'reviewScore'.");
            }

            if (!string.IsNullOrEmpty(sortOrder) &&
                !string.Equals(sortOrder, "asc", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Invalid sortOrder value. Allowed values are 'asc' and 'desc'.");
            }

            return null;
        }

        // GET api/v1/persons/{id}
        [HttpGet("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<PersonDetailDto>> GetPersonAsync(long id)
        {
            var result = await _personsService.GetPersonByIdAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else
            {
                _logger.LogError(result.Error, "Failed to get person {PersonId}.", id);
                return BadRequest(result.Error);
            }
        }

        // POST api/v1/persons
        [HttpPost("")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<PersonDetailDto>> CreatePersonAsync([FromBody] PersonRegisterDto dto)
        {
            var result = await _personsService.AddPersonAsync(dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to add person.");
                return BadRequest(result.Error);
            }
        }

        // POST api/v1/persons/bulk
        [HttpPost("bulk")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<List<PersonDetailDto>>> CreatePersonsAsync([FromBody] List<PersonRegisterDto> dtos)
        {
            var result = await _personsService.AddPersonsAsync(dtos).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else
            {
                _logger.LogError(result.Error, "Failed to add persons.");
                return BadRequest(result.Error);
            }
        }

        // PUT api/v1/persons/{id}
        [HttpPut("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<PersonDetailDto>> UpdatePersonAsync(long id, [FromBody] PersonUpdateDto dto)
        {
            if (dto is null)
            {
                return BadRequest("Request body is null.");
            }

            // パスの id を優先して DTO に設定
            dto = dto with { Id = id };

            var result = await _personsService.UpdatePersonAsync(dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else
            {
                _logger.LogError(result.Error, "Failed to update person {PersonId}.", id);

                return BadRequest(new ProblemDetails
                {
                    Title = "人物の更新に失敗しました。",
                    Detail = result.Error?.Message ?? "Unknown error.",
                    Status = StatusCodes.Status400BadRequest
                });
            }
        }

        // DELETE api/v1/persons/{id}
        [HttpDelete("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> DeletePersonAsync(long id)
        {
            var result = await _personsService.DeletePersonAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return NoContent();
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else
            {
                _logger.LogError(result.Error, "Failed to delete person {PersonId}.", id);
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// 指定した人物が関わった映画のクレジット情報を取得します。
        /// キャスト（演者）とスタッフに分類して返します。
        /// </summary>
        // GET api/v1/persons/{id}/movies
        [HttpGet("{id:long}/movies")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<PersonMovieCreditsDto>> GetMoviesByPersonIdAsync(long id)
        {
            var (owner, error) = await _userContext.ResolveOptionalAsync(this);
            if (error is not null) return error;
            var result = await _personsService.GetMoviesByPersonIdAsync(id, owner?.DataOwnerId).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else
            {
                _logger.LogError(result.Error, "Failed to get movies for person {PersonId}.", id);
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// 外部プロバイダーIDを使用して人物詳細を取得します。
        /// 成功時は 200 OK、見つからない場合は 404 Not Found、その他は 400 Bad Request を返します。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：tmdb, imdb）</param>
        /// <param name="externalId">外部サービス側のID</param>
        // GET api/v1/persons/external/{provider}/{externalId}
        [HttpGet("external/{provider}/{externalId}")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<PersonDetailDto>> GetPersonByExternalIdAsync(string provider, string externalId)
        {
            // Parse provider string to enum
            if (!Enum.TryParse<ExternalProvider>(provider, true, out var providerEnum))
            {
                return BadRequest($"Invalid provider: {provider}. Valid values are: {string.Join(", ", Enum.GetNames(typeof(ExternalProvider)))}");
            }

            var result = await _personsService.GetPersonByExternalIdAsync(providerEnum, externalId).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Person not found with provider={provider} and externalId={externalId}");
            }
            else
            {
                _logger.LogError(result.Error, "Failed to get person with provider={Provider} and externalId={ExternalId}.", provider, externalId);
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// 指定した人物に画像ファイルをアップロードして追加します。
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
        public async Task<ActionResult<ImageDto>> AddPersonImageAsync(long id, IFormFile file)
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
                _logger.LogError("AddPersonImageAsync called but IImageService is not registered. PersonId={PersonId}", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image upload failed. The storage service may be unavailable.");
            }

            var result = await _imageService.SaveFromFileAsync(id, file).ConfigureAwait(false);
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
                _logger.LogError(result.Error, "Failed to add image for person {PersonId}.", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image upload failed. The storage service may be unavailable.");
            }
        }

        /// <summary>
        /// 指定した人物に外部サービスの画像 URL を登録します。
        /// </summary>
        [HttpPost("{id:long}/images/external")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        [ProducesResponseType(typeof(ImageDto), 200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        public async Task<ActionResult<ImageDto>> AddPersonExternalImageAsync(long id, [FromBody] ExternalImageRegisterDto dto)
        {
            if (dto is null || string.IsNullOrWhiteSpace(dto.Url))
            {
                return BadRequest("url は必須です。");
            }

            if (_imageService is null)
            {
                _logger.LogError("AddPersonExternalImageAsync called but IImageService is not registered. PersonId={PersonId}", id);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image service is unavailable.");
            }

            var result = await _imageService.SaveExternalUrlAsync(id, dto.Url).ConfigureAwait(false);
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
                _logger.LogError(result.Error, "Failed to add external image for person {PersonId}.", id);
                return BadRequest(result.Error?.Message ?? "外部URL登録に失敗しました。");
            }
        }
    }
}
