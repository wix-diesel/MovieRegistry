using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// ユーザーのほしい映画（Wishlist）に対する HTTP エンドポイントを提供するコントローラ。
    /// </summary>
    [Route("api/v1/users/me/movies/{movieId:long}/wishlist")]
    [ApiController]
    public class UserMovieWishlistController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly IUserMovieWishlistService _wishlistService;
        private readonly ILogger<UserMovieWishlistController> _logger;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public UserMovieWishlistController(
            UserContextHelper userContext,
            IUserMovieWishlistService wishlistService,
            ILogger<UserMovieWishlistController> logger)
        {
            _userContext = userContext;
            _wishlistService = wishlistService;
            _logger = logger;
        }

        /// <summary>
        /// 現在のユーザーの指定映画に対する Wishlist 登録を取得します。
        /// 登録済みの場合は 200 OK、未登録の場合は 404 Not Found を返します。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<UserMovieWishlistDto>> GetWishlistAsync(long movieId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _wishlistService.GetAsync(owner.DataOwnerId, movieId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "Wishlist 登録の取得中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "Wishlist 登録の取得中にエラーが発生しました。");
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
        /// 現在のユーザーの指定映画を Wishlist へ登録します（冪等）。
        /// 成功時は 200 OK、映画がカタログに存在しない場合は 404 Not Found を返します。
        /// </summary>
        [HttpPut]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<ActionResult<UserMovieWishlistDto>> UpsertWishlistAsync(long movieId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _wishlistService.UpsertAsync(owner.DataOwnerId, movieId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                if (result.Error is KeyNotFoundException)
                {
                    return NotFound($"指定された映画 (Id={movieId}) は存在しません。");
                }

                _logger.LogError(result.Error, "Wishlist 登録の保存中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "Wishlist 登録の保存中にエラーが発生しました。");
            }

            var response = result.Value;
            response.UserId = owner.AppUserId;
            return Ok(response);
        }

        /// <summary>
        /// 現在のユーザーの指定映画の Wishlist 登録を解除します（冪等）。
        /// 成功時は 204 No Content を返します。
        /// </summary>
        [HttpDelete]
        [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
        public async Task<IActionResult> DeleteWishlistAsync(long movieId)
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _wishlistService.DeleteAsync(owner.DataOwnerId, movieId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "Wishlist 登録の削除中にエラーが発生しました。MovieId={MovieId}", movieId);
                return StatusCode(500, "Wishlist 登録の削除中にエラーが発生しました。");
            }

            return NoContent();
        }
    }
}
