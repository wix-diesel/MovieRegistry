using System.Text.Json;
using Azure;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieRegistry.ImageJobs;

namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>未検証原本を非公開領域へ置き、Function の処理結果だけを採用します。</summary>
public sealed class BlobImageUploadDispatcher : IImageUploadDispatcher
{
    private readonly MovieDbContext _db;
    private readonly IMovieCacheService _movieCache;
    private readonly IPersonCacheService _personCache;
    private readonly IMovieRepository _movies;
    private readonly Lazy<ImageJobStorage> _storage;
    private readonly IWebHostEnvironment _environment;
    /// <summary>API 側の接続とキャッシュを設定します。</summary>
    public BlobImageUploadDispatcher(MovieDbContext db, IOptions<ImageJobOptions> options,
        IMovieCacheService movieCache, IPersonCacheService personCache, IMovieRepository movies, IWebHostEnvironment environment)
    {
        _db = db; _movieCache = movieCache; _personCache = personCache; _movies = movies; _environment = environment;
        _storage = new(() => new ImageJobStorage(options));
    }
    /// <inheritdoc />
    public async Task<string> StageAsync(Stream input, string contentType, string folder, long entityId, Image image, CancellationToken cancellationToken = default)
    {
        var store = _storage.Value;
        if (store.Options.LocalEvents && !_environment.IsDevelopment())
            throw new InvalidOperationException("ローカルイベントは Development 環境だけで使用できます。");
        if (!Uri.TryCreate(store.Options.PublicBaseUrl, UriKind.Absolute, out var publicUrl) || publicUrl.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("ImageJobs:PublicBaseUrl を設定してください。");
        var key = FormattableString.Invariant($"{folder}/{entityId}/{image.Id}-{Guid.NewGuid():N}.webp");
        var outputUrl = publicUrl.ToString().TrimEnd('/') + "/" + key;
        image.Path = outputUrl;
        image.ProcessingKey = key;
        image.ProcessingStatus = "Pending";
        image.ProcessingError = null;
        await _db.SaveChangesAsync(cancellationToken);
        var blob = store.Blob(store.Options.InputContainer, key);
        var response = await blob.UploadAsync(input, new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/octet-stream" },
            Metadata = new Dictionary<string, string> { ["originalcontenttype"] = contentType.ToLowerInvariant() }
        }, cancellationToken);
        if (store.Options.LocalEvents)
            await store.Queue.SendMessageAsync(store.Event(key, response.Value.ETag.ToString()), cancellationToken);
        if (image.PersonId is long personId)
            await _personCache.InvalidateAsync(personId, await _db.Persons.Where(p => p.Id == personId).SelectMany(p => p.ExternalIds).ToListAsync(cancellationToken));
        return outputUrl;
    }
    /// <inheritdoc />
    public async Task<ImageDto?> GetAsync(long imageId, CancellationToken cancellationToken = default)
    {
        var image = await _db.Images.SingleOrDefaultAsync(i => i.Id == imageId, cancellationToken);
        if (image is null) return null;
        if (image.ProcessingStatus == "Pending" && image.ProcessingKey is not null)
        {
            ImageJobResult? result = null;
            try
            {
                var blob = _storage.Value.Blob(_storage.Value.Options.StatusContainer, image.ProcessingKey);
                result = JsonSerializer.Deserialize<ImageJobResult>((await blob.DownloadContentAsync(cancellationToken)).Value.Content, ImageJobStorage.Json);
            }
            catch (RequestFailedException e) when (e.Status == 404) { }
            if (result is null && DateTime.UtcNow - image.CreatedAt > TimeSpan.FromMinutes(30))
            {
                result = new("Failed", "画像処理が完了しませんでした。画像を削除して再アップロードしてください。");
            }
            if (result?.Status == "Deleted") result = new("Failed", "画像処理は中止されました。");
            if (result?.Status is "Ready" or "Failed")
            {
                image.ProcessingStatus = result.Status;
                image.ProcessingError = result.Status == "Failed" ? result.Error : null;
                try { await _db.SaveChangesAsync(cancellationToken); }
                catch (DbUpdateConcurrencyException) { return null; }
                if (image.MovieId is long movieId)
                    await _movieCache.InvalidateAsync(movieId, await _movies.GetExternalIdsByMovieIdAsync(movieId));
                if (image.PersonId is long personId)
                    await _personCache.InvalidateAsync(personId, await _db.Persons.Where(p => p.Id == personId).SelectMany(p => p.ExternalIds).ToListAsync(cancellationToken));
            }
        }
        return new ImageDto { Id = image.Id, Path = image.Path, Description = image.Description,
            Source = image.Source.ToString(), ProcessingStatus = image.ProcessingStatus, ProcessingError = image.ProcessingError };
    }
}
