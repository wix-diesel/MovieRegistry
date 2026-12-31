using MovieCollector.Shared.Authorization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CsvHelper;
using DotNext;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;
using MovieRegister.Tmdb;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>
/// 映画を一括登録するアプリケーション サービス。
/// 非同期メソッドは <see cref="DotNext.Result{T}"/> にラップして返却します。
/// </summary>
public sealed class MovieImportApplicationService : IMovieImportApplicationService
{
    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    internal const int MaxPayloadBytes = 32 * 1024 * 1024;

    private const string CsvColumnName = "TMDB ID";
    private const string CsvTypeColumnName = "Type";
    private const string RegistrationFailureMessage = "作品の登録中にエラーが発生しました。詳細については管理者にお問い合わせください。";

    private readonly IMovieRegistrationOrchestrator _orchestrator;
    private readonly IImportTaskRepository _taskRepository;
    private readonly ImportJobDispatch? _dispatch;
    private readonly ImportItemExecution? _items;
    private readonly ILogger<MovieImportApplicationService> _logger;

    /// <summary>
    /// <see cref="MovieImportApplicationService"/> の新しいインスタンスを生成する。
    /// </summary>
    public MovieImportApplicationService(
        IMovieRegistrationOrchestrator orchestrator,
        IImportTaskRepository taskRepository,
        ILogger<MovieImportApplicationService> logger,
        ImportJobDispatch? dispatch = null, ImportItemExecution? items = null)
    {
        _orchestrator = orchestrator;
        _taskRepository = taskRepository;
        _dispatch = dispatch;
        _items = items;
        _logger = logger;
    }

    /// <inheritdoc />
    public bool ValidateCsvText(string csvText)
    {
        if (string.IsNullOrWhiteSpace(csvText))
        {
            return false;
        }

        var config = new CsvReaderOptions
        {
            HasHeader = true,
            Separator = ',',
            MalformedData = CsvMalformedDataHandling.Throw,
            MissingField = CsvMissingFieldHandling.Throw,
            TrackLineNumbers = true,
            NormalizeHeaderName = header => header.ToLowerInvariant()
        };

        using var reader = new StringReader(csvText);
        using var csv = CsvReader.Create(reader, config);

        try
        {
            csv.ReadHeader();

            return csv.Headers.Contains(CsvColumnName, StringComparer.OrdinalIgnoreCase);
        }
        catch (CsvFormatException ex)
        {
            // 不正なCSVフォーマットの場合は例外を外へ伝播させず、バリデーションNGとして false を返す
            _logger.LogWarning(ex, "CSVの検証中にフォーマットエラーが発生しました。");
            return false;
        }
    }

    /// <inheritdoc />
    public bool ValidateJsonMovies(IEnumerable<MovieImportDto>? movies)
    {
        return movies != null && movies.Any();
    }

    /// <inheritdoc />
    public async Task<Result<Guid>> EnqueueCsvImportAsync(string csvText, ExternalProvider provider, ImportTaskRequester requester, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null)
    {
        try
        {
            var payload = new ImportTaskPayload
            {
                Type = "csv",
                ContentType = contentType,
                CsvText = csvText,
                Provider = provider,
                DuplicateMode = duplicateMode,
            };

            var id = await CreateAndEnqueueTaskAsync(payload, requester, cancellationToken);
            return Result.FromValue(id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "CSV インポートタスクの作成中にエラーが発生しました。");
            return Result.FromException<Guid>(ex);
        }
    }

    /// <inheritdoc />
    public async Task<Result<Guid>> EnqueueJsonImportAsync(IEnumerable<MovieImportDto> movies, ImportTaskRequester requester, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken)
    {
        try
        {
            var payload = new ImportTaskPayload
            {
                Type = "json",
                Movies = movies.ToList(),
                DuplicateMode = duplicateMode,
            };

            var id = await CreateAndEnqueueTaskAsync(payload, requester, cancellationToken);
            return Result.FromValue(id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "JSON インポートタスクの作成中にエラーが発生しました。");
            return Result.FromException<Guid>(ex);
        }
    }

    /// <inheritdoc />
    public async Task<Result<Guid>> EnqueuePlainTextImportAsync(string text, ExternalProvider provider, ImportTaskRequester requester, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null)
    {
        try
        {
            var payload = new ImportTaskPayload
            {
                Type = "plaintext",
                ContentType = contentType,
                PlainText = text,
                Provider = provider,
                DuplicateMode = duplicateMode,
            };

            var id = await CreateAndEnqueueTaskAsync(payload, requester, cancellationToken);
            return Result.FromValue(id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "平文テキストインポートタスクの作成中にエラーが発生しました。");
            return Result.FromException<Guid>(ex);
        }
    }

    /// <inheritdoc />
    public Task<Result<ImportResult>> ImportFromPlainTextAsync(string text, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null)
    {
        var ids = text.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return ImportIdsAsync(ids.Select((id, index) => (index + 1, id, contentType ?? ExternalContentType.Movie)),
            provider, duplicateMode, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<ImportResult>> ImportFromCsvStreamAsync(Stream stream, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null)
    {
        try
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var csvText = await reader.ReadToEndAsync(cancellationToken);
            return await ImportFromCsvTextAsync(csvText, provider, duplicateMode, cancellationToken, contentType);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
        {
            _logger.LogError(ex, "CSV ストリームの読み込み中にエラーが発生しました。");
            return Result.FromException<ImportResult>(ex);
        }
    }

    /// <inheritdoc />
    public Task<Result<ImportResult>> ImportFromCsvTextAsync(string csvText, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null) =>
        ImportIdsAsync(ReadCsvRows(csvText, contentType, cancellationToken), provider, duplicateMode, cancellationToken);

    private IEnumerable<(int Line, string Id, ExternalContentType Type)> ReadCsvRows(string text, ExternalContentType? contentType, CancellationToken ct)
    {
        var config = new CsvReaderOptions
        {
            HasHeader = true,
            Separator = ',',
            MalformedData = CsvMalformedDataHandling.Throw,
            MissingField = CsvMissingFieldHandling.Throw,
            TrackLineNumbers = true,
            NormalizeHeaderName = header => header.ToLowerInvariant()
        };
        using var reader = new StringReader(text);
        using var csv = CsvReader.Create(reader, config);
        csv.ReadHeader();
        if (!csv.Headers.Contains(CsvColumnName, StringComparer.OrdinalIgnoreCase))
        {
            _logger.LogWarning("CSV に '{ColumnName}' 列が見つかりません。", CsvColumnName);
            yield break;
        }

        var hasType = csv.Headers.Contains(CsvTypeColumnName, StringComparer.OrdinalIgnoreCase);
        while (csv.Read())
        {
            ct.ThrowIfCancellationRequested();
            var id = csv.GetString(CsvColumnName)?.Trim();
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var typeIndex = hasType ? csv.GetFieldIndex(CsvTypeColumnName) : -1;
            var type = typeIndex >= 0 && typeIndex < csv.FieldCount ? csv.GetString(typeIndex) : null;
            yield return ((int)csv.LineNumber, id, contentType ?? ParseExternalContentType(type));
        }
    }

    private Task<Result<ImportResult>> ImportIdsAsync(IEnumerable<(int Line, string Id, ExternalContentType Type)> rows,
        ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken ct) =>
        ImportItemsAsync(rows, async row =>
        {
            try
            {
                var registration = await _orchestrator.RegisterAsync(new ExternalMovieId(provider, row.Id, row.Type), ct, duplicateMode);
                return ResultFor(row, provider, registration.IsSkipped ? RegisterStatus.Skipped : RegisterStatus.Success,
                    registration.Title, registration.IsSkipped ? null : registration.MovieId);
            }
            catch (Exception ex) when (IsItemFailure(ex))
            {
                var failure = ResultFor(row, provider, RegisterStatus.Failure, null, null);
                failure.ErrorMessage = DescribeIdImportFailure(ex, row.Id);
                return failure;
            }
        }, (row, receipt) => ResultFor(row, provider, RegisterStatus.Success, receipt.OriginalTitle, receipt.MovieId), ct);

    private static ImportItemResultDto ResultFor((int Line, string Id, ExternalContentType Type) row, ExternalProvider provider,
        RegisterStatus status, string? title, long? movieId) =>
        new() { LineNumber = row.Line, Provider = provider, ProviderId = row.Id, Status = status, Title = title, MovieId = movieId };

    /// <inheritdoc />
    public async Task<Result<ImportResult>> ImportFromJsonStreamAsync(Stream stream, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken)
    {
        try
        {
            var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            jsonOptions.Converters.Add(new JsonStringEnumConverter());

            var movies = await JsonSerializer.DeserializeAsync<List<MovieImportDto>>(stream, jsonOptions, cancellationToken)
                         ?? [];

            return await ImportFromJsonAsync(movies, duplicateMode, cancellationToken);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
        {
            _logger.LogError(ex, "JSON ストリームの読み込み中にエラーが発生しました。");
            return Result.FromException<ImportResult>(ex);
        }
    }

    /// <inheritdoc />
    public Task<Result<ImportResult>> ImportFromJsonAsync(IEnumerable<MovieImportDto> movies, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken)
    {
        var masterResolver = new MovieImportMasterResolver();
        return ImportItemsAsync(movies as IReadOnlyCollection<MovieImportDto> ?? movies.ToList(), async movie =>
        {
            if (movie is null)
                return new ImportItemResultDto { Status = RegisterStatus.Failure, ErrorMessage = "映画データが null です。" };

            var title = GetTitle(movie);
            try
            {
                var registration = await _orchestrator.RegisterFromDtoAsync(movie, cancellationToken, duplicateMode, masterResolver);
                return registration.IsSkipped
                    ? new ImportItemResultDto { Title = title, Status = RegisterStatus.Skipped }
                    : new ImportItemResultDto { Title = title, Status = RegisterStatus.Success, MovieId = registration.MovieId };
            }
            catch (Exception ex) when (IsItemFailure(ex))
            {
                _logger.LogError("作品の登録中にエラーが発生しました。ErrorType={ErrorType}", ex.GetType().Name);
                return new ImportItemResultDto { Title = title, Status = RegisterStatus.Failure, ErrorMessage = RegistrationFailureMessage };
            }
        }, (movie, receipt) => new ImportItemResultDto
        {
            Title = GetTitle(movie), Status = RegisterStatus.Success, MovieId = receipt.MovieId
        }, cancellationToken);
    }

    private static string GetTitle(MovieImportDto movie) =>
        string.IsNullOrWhiteSpace(movie.OriginalTitle) ? movie.Title : movie.OriginalTitle;

    private static bool IsItemFailure(Exception exception) =>
        exception is not ImportAuthorizationException && !ImportRetryableException.IsTransient(exception);

    private async Task<Result<ImportResult>> ImportItemsAsync<T>(IEnumerable<T> items,
        Func<T, Task<ImportItemResultDto>> register, Func<T, ImportMovieReceipt, ImportItemResultDto> recover, CancellationToken ct)
    {
        try
        {
            if (_items is not null)
                await _items.StartAsync(items.Count(), ct);

            var results = new List<ImportItemResultDto>();
            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                var result = _items is null ? await register(item) :
                    await _items.RunAsync(results.Count, () => register(item), receipt => recover(item, receipt), ct);
                results.Add(result);
            }

            return Result.FromValue(new ImportResult(
                results.Count(item => item.Status == RegisterStatus.Success),
                results.Count(item => item.Status == RegisterStatus.Failure),
                results.Count(item => item.Status == RegisterStatus.Skipped), results));
        }
        catch (Exception ex) when (IsItemFailure(ex))
        {
            return Result.FromException<ImportResult>(ex);
        }
    }

    private string DescribeIdImportFailure(Exception exception, string id)
    {
        if (exception is TmdbTitleNotFoundException)
        {
            _logger.LogInformation("TMDB に作品 ID {Id} が見つかりませんでした。", id);
            return "TMDB に該当する作品が見つかりません。作品 ID と登録対象（映画／ドラマ）を確認してください。";
        }

        _logger.LogError("作品 ID {Id} の登録中にエラーが発生しました。ErrorType={ErrorType}", id, exception.GetType().Name);
        return RegistrationFailureMessage;
    }

    private async Task<Guid> CreateAndEnqueueTaskAsync(ImportTaskPayload payload, ImportTaskRequester requester, CancellationToken cancellationToken)
    {
        var payloadJson = JsonSerializer.SerializeToUtf8Bytes(payload, PayloadJsonOptions);
        if (payloadJson.Length > MaxPayloadBytes)
            throw new ImportPayloadTooLargeException();

        var task = await ImportTaskEnqueue.SaveAsync(_taskRepository, _dispatch, payloadJson, requester, cancellationToken);

        _logger.LogInformation("インポートタスク {TaskId} を作成しました。入力サイズ: {PayloadBytes} バイト", task.TaskId, payloadJson.Length);
        return task.TaskId;
    }

    private static ExternalContentType ParseExternalContentType(string? rawType)
    {
        if (string.Equals(rawType?.Trim(), "TV", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalContentType.Tv;
        }

        return ExternalContentType.Movie;
    }
}
