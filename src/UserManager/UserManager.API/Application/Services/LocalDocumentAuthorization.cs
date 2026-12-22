using System.Security.Claims;
using MovieCollector.Shared.Authorization;

namespace UserManager.API.Application.Services;

/// <summary>UserManager 内で、本人の操作履歴と初版免除から文書要件を確認する。</summary>
public sealed class LocalDocumentAuthorization(
    DocumentStatusService documents, IHttpContextAccessor http, IConfiguration configuration) : IFirebaseHumanDocumentChecker
{
    private readonly bool _enabled = configuration.GetValue<bool>("Documents:EnforcementEnabled");

    /// <inheritdoc />
    public Task<DocumentAuthorizationStatus> CheckDocumentsAsync(string userToken, CancellationToken ct = default)
    {
        if (!_enabled)
            return Task.FromResult(DocumentAuthorizationStatus.Allowed);

        // 共通ハンドラーが検証済みの Firebase 主体と元の Bearer を確認してから呼び出す。
        if (http.HttpContext?.User.Identity is not ClaimsIdentity
            { IsAuthenticated: true, AuthenticationType: FirebaseHumanDefaults.AuthenticationScheme } identity ||
            !Guid.TryParse(identity.FindFirst("app_user_id")?.Value, out var userId) || userId == Guid.Empty)
            return Task.FromResult(DocumentAuthorizationStatus.Forbidden);

        return documents.CheckAuthorizationAsync(userId, ct);
    }

    internal Task<DocumentAuthorizationStatus> CheckUserAsync(Guid userId, CancellationToken ct) =>
        _enabled ? documents.CheckAuthorizationAsync(userId, ct) : Task.FromResult(DocumentAuthorizationStatus.Allowed);
}
