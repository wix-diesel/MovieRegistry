using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.E2EHost;

internal sealed class TestImageDispatcher(IFileStorageService storage, MovieDbContext db) : IImageUploadDispatcher
{
    /// <inheritdoc />
    public async Task<string> StageAsync(Stream input, string contentType, string folder, long entityId, Image image, CancellationToken cancellationToken = default)
        => await storage.UploadImageAsync(input, $"{folder}/{entityId}/{image.Id}.png", contentType, cancellationToken)
            ?? throw new IOException("テスト用画像保存失敗");
    /// <inheritdoc />
    public async Task<ImageDto?> GetAsync(long imageId, CancellationToken cancellationToken = default)
    {
        var image = await db.Images.SingleOrDefaultAsync(i => i.Id == imageId, cancellationToken);
        return image is null ? null : new ImageDto { Id = image.Id, Path = image.Path, Description = image.Description, ProcessingStatus = "Ready" };
    }
}
