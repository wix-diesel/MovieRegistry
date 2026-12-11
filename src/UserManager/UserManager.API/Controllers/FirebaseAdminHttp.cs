using Microsoft.AspNetCore.Mvc;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Mappers;

namespace UserManager.API.Controllers;

internal static class FirebaseAdminHttp
{
    internal static string? ReadOperationId(this HttpRequest request)
    {
        var values = request.Headers["Idempotency-Key"];
        return values.Count == 1 && values[0] is { Length: > 0 and <= 64 } key &&
            key.All(character => character is >= '!' and <= '~' and not ',') ? key : null;
    }

    internal static byte[]? ReadIfMatch(this HttpRequest request)
    {
        var values = request.Headers.IfMatch;
        if (values.Count != 1 || values[0] is not { Length: 14 } value || value[0] != '"' || value[^1] != '"')
            return null;

        var version = new byte[8];
        return Convert.TryFromBase64Chars(value.AsSpan(1, 12), version, out var length) &&
            length == version.Length && value == UserMapper.FormatETag(version) ? version : null;
    }

    internal static ActionResult MapAdminError(this ControllerBase controller, Exception error) => error switch
    {
        CurrentUserAuthorizationException authorization => authorization.Failure switch
        {
            CurrentUserAuthorizationFailure.Unauthenticated => controller.AdminProblem(StatusCodes.Status401Unauthorized, "authentication_required"),
            CurrentUserAuthorizationFailure.Forbidden => controller.AdminProblem(StatusCodes.Status403Forbidden, "admin_required"),
            _ => controller.AdminProblem(StatusCodes.Status503ServiceUnavailable, "authorization_unavailable")
        },
        FirebaseAdminUserError operation => controller.AdminProblem(operation.Kind switch
        {
            FirebaseAdminUserErrorKind.Validation => StatusCodes.Status400BadRequest,
            FirebaseAdminUserErrorKind.Unauthorized => StatusCodes.Status401Unauthorized,
            FirebaseAdminUserErrorKind.Gone => StatusCodes.Status410Gone,
            FirebaseAdminUserErrorKind.NotFound => StatusCodes.Status404NotFound,
            FirebaseAdminUserErrorKind.Conflict => StatusCodes.Status409Conflict,
            FirebaseAdminUserErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            FirebaseAdminUserErrorKind.PreconditionFailed => StatusCodes.Status412PreconditionFailed,
            _ => StatusCodes.Status503ServiceUnavailable
        }, operation.Code),
        _ => controller.AdminProblem(StatusCodes.Status500InternalServerError, "internal_error")
    };

    internal static ActionResult AdminProblem(this ControllerBase controller, int status, string code, string? detail = null)
    {
        if (status == StatusCodes.Status503ServiceUnavailable)
            controller.Response.Headers.RetryAfter = "60";
        if (status == StatusCodes.Status401Unauthorized)
            controller.Response.Headers.WWWAuthenticate = "Bearer";
        return controller.Problem(statusCode: status, detail: detail, extensions: new Dictionary<string, object?>
        {
            ["code"] = code
        });
    }
}
