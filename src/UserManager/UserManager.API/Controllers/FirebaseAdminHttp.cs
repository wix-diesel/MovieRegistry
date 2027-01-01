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
        if (values.Count != 1 || values[0] is not { Length: >= 6 and <= 174 } value || value[0] != '"' || value[^1] != '"')
            return null;

        Span<byte> version = stackalloc byte[128];
        return Convert.TryFromBase64Chars(value.AsSpan(1, value.Length - 2), version, out var length) &&
            length > 0 && value == UserMapper.FormatETag(version[..length].ToArray()) ? version[..length].ToArray() : null;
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
