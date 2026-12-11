using System.Text;
using Microsoft.Extensions.Logging;
using MovieSearcher.Strategies;

namespace MovieSearcher.Application;

/// <summary>
/// コンソール アプリのエントリーポイント。
/// </summary>
public sealed class MovieSearcherApplication
{
	private readonly IMovieSearchStrategy _searchStrategy;
	private readonly IMovieOutputStrategy _outputStrategy;
	private readonly ILogger<MovieSearcherApplication> _logger;

	/// <summary>
	/// <see cref="MovieSearcherApplication"/> の新しいインスタンスを生成する。
	/// </summary>
	public MovieSearcherApplication(IMovieSearchStrategy searchStrategy, IMovieOutputStrategy outputStrategy, ILogger<MovieSearcherApplication> logger)
	{
		_searchStrategy = searchStrategy;
		_outputStrategy = outputStrategy;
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

		// フォルダ指定モード（--input-dir と --output-dir が指定された場合）
		if (parseResult.InputDirectoryPath is not null)
		{
			return await RunForDirectoryAsync(parseResult.InputDirectoryPath, parseResult.OutputDirectoryPath!, cancellationToken);
		}

		// タイトルのリストを取得（--title または --input-file から）
		IReadOnlyList<string> titles;
		if (parseResult.InputFilePath is not null)
		{
			try
			{
				titles = await ReadTitlesFromFileAsync(parseResult.InputFilePath, cancellationToken);
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "ファイル「{FilePath}」の読み込み中にエラーが発生しました。", parseResult.InputFilePath);
				return 1;
			}

			if (titles.Count == 0)
			{
				_logger.LogInformation("ファイル「{FilePath}」に有効なタイトルが見つかりませんでした。", parseResult.InputFilePath);
				return 1;
			}
		}
		else
		{
			titles = [parseResult.Title!];
		}

		var (results, exitCode) = await SearchTitlesAsync(titles, cancellationToken);

		// 全検索完了後にまとめて出力する
		if (parseResult.OutputFilePath is not null)
		{
			var writeExitCode = WriteResultsToCsvFile(results, parseResult.OutputFilePath);
			if (writeExitCode != 0) exitCode = 1;
		}
		else
		{
			foreach (var (title, externalId) in results)
			{
				_outputStrategy.WriteResult(title, externalId, _searchStrategy.ExternalIdColumnName);
			}
		}

		return exitCode;
	}

	/// <summary>
	/// フォルダ内の全テキストファイルを処理する。
	/// </summary>
	private async Task<int> RunForDirectoryAsync(string inputDirectory, string outputDirectory, CancellationToken cancellationToken)
	{
		string[] textFiles;
		try
		{
			textFiles = Directory.GetFiles(inputDirectory, "*.txt", SearchOption.TopDirectoryOnly);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "フォルダ「{DirPath}」の読み込み中にエラーが発生しました。", inputDirectory);
			return 1;
		}

		if (textFiles.Length == 0)
		{
			_logger.LogInformation("フォルダ「{DirPath}」にテキストファイルが見つかりませんでした。", inputDirectory);
			return 0;
		}

		try
		{
			Directory.CreateDirectory(outputDirectory);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "出力フォルダ「{DirPath}」の作成中にエラーが発生しました。", outputDirectory);
			return 1;
		}

		var overallExitCode = 0;

		foreach (var textFile in textFiles)
		{
			var outputFileName = Path.ChangeExtension(Path.GetFileName(textFile), ".csv");
			var outputFilePath = Path.Combine(outputDirectory, outputFileName);

			var exitCode = await ProcessFileToOutputAsync(textFile, outputFilePath, cancellationToken);
			if (exitCode != 0)
			{
				overallExitCode = 1;
			}
		}

		return overallExitCode;
	}

	/// <summary>
	/// 1つのテキストファイルを読み込み、検索結果を指定の出力ファイルパスへ CSV として書き出す。
	/// </summary>
	private async Task<int> ProcessFileToOutputAsync(string inputFilePath, string outputFilePath, CancellationToken cancellationToken)
	{
		IReadOnlyList<string> titles;
		try
		{
			titles = await ReadTitlesFromFileAsync(inputFilePath, cancellationToken);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "ファイル「{FilePath}」の読み込み中にエラーが発生しました。", inputFilePath);
			return 1;
		}

		if (titles.Count == 0)
		{
			_logger.LogInformation("ファイル「{FilePath}」に有効なタイトルが見つかりませんでした。", inputFilePath);
			return 1;
		}

		var (results, exitCode) = await SearchTitlesAsync(titles, cancellationToken);

		var writeExitCode = WriteResultsToCsvFile(results, outputFilePath);
		if (writeExitCode != 0) exitCode = 1;

		return exitCode;
	}

	/// <summary>
	/// タイトルリストを一括検索し、結果と終了コードを返す。
	/// </summary>
	private async Task<(IReadOnlyList<(string Title, string? ExternalId)> Results, int ExitCode)> SearchTitlesAsync(IReadOnlyList<string> titles, CancellationToken cancellationToken)
	{
		var exitCode = 0;
		var results = new List<(string Title, string? ExternalId)>();

		foreach (var title in titles)
		{
			try
			{
				var externalId = await _searchStrategy.SearchUniqueIdAsync(title, cancellationToken);
				if (externalId is null)
				{
					_logger.LogInformation("映画「{Title}」の ID を一意に特定できませんでした。", title);
				}
				else
				{
					_logger.LogInformation("映画「{Title}」の {ColumnName}: {Id}", title, _searchStrategy.ExternalIdColumnName, externalId);
				}

				results.Add((title, externalId));
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "映画「{Title}」の検索中にエラーが発生しました。", title);
				// エラーが1件でも発生した場合は終了コード1を返す
				exitCode = 1;
			}
		}

		return (results, exitCode);
	}

	/// <summary>
	/// 検索結果を指定のファイルパスへ CSV として書き出す。
	/// </summary>
	private int WriteResultsToCsvFile(IReadOnlyList<(string Title, string? ExternalId)> results, string outputFilePath)
	{
		try
		{
			using var fileWriter = new StreamWriter(outputFilePath, append: false, encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			using var csvFileOutputStrategy = new CsvConsoleOutputStrategy(fileWriter);
			foreach (var (title, externalId) in results)
			{
				csvFileOutputStrategy.WriteResult(title, externalId, _searchStrategy.ExternalIdColumnName);
			}

			return 0;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "出力ファイル「{FilePath}」への書き込み中にエラーが発生しました。", outputFilePath);
			return 1;
		}
	}

	private static async Task<IReadOnlyList<string>> ReadTitlesFromFileAsync(string filePath, CancellationToken cancellationToken)
	{
		var lines = await File.ReadAllLinesAsync(filePath, Encoding.UTF8, cancellationToken);
		// 各行の前後の空白文字をトリムした上で、トリム後に空になる行を除外して返却する
		return lines
			.Select(line => line.Trim())
			.Where(line => !string.IsNullOrWhiteSpace(line))
			.ToList();
	}

	private static ParseResult TryParseArgs(string[] args)
	{
		string? title = null;
		string? inputFilePath = null;
		string? outputFilePath = null;
		string? inputDirectoryPath = null;
		string? outputDirectoryPath = null;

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
				// --output / --output-dir / --input-dir は値が必須。値がない場合は無効な引数として扱う
				if (key == "output" || key == "output-dir" || key == "input-dir") return new ParseResult { IsValid = false };
				continue;
			}

			switch (key)
			{
				case "title":
					title = value;
					i++;
					break;
				case "input-file":
					inputFilePath = value;
					i++;
					break;
				case "output":
					outputFilePath = value;
					i++;
					break;
				case "input-dir":
					inputDirectoryPath = value;
					i++;
					break;
				case "output-dir":
					outputDirectoryPath = value;
					i++;
					break;
				// --provider は将来の拡張のために受け付けるが、現在は tmdb のみ対応
				case "provider":
					i++;
					break;
			}
		}

		// --input-dir が指定された場合
		if (!string.IsNullOrWhiteSpace(inputDirectoryPath))
		{
			// --title / --input-file / --output との組み合わせは不可
			if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(inputFilePath) || !string.IsNullOrWhiteSpace(outputFilePath))
			{
				return new ParseResult { IsValid = false };
			}

			// --output-dir が必須
			if (string.IsNullOrWhiteSpace(outputDirectoryPath))
			{
				return new ParseResult { IsValid = false };
			}

			return new ParseResult { IsValid = true, InputDirectoryPath = inputDirectoryPath, OutputDirectoryPath = outputDirectoryPath };
		}

		// --title と --input-file の同時指定はエラーとする
		if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(inputFilePath))
		{
			return new ParseResult { IsValid = false };
		}

		if (!string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(inputFilePath))
		{
			return new ParseResult { IsValid = true, Title = title, InputFilePath = inputFilePath, OutputFilePath = outputFilePath };
		}

		return new ParseResult { IsValid = false };
	}

	private void PrintUsage()
	{
		_logger.LogInformation("使用方法:");
		_logger.LogInformation("  dotnet run --project tools/MovieSearcher -- --provider tmdb --title <映画タイトル> [--output <出力ファイルパス>]");
		_logger.LogInformation("  dotnet run --project tools/MovieSearcher -- --provider tmdb --input-file <ファイルパス> [--output <出力ファイルパス>]");
		_logger.LogInformation("  dotnet run --project tools/MovieSearcher -- --provider tmdb --input-dir <入力フォルダパス> --output-dir <出力フォルダパス>");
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
		/// 検索する映画タイトル。
		/// </summary>
		public string? Title { get; init; }

		/// <summary>
		/// 映画タイトルを1行ずつ記載したテキストファイルのパス。
		/// </summary>
		public string? InputFilePath { get; init; }

		/// <summary>
		/// CSV出力先ファイルパス。null の場合は標準出力に出力する。
		/// </summary>
		public string? OutputFilePath { get; init; }

		/// <summary>
		/// 入力テキストファイルが格納されたフォルダのパス。
		/// </summary>
		public string? InputDirectoryPath { get; init; }

		/// <summary>
		/// CSV出力先フォルダのパス。
		/// </summary>
		public string? OutputDirectoryPath { get; init; }
	}
}
