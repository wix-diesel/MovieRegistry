using UserManager.API.Application.DTOs;
using System.Collections.Concurrent;
using DotNext;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieCollector.Shared.Enums;
using MovieRegister.Domain;
using MovieRegister.Services;
using UserManager.API.Application.Interfaces;

namespace MovieRegistry.E2EHost;

internal sealed class TestImages(string scenarioId) : IFileStorageService, IThumbnailStorageService
{
    internal static readonly byte[] Pixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aWQAAAABJRU5ErkJggg==");
    private readonly ConcurrentDictionary<string, (byte[] Content, string ContentType)> images = new();

    /// <inheritdoc />
    public async Task<string?> UploadImageAsync(Stream fileStream, string storagePath, string contentType, CancellationToken cancellationToken = default)
    {
        await UploadAsync(storagePath, fileStream, contentType, cancellationToken);
        return $"http://127.0.0.1:5199/__test/assets/{scenarioId}/{Uri.EscapeDataString(storagePath)}";
    }

    /// <inheritdoc />
    public Task<bool> DeleteImageAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        var key = Uri.TryCreate(storagePath, UriKind.Absolute, out var uri)
            ? Uri.UnescapeDataString(uri.Segments[^1]) : storagePath;
        return Task.FromResult(images.TryRemove(key, out _));
    }

    /// <inheritdoc />
    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        images[blobName] = (buffer.ToArray(), contentType);
    }

    /// <inheritdoc />
    public Task<(Stream Stream, string ContentType)?> DownloadAsync(string blobName, CancellationToken ct = default)
        => Task.FromResult(images.TryGetValue(blobName, out var image)
            ? ((Stream)new ReadOnlyMemoryStream(image.Content), image.ContentType) : ((Stream, string)?)null);

    /// <inheritdoc />
    public Task DeleteAsync(string blobName, CancellationToken ct = default)
    {
        images.TryRemove(blobName, out _);
        return Task.CompletedTask;
    }
}

internal sealed class TestFirebaseAdmin : IFirebaseUserAdmin
{
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, object>> claims = new();
    private readonly ConcurrentDictionary<string, bool> disabled = new();

    /// <inheritdoc />
    public Task<Result<FirebaseUserSnapshot>> GetUserAsync(string uid, CancellationToken ct = default)
        => Task.FromResult(Result.FromValue(new FirebaseUserSnapshot
        {
            Uid = uid,
            Disabled = disabled.GetValueOrDefault(uid),
            CustomClaims = claims.GetValueOrDefault(uid) ?? new Dictionary<string, object>()
        }));

    /// <inheritdoc />
    public Task<Result<bool>> SetCustomClaimsAsync(string uid, IReadOnlyDictionary<string, object> value, CancellationToken ct = default)
    {
        claims[uid] = value;
        return Task.FromResult(Result.FromValue(true));
    }

    /// <inheritdoc />
    public Task<Result<bool>> SetDisabledAsync(string uid, bool value, CancellationToken ct = default)
    {
        disabled[uid] = value;
        return Task.FromResult(Result.FromValue(true));
    }

    /// <inheritdoc />
    public Task<Result<bool>> RevokeRefreshTokensAsync(string uid, CancellationToken ct = default)
        => Task.FromResult(Result.FromValue(true));

    /// <inheritdoc />
    public Task<Result<FirebaseVerifiedIdentity>> VerifyIdTokenAsync(string idToken, CancellationToken ct = default)
        => Task.FromResult(Result.FromValue(new FirebaseVerifiedIdentity { Uid = idToken.Split(':')[1] }));
}

// サービス間通信の応答だけを合成し、ルート・入力検査・業務処理は実際の API を通す。
internal sealed class TestAuthorizationTransport(Func<HttpClient>? userManager) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // E2E の擬似トークンで UserManager の本人用 API を通し、実際の相互登録・解除を反映する。
        if (request.RequestUri?.AbsolutePath == "/internal/v1/authorization/friends" && userManager is not null)
        {
            var check = await request.Content!.ReadFromJsonAsync<MovieCollector.Shared.Authorization.AuthorizationCheckRequest>(ct);
            if (check?.Action != "friends.read") return new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest);
            using var lookup = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me/friends");
            lookup.Headers.Authorization = new("Bearer", check.UserToken);
            return await userManager().SendAsync(lookup, ct);
        }
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = System.Net.Http.Json.JsonContent.Create(new MovieCollector.Shared.Authorization.AuthorizationCheckDecision(
                true, MovieCollector.Shared.Authorization.AuthorizationCheckContract.Allowed, 1, Guid.NewGuid()))
        };
    }

    internal static void Register(IServiceCollection services, Func<HttpClient>? userManager = null) =>
        services.AddHttpClient("UserAuthorization")
            .ConfigurePrimaryHttpMessageHandler(() => new TestAuthorizationTransport(userManager))
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear());
}

internal sealed class TestCatalogTokenProvider : IEntraIdTokenProvider
{
    /// <inheritdoc />
    public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken) =>
        Task.FromResult("e2e-catalog");
}

internal sealed class TestImportTaskTransport : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NoContent));
}

internal sealed class TestTmdbMovieTransport : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/3/search/movie")
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(new { total_pages = 1, results = Array.Empty<object>() })
            });
        if (path.StartsWith("/3/movie/", StringComparison.Ordinal) && int.TryParse(path[9..], out var id) && id is >= 81001 and <= 81008)
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(new
                {
                    id, title = $"TMDB作品 {id}", original_title = $"TMDB Movie {id}",
                    release_date = "2025-01-01", runtime = 100, overview = "放送予定登録の検証用映画"
                })
            });
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }
}

internal sealed class TestMovieProvider : IExternalMovieDataProvider
{
    private int _interruptedAttempts;
    /// <inheritdoc />
    public ExternalProvider Provider => ExternalProvider.Tmdb;

    /// <inheritdoc />
    public Task<MovieAggregate> GetMovieAsync(string externalMovieId, CancellationToken cancellationToken, ExternalContentType contentType = ExternalContentType.Movie)
    {
        if (externalMovieId == "72002" && Interlocked.Increment(ref _interruptedAttempts) <= 3)
            throw new HttpRequestException(null, null, System.Net.HttpStatusCode.ServiceUnavailable);
        if (externalMovieId == "999999") throw new InvalidOperationException("E2E: 外部サービスに作品がありません。");
        var isTv = contentType == ExternalContentType.Tv;
        return Task.FromResult(new MovieAggregate(new MovieMetadata(
            $"Imported {(isTv ? "TV " : string.Empty)}{externalMovieId}", $"取込{(isTv ? "ドラマ" : "作品")} {externalMovieId}", "E2E用の外部作品情報", new DateOnly(2025, 1, 1),
            [], [], [], [], null, null, [], [new(ExternalProvider.Tmdb, externalMovieId,
                $"https://www.themoviedb.org/{(isTv ? "tv" : "movie")}/{externalMovieId}")], [], 100), []));
    }
}
