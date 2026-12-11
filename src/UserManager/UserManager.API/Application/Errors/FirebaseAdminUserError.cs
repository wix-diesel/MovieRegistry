namespace UserManager.API.Application.Errors;

internal enum FirebaseAdminUserErrorKind
{
    Validation,
    Unauthorized,
    Gone,
    NotFound,
    Conflict,
    Forbidden,
    PreconditionFailed,
    Unavailable
}

internal sealed class FirebaseAdminUserError(FirebaseAdminUserErrorKind kind, string code) : Exception
{
    internal FirebaseAdminUserErrorKind Kind { get; } = kind;
    internal string Code { get; } = code;
}
