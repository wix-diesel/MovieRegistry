using Microsoft.AspNetCore.Authorization;
using DotNext;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// ユーザーの映画所有情報に対する一括登録 HTTP エンドポイントを提供するコントローラ。
    /// </summary>
    [Route("api/v1/users/me/movies/ownership/bulk")]
    [ApiController]
    public class UserMovieOwnershipBulkController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly IUserMovieOwnershipService _ownershipService;
        private readonly ILogger<UserMovieOwnershipBulkController> _logger;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public UserMovieOwnershipBulkController(
            UserContextHelper userContext,
            IUserMovieOwnershipService ownershipService,
            ILogger<UserMovieOwnershipBulkController> logger)
        {
            _userContext = userContext;
            _ownershipService = ownershipService;
            _logger = logger;
        }

        /// <summary>複数種別の ID について、所有登録可能な映画を確認します。</summary>
        [HttpPost("preview")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        [RequestSizeLimit(131072)]
        public async Task<ActionResult<List<OwnershipImportResultDto>>> PreviewImportAsync([FromBody] OwnershipImportRequestDto dto)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;
            if (!IsValidImportRequest(dto)) return BadRequest("入力は1〜500件、入力番号は重複しない非負の値で指定してください。");

            var result = await _ownershipService.PreviewImportAsync(owner.DataOwnerId, dto.Items).ConfigureAwait(false);
            if (result.IsSuccessful) return Ok(result.Value);
            _logger.LogError(result.Error, "所有映画の一括登録内容の確認に失敗しました。");
            return StatusCode(500, "登録内容の確認に失敗しました。再度お試しください。");
        }

        /// <summary>複数種別の ID から未所有の映画だけを追加します。既存の所有情報は保持します。</summary>
        [HttpPost("add")]
        [Authorize(Policy = FirebaseHumanDefaults.CurrentPolicy)]
        [RequestSizeLimit(131072)]
        public async Task<ActionResult<List<OwnershipImportResultDto>>> AddImportAsync([FromBody] OwnershipImportRequestDto dto)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;
            if (!IsValidImportRequest(dto)) return BadRequest("入力は1〜500件、入力番号は重複しない非負の値で指定してください。");

            var result = await _ownershipService.AddImportAsync(owner.DataOwnerId, dto.Items).ConfigureAwait(false);
            if (result.IsSuccessful) return Ok(result.Value);
            _logger.LogError(result.Error, "所有映画の一括登録に失敗しました。");
            return StatusCode(500, "所有映画の登録に失敗しました。同じ内容で再試行できます。");
        }

        private static bool IsValidImportRequest(OwnershipImportRequestDto dto) =>
            dto?.Items is { Count: > 0 and <= 500 } items &&
            items.All(item => item != null && item.InputIndex >= 0 && item.InputIndex < int.MaxValue) &&
            items.Select(item => item.InputIndex).Distinct().Count() == items.Count;

        /// <summary>
        /// MovieCollector の映画 ID リストを指定して、所有映画を一括登録または更新します。
        /// 成功時は 200 OK を返します。
        /// </summary>
        [HttpPost]
        [Authorize(Policy = FirebaseHumanDefaults.CurrentPolicy)]
        public async Task<ActionResult<BulkUpsertMovieOwnershipResultDto>> BulkUpsertByMovieIdAsync(
            [FromBody] BulkUpsertMovieOwnershipByMovieIdDto dto)
        {
            if (dto.Items == null || dto.Items.Count == 0)
            {
                return BadRequest("映画 ID のリストが空です。");
            }

            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _ownershipService.BulkUpsertAsync(owner.DataOwnerId, dto.Items).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画所有情報の一括登録中にエラーが発生しました。");
                return StatusCode(500, "映画所有情報の一括登録中にエラーが発生しました。");
            }

            return ToBulkResponse(result.Value, owner.AppUserId);
        }

        /// <summary>
        /// TMDB の映画 ID リストを指定して、所有映画を一括登録または更新します。
        /// MovieCollector に登録されていない TMDB ID は NotFound リストに含まれます。
        /// 成功時は 200 OK を返します。
        /// </summary>
        [HttpPost("tmdb")]
        [Authorize(Policy = FirebaseHumanDefaults.CurrentPolicy)]
        public async Task<ActionResult<BulkUpsertMovieOwnershipResultDto>> BulkUpsertByTmdbIdAsync(
            [FromBody] BulkUpsertMovieOwnershipByTmdbIdDto dto)
        {
            if (dto.Items == null || dto.Items.Count == 0)
            {
                return BadRequest("TMDB ID のリストが空です。");
            }

            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _ownershipService.BulkUpsertByTmdbIdAsync(owner.DataOwnerId, dto.Items).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "TMDB ID による映画所有情報の一括登録中にエラーが発生しました。");
                return StatusCode(500, "映画所有情報の一括登録中にエラーが発生しました。");
            }

            return ToBulkResponse(result.Value, owner.AppUserId);
        }

        private ActionResult<BulkUpsertMovieOwnershipResultDto> ToBulkResponse(BulkUpsertMovieOwnershipResultDto response, Guid appUserId)
        {
            foreach (var item in response.Succeeded)
                item.UserId = appUserId;
            return Ok(response);
        }
    }
}
