using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// シリーズに対する HTTP エンドポイントを提供するコントローラ。
    /// サービスが返す <see cref="DotNext.Result{T}"/> を評価して適切な HTTP ステータスを返却します。
    /// </summary>
    [Route("api/v1/series")]
    [ApiController]
    public class SeriesController : ControllerBase
    {
        private readonly ILogger<SeriesController> _logger;

        private readonly ISeriesService _seriesService;

        private readonly IMovieService _movieService;

        public SeriesController(ILogger<SeriesController> logger, ISeriesService seriesService, IMovieService movieService)
        {
            _seriesService = seriesService;
            _movieService = movieService;
            _logger = logger;
        }

        /// <summary>
        /// 全シリーズを取得する GET エンドポイント。
        /// 成功時は 200 OK とシリーズ一覧、失敗時は 400 Bad Request を返します。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<IEnumerable<SeriesDTO>>> Get()
        {
            var result = await _seriesService.GetSeriesAsync().ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }

            return BadRequest(result.Error);
        }

        /// <summary>
        /// 指定 ID のシリーズを取得する GET エンドポイント。
        /// 成功時は 200 OK、存在しない場合は 404 Not Found、その他は 400 Bad Request を返します。
        /// </summary>
        [HttpGet("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<SeriesDTO>> GetById(long id)
        {
            var result = await _seriesService.GetSeriesByIdAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                var seriesDto = result.Value;
                var moviesResult = await _movieService
                    .GetMoviesAsync(skip: 0, take: 1000, sortBy: "seriesorder", seriesId: (int)id)
                    .ConfigureAwait(false);
                if (!moviesResult.IsSuccessful)
                {
                    return BadRequest(moviesResult.Error);
                }

                seriesDto.MovieCount = moviesResult.Value.TotalResults;
                seriesDto.Movies = moviesResult.Value.Results;
                return Ok(seriesDto);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else
            {
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// 新しいシリーズを追加する POST エンドポイント。
        /// 成功時は 201 Created、失敗時は 400 Bad Request を返します。
        /// </summary>
        [HttpPost]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<SeriesDTO>> Post([FromBody] SeriesDTO seriesDto)
        {
            var result = await _seriesService.AddSeriesAsync(seriesDto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value);
            }

            return result.Error is ArgumentException error
                ? BadRequest(error.Message)
                : BadRequest(result.Error);
        }

        /// <summary>
        /// 指定したシリーズの収録作品の並び順を保存します。
        /// </summary>
        [HttpPut("{id:int}/movie-order")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> PutMovieOrder(int id, [FromBody] long[] movieIds)
        {
            var result = await _seriesService.SetMovieOrderAsync(id, movieIds).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return result.Value ? NoContent() : Conflict();
            }

            return result.Error is KeyNotFoundException
                ? NotFound()
                : Problem("シリーズの並び順を保存できませんでした。");
        }

        /// <summary>
        /// 指定 ID のシリーズを更新する PUT エンドポイント。
        /// 成功時は 200 OK、存在しない場合は 404 Not Found、その他は 400 Bad Request を返します。
        /// </summary>
        [HttpPut("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<SeriesDTO>> Put(int id, [FromBody] SeriesDTO seriesDto)
        {
            seriesDto.Id = id;
            var result = await _seriesService.UpdateSeriesAsync(seriesDto).ConfigureAwait(false);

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
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// 指定 ID のシリーズを削除する DELETE エンドポイント。
        /// 成功時は 204 No Content、存在しない場合は 404、その他は 400 を返します。
        /// </summary>
        [HttpDelete("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _seriesService.DeleteSeriesAsync(id).ConfigureAwait(false);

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
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// 指定 ID のシリーズに属する映画一覧を取得する GET エンドポイント。
        /// 成功時は 200 OK と MovieSummaryDto のリスト、存在しない場合は 404、その他は 400 を返します。
        /// </summary>
        [HttpGet("{id}/movies")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<MoviesList>> GetMoviesBySeriesId(long id, int skip = 0, int take = 1000, bool seriesOrder = false)
        {
            // まずシリーズが存在するか確認する
            var seriesResult = await _seriesService.GetSeriesByIdAsync(id).ConfigureAwait(false);
            if (!seriesResult.IsSuccessful)
            {
                if (seriesResult.Error is KeyNotFoundException)
                {
                    return NotFound($"Id {id} is not found.");
                }
                return BadRequest(seriesResult.Error);
            }

            var result = await _movieService.GetMoviesAsync(skip: skip, take: take, sortBy: seriesOrder ? "seriesorder" : null, seriesId: (int)id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 指定 ID のシリーズに画像をアップロードして PosterPath または BackdropPath を更新するエンドポイント。
        /// 成功時は 200 OK と更新後の SeriesDTO、存在しない場合は 404、その他は 400/503 を返します。
        /// </summary>
        /// <param name="imageType">"poster"（既定）または "backdrop"</param>
        [HttpPost("{id}/image")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(typeof(SeriesDTO), 200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(404)]
        [ProducesResponseType(503)]
        public async Task<ActionResult<SeriesDTO>> AddSeriesImage(int id, IFormFile file, [FromForm] string? imageType = null)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest("No file uploaded.");
            }

            // 画像種別は poster / backdrop のみ許可する（未指定は poster 扱い）
            if (!string.IsNullOrWhiteSpace(imageType)
                && !string.Equals(imageType, "poster", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(imageType, "backdrop", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Unsupported image type. Allowed types: poster, backdrop.");
            }

            // UI 側の許容サイズ(10MB)に合わせてサイズを検証
            const long maxFileSizeBytes = 10 * 1024 * 1024;
            if (file.Length > maxFileSizeBytes)
            {
                return BadRequest($"File size exceeds the maximum allowed size of {maxFileSizeBytes / (1024 * 1024)} MB.");
            }

            // FileStorage がサポートする MIME タイプ（PNG / JPEG / BMP / WebP）のみ許可
            var allowedContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "image/png",
                "image/jpeg",
                "image/jpg",
                "image/bmp",
                "image/webp",
            };
            if (!allowedContentTypes.Contains(file.ContentType ?? string.Empty))
            {
                return BadRequest("Unsupported image format. Allowed formats: PNG, JPEG, BMP, WebP.");
            }

            await using var stream = file.OpenReadStream();
            var contentType = file.ContentType ?? "image/jpeg";

            var result = await _seriesService.AddSeriesImageAsync(id, stream, contentType, imageType).ConfigureAwait(false);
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
                _logger.LogError(result.Error, "Failed to add image for series {SeriesId}.", id);
                // FileStorage 未設定やアップロード失敗はサーバー起因のエラーとして 503 を返す
                return StatusCode(StatusCodes.Status503ServiceUnavailable, "Image upload failed. The storage service may be unavailable.");
            }
        }
    }
}

