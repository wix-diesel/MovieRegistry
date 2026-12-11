using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CsvHelper;
using Microsoft.Extensions.Logging;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;

namespace MovieRegister.Application;

/// <summary>
/// コンソール アプリのエントリーポイント。
/// </summary>
public sealed class MovieRegistrationApplication
{
	private const string CsvColumnName = "TMDB ID";
	private const string CsvTypeColumnName = "Type";
	
	private readonly IMovieRegistrationOrchestrator _orchestrator;
	private readonly ILogger<MovieRegistrationApplication> _logger;

	/// <summary>
	/// <see cref="MovieRegistrationApplication"/> の新しいインスタンスを生成する。
	/// </summary>
	public MovieRegistrationApplication(IMovieRegistrationOrchestrator orchestrator, ILogger<MovieRegistrationApplication> logger)
	{
		_orchestrator = orchestrator;
		_logger = logger;
	}

	/// <summary>
	/// アプリケーションを実行する。
	/// </summary>
	public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
	{
		var parseResult = TryParseArgs(args);
		if (!parseResult.IsValid)
		{
			PrintUsage();
			return 1;
		}

		if (parseResult.Mode == RegistrationMode.Csv)
		{
			// CSV ファイルからの一括登録
			return await RegisterFromCsvAsync(parseResult.CsvFilePath!, cancellationToken);
		}

		if (parseResult.Mode == RegistrationMode.Json)
		{
			// JSON ファイルからの一括登録
			return await RegisterFromJsonAsync(parseResult.JsonFilePath!, cancellationToken);
		}

		if (parseResult.Mode == RegistrationMode.JsonUpdate)
		{
			// JSON ファイルからの一括アップデート
			return await UpdateFromJsonAsync(parseResult.JsonFilePath!, cancellationToken);
		}

		// 単一の ID による登録
		try
		{
			await _orchestrator.RegisterAsync(parseResult.ExternalMovieId!, cancellationToken);
			_logger.LogInformation("映画登録が完了しました。");
			return 0;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "映画登録中にエラーが発生しました。");
			return 1;
		}
	}

	private static ParseResult TryParseArgs(string[] args)
	{
		var provider = ExternalProvider.Tmdb;
		string? externalId = null;
		string? csvFilePath = null;
		string? jsonFilePath = null;
		string? command = null;

		for (var i = 0; i < args.Length; i++)
		{
			var argument = args[i];
			if (!argument.StartsWith("--", StringComparison.Ordinal))
			{
				continue;
			}

			var key = argument[2..];
			var value = i + 1 < args.Length ? args[i + 1] : null;
			if (value is null || value.StartsWith("--", StringComparison.Ordinal))
			{
				continue;
			}

			switch (key)
			{
				case "provider":
					if (Enum.TryParse(value, true, out ExternalProvider parsed) && parsed != ExternalProvider.Unknown)
					{
						provider = parsed;
					}
					i++;
					break;
				case "id":
					externalId = value;
					i++;
					break;
				case "csv":
					csvFilePath = value;
					i++;
					break;
				case "json":
					jsonFilePath = value;
					i++;
					break;
				case "command":
					command = value.ToLowerInvariant();
					i++;
					break;
			}
		}

		// JSON アップデートモード（--command update --json <path>）
		if (string.Equals(command, "update", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(jsonFilePath))
		{
			return new ParseResult
			{
				IsValid = true,
				Mode = RegistrationMode.JsonUpdate,
				JsonFilePath = jsonFilePath
			};
		}

		// JSON ファイルが指定されている場合
		if (!string.IsNullOrWhiteSpace(jsonFilePath))
		{
			return new ParseResult
			{
				IsValid = true,
				Mode = RegistrationMode.Json,
				JsonFilePath = jsonFilePath
			};
		}

		// CSV ファイルが指定されている場合
		if (!string.IsNullOrWhiteSpace(csvFilePath))
		{
			return new ParseResult
			{
				IsValid = true,
				Mode = RegistrationMode.Csv,
				CsvFilePath = csvFilePath
			};
		}

		// 単一 ID が指定されている場合
		if (!string.IsNullOrWhiteSpace(externalId))
		{
			return new ParseResult
			{
				IsValid = true,
				Mode = RegistrationMode.Single,
				ExternalMovieId = new ExternalMovieId(provider, externalId)
			};
		}

		// どちらも指定されていない場合は無効
		return new ParseResult { IsValid = false };
	}

	/// <summary>
	/// コマンドライン引数のパース結果。
	/// </summary>
	private sealed record ParseResult
	{
		/// <summary>
		/// パースが成功したかどうか。
		/// </summary>
		public required bool IsValid { get; init; }

		/// <summary>
		/// 登録モード。
		/// </summary>
		public RegistrationMode Mode { get; init; }

		/// <summary>
		/// 外部映画 ID（単一登録の場合のみ使用）。
		/// </summary>
		public ExternalMovieId? ExternalMovieId { get; init; }

		/// <summary>
		/// CSV ファイルパス（CSV 一括登録の場合のみ使用）。
		/// </summary>
		public string? CsvFilePath { get; init; }

		/// <summary>
		/// JSON ファイルパス（JSON 一括登録の場合のみ使用）。
		/// </summary>
		public string? JsonFilePath { get; init; }
	}

	/// <summary>
	/// 登録モード。
	/// </summary>
	private enum RegistrationMode
	{
		/// <summary>
		/// 単一登録。
		/// </summary>
		Single,

		/// <summary>
		/// CSV 一括登録。
		/// </summary>
		Csv,

		/// <summary>
		/// JSON 一括登録。
		/// </summary>
		Json,

		/// <summary>
		/// JSON 一括アップデート。
		/// </summary>
		JsonUpdate
	}

	private void PrintUsage()
	{
		_logger.LogInformation("使用方法:");
		_logger.LogInformation("  単一登録: dotnet run --project MovieRegister -- --provider tmdb --id <TMDBの映画ID>");
		_logger.LogInformation("  CSV一括登録: dotnet run --project MovieRegister -- --csv <CSVファイルパス>");
		_logger.LogInformation("  JSON一括登録: dotnet run --project MovieRegister -- --json <JSONファイルパス>");
		_logger.LogInformation("  JSONアップデート: dotnet run --project MovieRegister -- --command update --json <JSONファイルパス>");
	}

	private static bool IsValidTmdbId(string tmdbId)
	{
		return int.TryParse(tmdbId, out var numericId) && numericId > 0;
	}

	private async Task<int> RegisterFromCsvAsync(string csvFilePath, CancellationToken cancellationToken)
	{
		if (!File.Exists(csvFilePath))
		{
			_logger.LogError("CSV ファイルが見つかりません: {FilePath}", csvFilePath);
			return 1;
		}

		_logger.LogInformation("CSV ファイルから登録を開始します: {FilePath}", csvFilePath);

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
		var externalMovieIds = new List<ExternalMovieId>();

		try
		{
			using var reader = new StreamReader(csvFilePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
			using var csv = CsvReader.Create(reader, config);

			csv.ReadHeader();
			if (!csv.Headers.Contains(CsvColumnName, StringComparer.OrdinalIgnoreCase))
			{
				_logger.LogError("CSV ファイルに '{ColumnName}' 列が見つかりません。", CsvColumnName);
				return 1;
			}
			var hasTypeColumn = csv.Headers.Contains(CsvTypeColumnName, StringComparer.OrdinalIgnoreCase);

			while (csv.Read())
			{
				var tmdbId = csv.GetString(CsvColumnName);
				if (!string.IsNullOrWhiteSpace(tmdbId))
				{
					tmdbId = tmdbId.Trim();
					// TMDB IDの妥当性検証
					if (!IsValidTmdbId(tmdbId))
					{
						_logger.LogWarning("無効な TMDB ID をスキップしました（正の整数である必要があります）: {TmdbId}", tmdbId);
						continue;
					}
					string? typeValue = null;
					if (hasTypeColumn)
					{
						var typeIndex = csv.GetFieldIndex(CsvTypeColumnName);
						if (typeIndex < csv.FieldCount)
						{
							typeValue = csv.GetString(typeIndex);
						}
					}

					var contentType = hasTypeColumn
						? ParseExternalContentType(typeValue)
						: ExternalContentType.Movie;
					externalMovieIds.Add(new ExternalMovieId(ExternalProvider.Tmdb, tmdbId, contentType));
				}
			}
		}
		catch (KeyNotFoundException ex)
		{
			_logger.LogError(ex, "CSV ファイルのヘッダーが不正です。'{ColumnName}' 列が見つかりません（大文字小文字は区別されません）。", CsvColumnName);
			return 1;
		}
		catch (IOException ex)
		{
			_logger.LogError(ex, "CSV ファイルの読み込み中に I/O エラーが発生しました。");
			return 1;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "CSV ファイルの読み込み中にエラーが発生しました。");
			return 1;
		}

		_logger.LogInformation("{Count} 件の TMDB ID を読み込みました。", externalMovieIds.Count);

		if (externalMovieIds.Count == 0)
		{
			_logger.LogWarning("CSV ファイルに有効な TMDB ID が含まれていません。一括登録は実行されませんでした。");
			return 1;
		}

		foreach (var externalMovieId in externalMovieIds)
		{
			if (cancellationToken.IsCancellationRequested)
			{
				_logger.LogInformation("キャンセルが要求されました。残りの TMDB ID の登録処理を中断します。");
				break;
			}
			if (cancellationToken.IsCancellationRequested)
			{
				_logger.LogInformation("キャンセルが要求されました。残りの TMDB ID の登録処理を中断します。");
				break;
			}

			try
			{
				_logger.LogInformation("TMDB ID {TmdbId} を登録しています...", externalMovieId.ExternalId);
				await _orchestrator.RegisterAsync(externalMovieId, cancellationToken);
				successCount++;
				_logger.LogInformation("TMDB ID {TmdbId} の登録が完了しました。", externalMovieId.ExternalId);
			}
			catch (Exception ex)
			{
				failureCount++;
				_logger.LogError(ex, "TMDB ID {TmdbId} の登録中にエラーが発生しました。", externalMovieId.ExternalId);
			}
		}

		_logger.LogInformation("一括登録が完了しました。成功: {SuccessCount} 件、失敗: {FailureCount} 件", successCount, failureCount);
		return failureCount > 0 ? 1 : 0;
	}

	private async Task<int> RegisterFromJsonAsync(string jsonFilePath, CancellationToken cancellationToken)
	{
		if (!File.Exists(jsonFilePath))
		{
			_logger.LogError("JSON ファイルが見つかりません: {FilePath}", jsonFilePath);
			return 1;
		}

		_logger.LogInformation("JSON ファイルから登録を開始します: {FilePath}", jsonFilePath);

		List<MovieImportDto> movies;
		try
		{
			var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
			jsonOptions.Converters.Add(new JsonStringEnumConverter());
			await using var stream = File.OpenRead(jsonFilePath);
			movies = await JsonSerializer.DeserializeAsync<List<MovieImportDto>>(stream, jsonOptions, cancellationToken)
			         ?? [];
		}
		catch (JsonException ex)
		{
			_logger.LogError(ex, "JSON ファイルのパース中にエラーが発生しました。");
			return 1;
		}
		catch (IOException ex)
		{
			_logger.LogError(ex, "JSON ファイルの読み込み中に I/O エラーが発生しました。");
			return 1;
		}

		if (movies.Count == 0)
		{
			_logger.LogWarning("JSON ファイルに映画データが含まれていません。一括登録は実行されませんでした。");
			return 1;
		}

		_logger.LogInformation("{Count} 件の映画データを読み込みました。", movies.Count);

		var successCount = 0;
		var failureCount = 0;

		var masterResolver = new MovieImportMasterResolver();
		foreach (var movie in movies)
		{
			if (cancellationToken.IsCancellationRequested)
			{
				_logger.LogInformation("キャンセルが要求されました。残りの映画の登録処理を中断します。");
				break;
			}

			try
			{
				_logger.LogInformation("'{Title}' を登録しています...", movie.OriginalTitle);
				await _orchestrator.RegisterFromDtoAsync(movie, cancellationToken, masterResolver: masterResolver);
				successCount++;
				_logger.LogInformation("'{Title}' の登録が完了しました。", movie.OriginalTitle);
			}
			catch (Exception ex)
			{
				failureCount++;
				_logger.LogError(ex, "'{Title}' の登録中にエラーが発生しました。", movie.OriginalTitle);
			}
		}

		_logger.LogInformation("JSON 一括登録が完了しました。成功: {SuccessCount} 件、失敗: {FailureCount} 件", successCount, failureCount);
		return failureCount > 0 ? 1 : 0;
	}

	private static ExternalContentType ParseExternalContentType(string? rawType)
	{
		if (string.Equals(rawType?.Trim(), "TV", StringComparison.OrdinalIgnoreCase))
		{
			return ExternalContentType.Tv;
		}

		return ExternalContentType.Movie;
	}

	private async Task<int> UpdateFromJsonAsync(string jsonFilePath, CancellationToken cancellationToken)
	{
		if (!File.Exists(jsonFilePath))
		{
			_logger.LogError("JSON ファイルが見つかりません: {FilePath}", jsonFilePath);
			return 1;
		}

		_logger.LogInformation("JSON ファイルからアップデートを開始します: {FilePath}", jsonFilePath);

		List<MovieImportDto> movies;
		try
		{
			var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
			jsonOptions.Converters.Add(new JsonStringEnumConverter());
			await using var stream = File.OpenRead(jsonFilePath);
			movies = await JsonSerializer.DeserializeAsync<List<MovieImportDto>>(stream, jsonOptions, cancellationToken)
			         ?? [];
		}
		catch (JsonException ex)
		{
			_logger.LogError(ex, "JSON ファイルのパース中にエラーが発生しました。");
			return 1;
		}
		catch (IOException ex)
		{
			_logger.LogError(ex, "JSON ファイルの読み込み中に I/O エラーが発生しました。");
			return 1;
		}

		if (movies.Count == 0)
		{
			_logger.LogWarning("JSON ファイルに映画データが含まれていません。アップデートは実行されませんでした。");
			return 1;
		}

		_logger.LogInformation("{Count} 件の映画データを読み込みました。", movies.Count);

		var successCount = 0;
		var failureCount = 0;

		var masterResolver = new MovieImportMasterResolver();
		foreach (var movie in movies)
		{
			if (cancellationToken.IsCancellationRequested)
			{
				_logger.LogInformation("キャンセルが要求されました。残りの映画のアップデート処理を中断します。");
				break;
			}

			try
			{
				_logger.LogInformation("'{Title}' をアップデートしています...", movie.OriginalTitle);
				await _orchestrator.UpdateFromDtoAsync(movie, cancellationToken, masterResolver);
				successCount++;
				_logger.LogInformation("'{Title}' のアップデートが完了しました。", movie.OriginalTitle);
			}
			catch (Exception ex)
			{
				failureCount++;
				_logger.LogError(ex, "'{Title}' のアップデート中にエラーが発生しました。", movie.OriginalTitle);
			}
		}

		_logger.LogInformation("JSON 一括アップデートが完了しました。成功: {SuccessCount} 件、失敗: {FailureCount} 件", successCount, failureCount);
		return failureCount > 0 ? 1 : 0;
	}
}
