using Microsoft.AspNetCore.Authorization;
using DotNext;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// ユーザーの映画所有情報に対する HTTP エンドポイントを提供するコントローラ。
    /// </summary>
    [Route("api/v1/users/me/movies/{movieId:long}/ownership")]
    [ApiController]
    public class UserMovieOwnershipController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly IUserMovieOwnershipService _ownershipService;
        private readonly ILogger<UserMovieOwnershipController> _logger;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public UserMovieOwnershipController(
            UserContextHelper userContext,
            IUserMovieOwnershipService ownershipService,
            ILogger<UserMovieOwnershipController> logger)
        {
            _userContext = userContext;
            _ownershipService = ownershipService;
            _logger = logger;
        }

        /// <summary>
        /// 現在のユーザーの指定映画に対する所有情報を取得します。
        /// 所有している場合は 200 OK、所有していない場合は 404 Not Found を返します。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<UserMovieOwnershipDto>> GetOwnershipAsync(long movieId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _ownershipService.GetAsync(owner.DataOwnerId, movieId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画所有情報の取得中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "映画所有情報の取得中にエラーが発生しました。");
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
        /// 現在のユーザーの指定映画に対する所有情報を追加または更新します。
        /// 成功時は 200 OK を返します。
        /// </summary>
        [HttpPut]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<ActionResult<UserMovieOwnershipDto>> UpsertOwnershipAsync(long movieId, [FromBody] UpsertUserMovieOwnershipDto dto)
        {
            if (dto.Memo != null && dto.Memo.Length > 500)
            {
                return BadRequest("メモは500文字以内で入力してください。");
            }

            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _ownershipService.UpsertAsync(owner.DataOwnerId, movieId, dto.Memo).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画所有情報の保存中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "映画所有情報の保存中にエラーが発生しました。");
            }

            var response = result.Value;
            response.UserId = owner.AppUserId;
            return Ok(response);
        }

        /// <summary>
        /// 現在のユーザーの指定映画に対する所有情報を削除します。
        /// 成功時は 204 No Content を返します。
        /// </summary>
        [HttpDelete]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<IActionResult> DeleteOwnershipAsync(long movieId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _ownershipService.DeleteAsync(owner.DataOwnerId, movieId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "映画所有情報の削除中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "映画所有情報の削除中にエラーが発生しました。");
            }

            return NoContent();
        }
    }
}
