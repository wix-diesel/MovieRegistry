using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// ユーザーダッシュボードに対する HTTP エンドポイントを提供するコントローラ。
    /// </summary>
    [Route("api/v1/users/me/dashboard")]
    [ApiController]
    public class UserDashboardController : ControllerBase
    {
        private readonly UserContextHelper _userContext;
        private readonly IUserDashboardService _dashboardService;
        private readonly ILogger<UserDashboardController> _logger;

        /// <summary>操作に必要なサービスと本人の解決処理を受け取る。</summary>
        public UserDashboardController(
            UserContextHelper userContext,
            IUserDashboardService dashboardService,
            ILogger<UserDashboardController> logger)
        {
            _userContext = userContext;
            _dashboardService = dashboardService;
            _logger = logger;
        }

        /// <summary>
        /// 現在のユーザーのダッシュボード統計情報（所有映画数・Wishlist 数・レビュー数）を取得します。
        /// 成功時は 200 OK を返します。
        /// </summary>
        [HttpGet("stats")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<UserDashboardStatsDto>> GetStatsAsync()
        {
            var (owner, error) = await _userContext.ResolveAsync(this);
            if (error != null) return error;

            var result = await _dashboardService.GetStatsAsync(owner.DataOwnerId).ConfigureAwait(false);
            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "ダッシュボード統計情報の取得中にエラーが発生しました。");
                return StatusCode(500, "ダッシュボード統計情報の取得中にエラーが発生しました。");
            }

            return Ok(result.Value);
        }
    }
}
