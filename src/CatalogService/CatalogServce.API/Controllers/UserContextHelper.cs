using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers;

/// <summary>API の内部ユーザー ID と個人データの保存先 ID を保持する。</summary>
/// <param name="AppUserId">API のレスポンスに含める本人の ID。</param>
/// <param name="DataOwnerId">個人データの照合に使用する保存キー。</param>
public readonly record struct UserDataContext(Guid AppUserId, Guid DataOwnerId);

/// <summary>認証済みの内部ユーザー ID から個人データの保存先を解決する。</summary>
public sealed class UserContextHelper
{
    private const string MissingUserId = "ユーザーIDクレームが取得できませんでした。";
    private readonly ILegacyUserDataOwnerResolver _resolver;

    /// <summary>ローカルの所有者対応表を受け取る。</summary>
    public UserContextHelper(ILegacyUserDataOwnerResolver resolver)
    {
        _resolver = resolver;
    }

    /// <summary>個人データの操作に必要な本人の ID を取得する。</summary>
    public async Task<(UserDataContext Owner, ActionResult? Error)> ResolveAsync(ControllerBase controller)
    {
        var (owner, error) = await ResolveOptionalAsync(controller);
        return (owner.GetValueOrDefault(), error ?? (owner is null ? controller.Unauthorized(MissingUserId) : null));
    }

    /// <summary>閲覧用に本人の ID を取得する。</summary>
    public async Task<(UserDataContext? Owner, ActionResult? Error)> ResolveOptionalAsync(ControllerBase controller)
    {
        if (controller.User.Identity is not ClaimsIdentity
            { IsAuthenticated: true, AuthenticationType: FirebaseHumanDefaults.AuthenticationScheme } identity ||
            !Guid.TryParse(identity.FindFirst("app_user_id")?.Value, out var appUserId) || appUserId == Guid.Empty)
        {
            return (null, controller.Unauthorized(MissingUserId));
        }

        var cancellationToken = controller.HttpContext.RequestAborted;
        var resolved = await _resolver.ResolveAsync(appUserId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!resolved.IsSuccessful)
            return (null, controller.Problem(statusCode: 503, title: "個人データの所有者を確認できませんでした。"));

        return (new UserDataContext(appUserId, resolved.Value), null);
    }
}
