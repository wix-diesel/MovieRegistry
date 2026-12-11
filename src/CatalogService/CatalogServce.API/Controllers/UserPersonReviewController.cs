using Microsoft.AspNetCore.Authorization;
using DotNext;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// ユーザーの人物レビュー（評価）に対する HTTP エンドポイントを提供するコントローラ。
    /// </summary>
    [Route("api/v1/users/me/persons/{personId:long}/review")]
    [ApiController]
    public class UserPersonReviewController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly IUserPersonReviewService _reviewService;
        private readonly ILogger<UserPersonReviewController> _logger;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public UserPersonReviewController(
            UserContextHelper userContext,
            IUserPersonReviewService reviewService,
            ILogger<UserPersonReviewController> logger)
        {
            _userContext = userContext;
            _reviewService = reviewService;
            _logger = logger;
        }

        /// <summary>
        /// 現在のユーザーの複数人物に対するレビューを一括取得します。
        /// 成功時は人物IDをキー、評価点数を値とする辞書を 200 OK で返します。
        /// </summary>
        [HttpGet("/api/v1/users/me/persons/reviews")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<Dictionary<long, int>>> GetReviewsByPersonIdsAsync([FromQuery] IEnumerable<long> personIds)
        {
            var personIdList = personIds.ToList();
            if (personIdList.Count == 0)
            {
                return Ok(new Dictionary<long, int>());
            }

            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService.GetByPersonIdsAsync(owner.DataOwnerId, personIdList).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "人物レビューの一括取得中にエラーが発生しました。");
                return StatusCode(500, "人物レビューの一括取得中にエラーが発生しました。");
            }

            return Ok(result.Value);
        }

        /// <summary>
        /// 現在のユーザーの指定人物に対するレビューを取得します。
        /// レビューが存在する場合は 200 OK、存在しない場合は 404 Not Found を返します。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<UserPersonReviewDto>> GetReviewAsync(long personId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService.GetAsync(owner.DataOwnerId, personId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "人物レビューの取得中にエラーが発生しました。PersonId={PersonId}", personId);
                return StatusCode(500, "人物レビューの取得中にエラーが発生しました。");
            }

            if (result.Value == null)
            {
                return NotFound();
            }

            var response = result.Value;
            response.UserId = owner.AppUserId;
            return Ok(response);
        }

        /// <summary>
        /// 現在のユーザーの指定人物に対するレビューを追加または更新します。
        /// 成功時は 200 OK を返します。
        /// </summary>
        [HttpPut]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<ActionResult<UserPersonReviewDto>> UpsertReviewAsync(long personId, [FromBody] UpsertUserPersonReviewDto dto)
        {
            if (dto.Rating < 1 || dto.Rating > 10)
            {
                return BadRequest("評価点数は1〜10の整数で入力してください。");
            }

            if (dto.InternalNote != null && dto.InternalNote.Length > 5000)
            {
                return BadRequest("メモは5000文字以内で入力してください。");
            }

            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService
                .UpsertAsync(owner.DataOwnerId, personId, dto.Rating, dto.InternalNote)
                .ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "人物レビューの保存中にエラーが発生しました。PersonId={PersonId}", personId);
                return StatusCode(500, "人物レビューの保存中にエラーが発生しました。");
            }

            var response = result.Value;
            response.UserId = owner.AppUserId;
            return Ok(response);
        }

        /// <summary>
        /// 現在のユーザーの指定人物に対するレビューを削除します。
        /// 成功時は 204 No Content を返します。
        /// </summary>
        [HttpDelete]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<IActionResult> DeleteReviewAsync(long personId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService.DeleteAsync(owner.DataOwnerId, personId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "人物レビューの削除中にエラーが発生しました。PersonId={PersonId}", personId);
                return StatusCode(500, "人物レビューの削除中にエラーが発生しました。");
            }

            return NoContent();
        }
    }
}
