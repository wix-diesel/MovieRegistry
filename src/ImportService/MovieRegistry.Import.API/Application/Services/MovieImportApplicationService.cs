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
    private readonly IMovieImportQueue _queue;
    private readonly ILogger<MovieImportApplicationService> _logger;

    /// <summary>
    /// <see cref="MovieImportApplicationService"/> の新しいインスタンスを生成する。
    /// </summary>
    public MovieImportApplicationService(
        IMovieRegistrationOrchestrator orchestrator,
        IImportTaskRepository taskRepository,
        IMovieImportQueue queue,
        ILogger<MovieImportApplicationService> logger)
    {
        _orchestrator = orchestrator;
        _taskRepository = taskRepository;
        _queue = queue;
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
    public async Task<Result<ImportResult>> ImportFromPlainTextAsync(string text, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null)
    {
        try
        {
            // カンマまたは改行で分割して ID を抽出する
            var ids = text.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var successCount = 0;
            var failureCount = 0;
            var skipCount = 0;
            var results = new List<ImportItemResultDto>();

            for (var i = 0; i < ids.Length; i++)
            {
                var id = ids[i];
                var lineNumber = i + 1;

                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var registerResult = await _orchestrator.RegisterAsync(new ExternalMovieId(provider, id, contentType ?? ExternalContentType.Movie), cancellationToken, duplicateMode);
                    if (registerResult.IsSkipped)
                    {
                        skipCount++;
                        results.Add(new ImportItemResultDto { LineNumber = lineNumber, Title = registerResult.Title, Provider = provider, ProviderId = id, Status = RegisterStatus.Skipped });
                    }
                    else
                    {
                        successCount++;
                        results.Add(new ImportItemResultDto { LineNumber = lineNumber, Title = registerResult.Title, Provider = provider, ProviderId = id, Status = RegisterStatus.Success, MovieId = registerResult.MovieId });
                    }
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
                {
                    failureCount++;
                    results.Add(new ImportItemResultDto
                    {
                        LineNumber = lineNumber,
                        Provider = provider,
                        ProviderId = id,
                        Status = RegisterStatus.Failure,
                        ErrorMessage = DescribeIdImportFailure(ex, id),
                    });
                }
            }

            return Result.FromValue(new ImportResult(successCount, failureCount, skipCount, results));
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
        {
            _logger.LogError(ex, "平文テキストの処理中にエラーが発生しました。");
            return Result.FromException<ImportResult>(ex);
        }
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
    public async Task<Result<ImportResult>> ImportFromCsvTextAsync(string csvText, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null)
    {
        try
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

            var successCount = 0;
            var failureCount = 0;
            var skipCount = 0;
            var results = new List<ImportItemResultDto>();

            using var reader = new StringReader(csvText);
            using var csv = CsvReader.Create(reader, config);

            csv.ReadHeader();
            if (!csv.Headers.Contains(CsvColumnName, StringComparer.OrdinalIgnoreCase))
            {
                _logger.LogWarning("CSV に '{ColumnName}' 列が見つかりません。", CsvColumnName);
                return Result.FromValue(new ImportResult(0, 0, 0, results));
            }
            var hasTypeColumn = csv.Headers.Contains(CsvTypeColumnName, StringComparer.OrdinalIgnoreCase);

            while (csv.Read())
            {
                // ヘッダーや空行を含む入力上の行番号を記録する
                var lineNumber = (int)csv.LineNumber;
                var idField = csv.GetString(CsvColumnName);
                var id = idField?.Trim();
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }
                string? typeField = null;
                if (hasTypeColumn)
                {
                    var typeIndex = csv.GetFieldIndex(CsvTypeColumnName);
                    if (typeIndex < csv.FieldCount)
                    {
                        typeField = csv.GetString(typeIndex);
                    }
                }

                var rowContentType = contentType ?? (hasTypeColumn
                    ? ParseExternalContentType(typeField)
                    : ExternalContentType.Movie);

                try
                {
                    var registerResult = await _orchestrator.RegisterAsync(new ExternalMovieId(provider, id, rowContentType), cancellationToken, duplicateMode);
                    if (registerResult.IsSkipped)
                    {
                        skipCount++;
                        results.Add(new ImportItemResultDto { LineNumber = lineNumber, Title = registerResult.Title, Provider = provider, ProviderId = id, Status = RegisterStatus.Skipped });
                    }
                    else
                    {
                        successCount++;
                        results.Add(new ImportItemResultDto { LineNumber = lineNumber, Title = registerResult.Title, Provider = provider, ProviderId = id, Status = RegisterStatus.Success, MovieId = registerResult.MovieId });
                    }
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
                {
                    failureCount++;
                    results.Add(new ImportItemResultDto
                    {
                        LineNumber = lineNumber,
                        Provider = provider,
                        ProviderId = id,
                        Status = RegisterStatus.Failure,
                        ErrorMessage = DescribeIdImportFailure(ex, id),
                    });
                }
            }

            return Result.FromValue(new ImportResult(successCount, failureCount, skipCount, results));
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
        {
            _logger.LogError(ex, "CSV テキストの処理中にエラーが発生しました。");
            return Result.FromException<ImportResult>(ex);
        }
    }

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
    public async Task<Result<ImportResult>> ImportFromJsonAsync(IEnumerable<MovieImportDto> movies, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken)
    {
        try
        {
            var successCount = 0;
            var failureCount = 0;
            var skipCount = 0;
            var results = new List<ImportItemResultDto>();

            var masterResolver = new MovieImportMasterResolver();
            foreach (var movie in movies)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (movie is null)
                {
                    _logger.LogWarning("null の映画データが含まれていたためスキップします。");
                    failureCount++;
                    results.Add(new ImportItemResultDto { Status = RegisterStatus.Failure , ErrorMessage = "映画データが null です。" });
                    continue;
                }

                var title = string.IsNullOrWhiteSpace(movie.OriginalTitle) ? movie.Title : movie.OriginalTitle;
                try
                {
                    var registerResult = await _orchestrator.RegisterFromDtoAsync(movie, cancellationToken, duplicateMode, masterResolver);
                    if (registerResult.IsSkipped)
                    {
                        skipCount++;
                        results.Add(new ImportItemResultDto { Title = title, Status = RegisterStatus.Skipped });
                    }
                    else
                    {
                        successCount++;
                        results.Add(new ImportItemResultDto { Title = title, Status = RegisterStatus.Success, MovieId = registerResult.MovieId });
                    }
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
                {
                    _logger.LogError(ex, "作品 '{OriginalTitle}' の登録中にエラーが発生しました。", movie.OriginalTitle);
                    failureCount++;
                    // クライアントには内部情報を含まない安全なメッセージのみ返却する
                    results.Add(new ImportItemResultDto { Title = title, Status = RegisterStatus.Failure, ErrorMessage = RegistrationFailureMessage });
                }
            }

            return Result.FromValue(new ImportResult(successCount, failureCount, skipCount, results));
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
        {
            _logger.LogError(ex, "JSON データの処理中にエラーが発生しました。");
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

        _logger.LogError(exception, "作品 ID {Id} の登録中にエラーが発生しました。", id);
        return RegistrationFailureMessage;
    }

    private async Task<Guid> CreateAndEnqueueTaskAsync(ImportTaskPayload payload, ImportTaskRequester requester, CancellationToken cancellationToken)
    {
        var taskId = Guid.NewGuid();
        var payloadJson = JsonSerializer.SerializeToUtf8Bytes(payload, PayloadJsonOptions);
        if (payloadJson.Length > MaxPayloadBytes)
            throw new ImportPayloadTooLargeException();

        var now = DateTime.UtcNow;
        var task = new ImportTask
        {
            TaskId = taskId,
            Status = ImportTaskStatus.Ready,
            CreatedAt = now,
            UpdatedAt = now,
            ActorKind = requester.Kind,
            RequestedByAppUserId = requester.AppUserId,
            RequestedByClientId = requester.ClientId,
            RequestedClaimsVersion = requester.ClaimsVersion,
        };

        await _taskRepository.CreateAsync(task, payloadJson, cancellationToken);
        _queue.Enqueue(task.TaskId);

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
