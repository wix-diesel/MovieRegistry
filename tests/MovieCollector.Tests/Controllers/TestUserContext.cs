using DotNext;
using Moq;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;

namespace MovieCollector.Tests.Controllers;

internal static class TestUserContext
{
    internal static UserContextHelper Firebase { get; } = Create();

    private static UserContextHelper Create()
    {
        var resolver = new Mock<ILegacyUserDataOwnerResolver>(MockBehavior.Strict);
        resolver.Setup(x => x.ResolveAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => Result.FromValue(id));
        return new(resolver.Object);
    }
}
