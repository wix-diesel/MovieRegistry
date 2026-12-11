using Microsoft.AspNetCore.Authorization;
using DotNext;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// ユーザーの映画レビュー（評価）に対する HTTP エンドポイントを提供するコントローラ。
    /// </summary>
    [Route("api/v1/users/me/movies/{movieId:long}/review")]
    [ApiController]
    public class UserMovieReviewController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly IUserMovieReviewService _reviewService;
        private readonly ILogger<UserMovieReviewController> _logger;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public UserMovieReviewController(
            UserContextHelper userContext,
            IUserMovieReviewService reviewService,
            ILogger<UserMovieReviewController> logger)
        {
            _userContext = userContext;
            _reviewService = reviewService;
            _logger = logger;
        }

        /// <summary>
        /// 現在のユーザーの複数映画に対するレビューを一括取得します。
        /// 成功時は映画IDをキー、評価点数を値とする辞書を 200 OK で返します。
        /// </summary>
        [HttpGet("/api/v1/users/me/movies/reviews")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<Dictionary<long, int>>> GetReviewsByMovieIdsAsync([FromQuery] IEnumerable<long> movieIds)
        {
            var movieIdList = movieIds.ToList();
            if (movieIdList.Count == 0)
            {
                return Ok(new Dictionary<long, int>());
            }

            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService.GetByMovieIdsAsync(owner.DataOwnerId, movieIdList).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画レビューの一括取得中にエラーが発生しました。");
                return StatusCode(500, "映画レビューの一括取得中にエラーが発生しました。");
            }

            return Ok(result.Value);
        }

        /// <summary>
        /// 現在のユーザーの指定映画に対するレビューを取得します。
        /// レビューが存在する場合は 200 OK、存在しない場合は 404 Not Found を返します。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<UserMovieReviewDto>> GetReviewAsync(long movieId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService.GetAsync(owner.DataOwnerId, movieId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画レビューの取得中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "映画レビューの取得中にエラーが発生しました。");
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
        /// 現在のユーザーの指定映画に対するレビューを追加または更新します。
        /// 成功時は 200 OK を返します。
        /// </summary>
        [HttpPut]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<ActionResult<UserMovieReviewDto>> UpsertReviewAsync(long movieId, [FromBody] UpsertUserMovieReviewDto dto)
        {
            if (dto.Rating < 1 || dto.Rating > 10)
            {
                return BadRequest("評価点数は1〜10の整数で入力してください。");
            }

            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService.UpsertAsync(owner.DataOwnerId, movieId, dto.Rating).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画レビューの保存中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "映画レビューの保存中にエラーが発生しました。");
            }

            var response = result.Value;
            response.UserId = owner.AppUserId;
            return Ok(response);
        }

        /// <summary>
        /// 現在のユーザーの指定映画に対するレビューを削除します。
        /// 成功時は 204 No Content を返します。
        /// </summary>
        [HttpDelete]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<IActionResult> DeleteReviewAsync(long movieId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _reviewService.DeleteAsync(owner.DataOwnerId, movieId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画レビューの削除中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "映画レビューの削除中にエラーが発生しました。");
            }

            return NoContent();
        }
    }
}
