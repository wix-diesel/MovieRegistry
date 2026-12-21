using MovieCollector.Shared.Authorization;

namespace UserManager.API.Application.Errors;

internal sealed class ProfileDocumentAuthorizationException(DocumentAuthorizationStatus status) : Exception
{
    internal DocumentAuthorizationStatus Status { get; } = status;
}
