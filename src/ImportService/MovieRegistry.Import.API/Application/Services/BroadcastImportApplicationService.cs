using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotNext;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegister.Services;
using MovieRegister.Tmdb;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>放送予定の受付と映画照合を行う。</summary>
public sealed class BroadcastImportApplicationService(IImportTaskRepository repository,
    IHttpClientFactory httpClients, TmdbApiClient tmdb, IMovieRegistrationOrchestrator registration,
    ILogger<BroadcastImportApplicationService> logger, ImportJobDispatch? dispatch = null)
{
    internal const int MaxRequestBytes = 2 * 1024 * 1024;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private const string CatalogPath = "/internal/v1/catalog/broadcast-imports";

    /// <summary>入力を検証し、書込みを行わずに照合結果を返す。</summary>
    public async Task<Result<BroadcastImportOutcome>> PreviewAsync(BroadcastImportRequest request, CancellationToken ct)
    {
        if (Validate(request) is { } error) return Result.FromException<BroadcastImportOutcome>(error);
        try
        {
            using var client = httpClients.CreateClient("Catalog");
            var plan = await BuildPlanAsync(request, client, preview: true, ct);
            var uniqueMovies = new HashSet<object>();
            var schedules = new HashSet<(object Identity, string Band, string Channel, DateTime Start)>();
            var movies = new List<ImportItemResultDto>();
            var rows = new List<BroadcastImportRowResult>();
            foreach (var (item, index) in plan.Select((item, index) => (item, index)))
            {
                var input = item.Input;
                var title = item.Match?.Title ?? item.Movie?.Title ?? input.Title;
                var reason = item.Reason;
                string? source = null;
                if (reason is null)
                {
                    object identity = item.Match?.MovieId is { } id ? id : MovieKey(item.Movie!);
                    if (!schedules.Add((identity, input.Band.Trim().ToUpperInvariant(), input.ChannelName.Trim().ToUpperInvariant(), input.StartsAt.UtcDateTime)))
                        reason = "入力内で放送予定が重複しています。";
                    else if (item.Movie is { } movie && uniqueMovies.Add(identity))
                    {
                        source = movie.TmdbId.HasValue ? "TMDB" : "JSON";
                        movies.Add(new ImportItemResultDto { Title = movie.Title, Source = source, Status = RegisterStatus.Success });
                    }
                }
                var status = item.Failed ? RegisterStatus.Failure : reason is null ? RegisterStatus.Success : RegisterStatus.Skipped;
                rows.Add(new(index + 1, input, title, status, reason, source));
            }
            return Result.FromValue(new BroadcastImportOutcome(rows, movies));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "放送予定のプレビューを取得できませんでした。");
            return Result.FromException<BroadcastImportOutcome>(ex);
        }
    }

    /// <summary>依頼者と入力を永続化して放送予定ジョブを受付する。</summary>
    public async Task<Result<Guid>> EnqueueAsync(BroadcastImportRequest request, ImportTaskRequester requester, CancellationToken ct)
    {
        if (Validate(request) is { } error) return Result.FromException<Guid>(error);
        try
        {
            var source = request.Source?.Trim();
            var receipt = new BroadcastImportReceipt(string.IsNullOrEmpty(source) ? "貼り付け入力" : source, request.Items.Count,
                request.RegisterMissingMovies, request.RegisterMissingMovies && request.RegisterWithoutTmdb);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new ImportTaskPayload { Type = "broadcast", Broadcast = request }, JsonOptions);
            if (payload.Length > MaxRequestBytes) return Result.FromException<Guid>(new ImportPayloadTooLargeException());

            var task = await ImportTaskEnqueue.SaveAsync(repository, dispatch, payload, requester, ct,
                JsonSerializer.Serialize(receipt, JsonOptions));
            return Result.FromValue(task.TaskId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "放送予定の登録ジョブを作成できませんでした。");
            return Result.FromException<Guid>(ex);
        }
    }

    internal async Task<BroadcastImportOutcome> ExecuteAsync(BroadcastImportRequest request, ImportTaskContext context, CancellationToken ct, bool isResuming = false)
    {
        using var client = httpClients.CreateClient("Catalog");
        if (isResuming)
        {
            using var receiptRequest = new HttpRequestMessage(HttpMethod.Post, CatalogPath + "/receipt");
            receiptRequest.Headers.Add(ImportTaskContext.HeaderName, context.ToString());
            using var receipt = await client.SendAsync(receiptRequest, ct);
            if (receipt.StatusCode != HttpStatusCode.NoContent)
            {
                receipt.EnsureSuccessStatusCode();
                return await receipt.Content.ReadFromJsonAsync<BroadcastImportOutcome>(JsonOptions, ct)
                    ?? throw new ImportRetryableException();
            }
        }

        var plan = await BuildPlanAsync(request, client, preview: false, ct);
        async Task<BroadcastImportOutcome> ApplyAsync()
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, CatalogPath) { Content = JsonContent.Create(plan, options: JsonOptions) };
            message.Headers.Add(ImportTaskContext.HeaderName, context.ToString());
            using var response = await client.SendAsync(message, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<BroadcastImportOutcome>(JsonOptions, ct)
                ?? throw new InvalidOperationException("放送予定の登録結果が空です。");
        }
        try { return await ApplyAsync(); }
        catch (ImportRetryableException ex) when (!ct.IsCancellationRequested && (ex.RetryAfter is null || ex.RetryAfter <= TimeSpan.FromMinutes(1)))
        {
            // 応答が失われても、再照会とタスク ID による同一結果の取得で二重登録を防ぐ。
            await Task.Delay(ex.RetryAfter is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(2), ct);
            return await ApplyAsync();
        }
    }

    private static ArgumentException? Validate(BroadcastImportRequest? request)
    {
        if (request?.Items is not { Count: > 0 and <= 500 }) return new("放送予定を1〜500件で指定してください。");
        if (request.Source?.Length > 255 || request.Source?.Any(char.IsControl) == true) return new("入力元の名前が不正です。");
        for (var index = 0; index < request.Items.Count; index++)
        {
            var item = request.Items[index];
            var issue = item is null ? "放送予定を指定してください。" : item.ValidateItem();
            if (issue is not null) return new($"{index + 1}件目: {issue}");
        }
        return null;
    }

    private async Task<BroadcastImportPlanRow[]> BuildPlanAsync(BroadcastImportRequest request, HttpClient client, bool preview, CancellationToken ct)
    {
        var groups = request.Items.Select((item, index) => (item, index))
            .GroupBy(row => (row.item.MovieId, row.item.TmdbId, Title: row.item.Title?.Trim(), row.item.ProductionYear));
        var plan = new BroadcastImportPlanRow[request.Items.Count];

        // 映画登録時は人物やジャンルを同じバッチ内で再利用できるよう、一作品ずつ処理する。
        await Parallel.ForEachAsync(groups, new ParallelOptions { MaxDegreeOfParallelism = preview ? 6 : 1, CancellationToken = ct }, async (group, token) =>
        {
            var resolution = await ResolveAsync(group.First().item, request, client, preview, token);
            foreach (var (item, index) in group) plan[index] = resolution with { Input = item };
        });
        return plan;
    }

    private async Task<BroadcastImportPlanRow> ResolveAsync(BroadcastImportItem input, BroadcastImportRequest request, HttpClient client, bool preview, CancellationToken ct)
    {
        var title = input.Title?.Trim();
        var match = await LookupAsync(client, input.MovieId, input.TmdbId, title, input.ProductionYear, ct);
        if (match.Ambiguous) return new(input, null, null, "MovieRegistryに複数の候補が見つかりました。", true);
        if (match.MovieId.HasValue) return new(input, match, null);
        if (input.MovieId.HasValue) return new(input, null, null, "指定した映画 ID がMovieRegistryに存在しません。");
        if (!request.RegisterMissingMovies) return new(input, null, null, "MovieRegistryに映画が未登録です。");

        long? tmdbId;
        try
        {
            tmdbId = input.TmdbId;
            if (tmdbId is null)
            {
                var candidates = await tmdb.FindExactMoviesAsync(title!, input.ProductionYear, ct);
                if (candidates.Count > 1) return new(input, null, null, "TMDBに複数の候補が見つかりました。", true);
                tmdbId = candidates.Count == 1 ? candidates[0] : null;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && (preview || !ImportRetryableException.IsTransient(ex)))
        {
            logger.LogWarning("TMDB の映画検索に失敗しました。ErrorType={ErrorType}", ex.GetType().Name);
            return new(input, null, null, "TMDBへの照会に失敗しました。", true);
        }

        if (tmdbId.HasValue)
        {
            if (input.TmdbId is null)
            {
                match = await LookupAsync(client, null, tmdbId, null, null, ct);
                if (match.Ambiguous) return new(input, null, null, "TMDB IDが複数の登録済み映画に対応しています。", true);
                if (match.MovieId.HasValue) return new(input, match, null);
            }
            var resolution = preview
                ? await PreviewTmdbMovieAsync(input, tmdbId.Value, ct)
                : await RegisterTmdbMovieAsync(input, tmdbId.Value, client, ct);
            if (resolution is not null) return resolution;
        }

        if (!request.RegisterWithoutTmdb) return new(input, null, null, "TMDBに作品が見つかりません。");
        if (string.IsNullOrEmpty(title)) return new(input, null, null, "入力に作品名（title）がありません。");
        var existing = await LookupAsync(client, null, null, title, input.ProductionYear, ct);
        if (existing.Ambiguous) return new(input, null, null, "MovieRegistryに複数の候補が見つかりました。", true);
        return existing.MovieId.HasValue ? new(input, existing, null)
            : new(input, null, new(title, title, null, null, string.Empty, input.ProductionYear, null));
    }

    private async Task<BroadcastImportPlanRow?> PreviewTmdbMovieAsync(BroadcastImportItem input, long tmdbId, CancellationToken ct)
    {
        try
        {
            var movie = await tmdb.GetMovieAsync(tmdbId.ToString(CultureInfo.InvariantCulture), ct);
            if (movie.Id != tmdbId || string.IsNullOrWhiteSpace(movie.Title))
                return new(input, null, null, "TMDBから有効な作品情報を取得できませんでした。", true);
            return new(input, null, new(movie.Title, movie.OriginalTitle,
                DateOnly.TryParseExact(movie.ReleaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var released)
                    ? released : null, movie.Runtime, movie.Overview, null, tmdbId));
        }
        catch (TmdbTitleNotFoundException) { return null; }
        catch (Exception ex) when (ex is not (ImportAuthorizationException or OperationCanceledException))
        {
            logger.LogWarning(ex, "放送予定の TMDB 映画の照会に失敗しました。TMDB ID: {TmdbId}", tmdbId);
            return new(input, null, null, "TMDBへの照会に失敗しました。", true);
        }
    }

    private async Task<BroadcastImportPlanRow?> RegisterTmdbMovieAsync(BroadcastImportItem input, long tmdbId, HttpClient client, CancellationToken ct)
    {
        var result = await registration.RegisterBroadcastMovieAsync(
            new(ExternalProvider.Tmdb, tmdbId.ToString(CultureInfo.InvariantCulture)), ct);
        if (result.IsSuccessful)
        {
            var registered = result.Value;
            return registered.MovieId is { } id
                ? new(input, new(id, registered.Title), null)
                : new(input, null, null, "MovieRegistryに映画が見つかりません。");
        }

        var error = result.Error;
        if (error is ImportAuthorizationException || (error is not null && ImportRetryableException.IsTransient(error)))
            ExceptionDispatchInfo.Throw(error);
        if (error is TmdbTitleNotFoundException) return null;
        if (error is HttpRequestException { StatusCode: HttpStatusCode.Conflict })
        {
            var match = await LookupAsync(client, null, tmdbId, null, null, ct);
            return match.MovieId.HasValue ? new(input, match, null)
                : new(input, null, null, "映画の登録が競合しました。", true);
        }

        logger.LogWarning(error, "放送予定の TMDB 映画の登録に失敗しました。TMDB ID: {TmdbId}", tmdbId);
        return new(input, null, null, "TMDB映画の登録に失敗しました。", true);
    }

    private static async Task<BroadcastMovieMatch> LookupAsync(HttpClient client, long? movieId, long? tmdbId,
        string? title, int? year, CancellationToken ct)
    {
        var path = $"{CatalogPath}/movie?movieId={movieId}&tmdbId={tmdbId}&title={Uri.EscapeDataString(title ?? string.Empty)}&year={year}";
        return await client.GetFromJsonAsync<BroadcastMovieMatch>(path, JsonOptions, ct)
            ?? throw new InvalidOperationException("映画の照合結果が空です。");
    }

    private static object MovieKey(BroadcastMovieDraft movie) => movie.TmdbId is { } id
        ? ("TMDB", id) : (movie.Title.ToUpperInvariant(), movie.ProductionYear);
}
