using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using MovieSearcher.Application;
using MovieSearcher.Strategies;

namespace MovieSearcher.Tests.Application;

public class MovieSearcherApplicationTests
{
	private readonly Mock<IMovieSearchStrategy> _mockStrategy;
	private readonly Mock<IMovieOutputStrategy> _mockOutputStrategy;
	private readonly Mock<ILogger<MovieSearcherApplication>> _mockLogger;
	private readonly MovieSearcherApplication _app;

	public MovieSearcherApplicationTests()
	{
		_mockStrategy = new Mock<IMovieSearchStrategy>();
		_mockStrategy.Setup(s => s.ExternalIdColumnName).Returns("TMDB ID");
		_mockOutputStrategy = new Mock<IMovieOutputStrategy>();
		_mockLogger = new Mock<ILogger<MovieSearcherApplication>>();
		_app = new MovieSearcherApplication(_mockStrategy.Object, _mockOutputStrategy.Object, _mockLogger.Object);
	}

	[Fact]
	public async Task RunAsync_WithoutTitle_Returns1()
	{
		// Act
		var result = await _app.RunAsync(["--provider", "tmdb"], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
		_mockOutputStrategy.Verify(o => o.WriteResult(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WithTitle_CallsSearchStrategyAndOutputStrategy()
	{
		// Arrange
		_mockStrategy
			.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
			.ReturnsAsync("550");

		// Act
		var result = await _app.RunAsync(["--provider", "tmdb", "--title", "ファイト・クラブ"], CancellationToken.None);

		// Assert
		result.Should().Be(0);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()), Times.Once);
		_mockOutputStrategy.Verify(o => o.WriteResult("ファイト・クラブ", "550", "TMDB ID"), Times.Once);
	}

	[Fact]
	public async Task RunAsync_WhenStrategyThrows_Returns1()
	{
		// Arrange
		_mockStrategy
			.Setup(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ThrowsAsync(new HttpRequestException("接続エラー"));

		// Act
		var result = await _app.RunAsync(["--title", "テスト映画"], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockOutputStrategy.Verify(o => o.WriteResult(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WhenTitleNotFound_Returns0AndCallsOutputWithEmptyId()
	{
		// Arrange
		_mockStrategy
			.Setup(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync((string?)null);

		// Act
		var result = await _app.RunAsync(["--title", "存在しない映画"], CancellationToken.None);

		// Assert
		result.Should().Be(0);
		_mockOutputStrategy.Verify(o => o.WriteResult("存在しない映画", null, "TMDB ID"), Times.Once);
	}

	[Fact]
	public async Task RunAsync_WithInputFile_ProcessesAllTitles()
	{
		// Arrange
		var filePath = Path.GetTempFileName();
		try
		{
			await File.WriteAllLinesAsync(filePath, ["ファイト・クラブ", "スパイダーマン"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("550");
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("スパイダーマン", It.IsAny<CancellationToken>()))
				.ReturnsAsync("557");

			// Act
			var result = await _app.RunAsync(["--input-file", filePath], CancellationToken.None);

			// Assert
			result.Should().Be(0);
			_mockStrategy.Verify(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()), Times.Once);
			_mockStrategy.Verify(s => s.SearchUniqueIdAsync("スパイダーマン", It.IsAny<CancellationToken>()), Times.Once);
			_mockOutputStrategy.Verify(o => o.WriteResult("ファイト・クラブ", "550", "TMDB ID"), Times.Once);
			_mockOutputStrategy.Verify(o => o.WriteResult("スパイダーマン", "557", "TMDB ID"), Times.Once);
		}
		finally
		{
			File.Delete(filePath);
		}
	}

	[Fact]
	public async Task RunAsync_WithInputFileContainingEmptyLines_SkipsEmptyLines()
	{
		// Arrange
		var filePath = Path.GetTempFileName();
		try
		{
			await File.WriteAllLinesAsync(filePath, ["ファイト・クラブ", "", "  ", "スパイダーマン"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
				.ReturnsAsync("550");

			// Act
			var result = await _app.RunAsync(["--input-file", filePath], CancellationToken.None);

			// Assert
			result.Should().Be(0);
			_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
		}
		finally
		{
			File.Delete(filePath);
		}
	}

	[Fact]
	public async Task RunAsync_WithNonExistentInputFile_Returns1()
	{
		// Act
		var nonExistentPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".txt");
		var result = await _app.RunAsync(["--input-file", nonExistentPath], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WithEmptyInputFile_Returns1()
	{
		// Arrange
		var filePath = Path.GetTempFileName();
		try
		{
			await File.WriteAllTextAsync(filePath, string.Empty);

			// Act
			var result = await _app.RunAsync(["--input-file", filePath], CancellationToken.None);

			// Assert
			result.Should().Be(1);
			_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
		}
		finally
		{
			File.Delete(filePath);
		}
	}

	[Fact]
	public async Task RunAsync_WithInputFile_WhenOneSearchThrows_ContinuesAndReturns1()
	{
		// Arrange
		var filePath = Path.GetTempFileName();
		try
		{
			await File.WriteAllLinesAsync(filePath, ["ファイト・クラブ", "スパイダーマン"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ThrowsAsync(new HttpRequestException("接続エラー"));
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("スパイダーマン", It.IsAny<CancellationToken>()))
				.ReturnsAsync("557");

			// Act
			var result = await _app.RunAsync(["--input-file", filePath], CancellationToken.None);

			// Assert
			result.Should().Be(1);
			_mockOutputStrategy.Verify(o => o.WriteResult("ファイト・クラブ", It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
			_mockOutputStrategy.Verify(o => o.WriteResult("スパイダーマン", "557", "TMDB ID"), Times.Once);
		}
		finally
		{
			File.Delete(filePath);
		}
	}

	[Fact]
	public async Task RunAsync_WithBothTitleAndInputFile_Returns1()
	{
		// Act
		var result = await _app.RunAsync(["--title", "ファイト・クラブ", "--input-file", "/some/path.txt"], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WithOutputPath_WritesCsvToFile()
	{
		// Arrange
		var outputPath = Path.GetTempFileName();
		try
		{
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("550");

			// Act
			var result = await _app.RunAsync(["--provider", "tmdb", "--title", "ファイト・クラブ", "--output", outputPath], CancellationToken.None);

			// Assert
			result.Should().Be(0);
			var content = await File.ReadAllTextAsync(outputPath, System.Text.Encoding.UTF8);
			content.Should().Be("タイトル,TMDB ID\r\nファイト・クラブ,550\r\n");
			// UTF-8 BOM (EF BB BF) がファイル先頭に出力されていないことを明示的に検証する
			var bytes = await File.ReadAllBytesAsync(outputPath);
			bytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF })
				.Should().BeFalse("`--output` の仕様として UTF-8 BOM なしを保証するため");
			// --output 指定時は DI で注入した _mockOutputStrategy は使用しない
			_mockOutputStrategy.Verify(o => o.WriteResult(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
		}
		finally
		{
			File.Delete(outputPath);
		}
	}

	[Fact]
	public async Task RunAsync_WithOutputPathAndInputFile_WritesCsvToFile()
	{
		// Arrange
		var inputPath = Path.GetTempFileName();
		var outputPath = Path.GetTempFileName();
		try
		{
			await File.WriteAllLinesAsync(inputPath, ["ファイト・クラブ", "スパイダーマン"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("550");
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("スパイダーマン", It.IsAny<CancellationToken>()))
				.ReturnsAsync("557");

			// Act
			var result = await _app.RunAsync(["--input-file", inputPath, "--output", outputPath], CancellationToken.None);

			// Assert
			result.Should().Be(0);
			var content = await File.ReadAllTextAsync(outputPath, System.Text.Encoding.UTF8);
			content.Should().Be("タイトル,TMDB ID\r\nファイト・クラブ,550\r\nスパイダーマン,557\r\n");
		}
		finally
		{
			File.Delete(inputPath);
			File.Delete(outputPath);
		}
	}

	[Fact]
	public async Task RunAsync_WithInvalidOutputPath_Returns1()
	{
		// Arrange
		var invalidOutputPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "output.csv");
		_mockStrategy
			.Setup(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync("550");

		// Act
		var result = await _app.RunAsync(["--title", "ファイト・クラブ", "--output", invalidOutputPath], CancellationToken.None);

		// Assert
		result.Should().Be(1);
	}

	[Fact]
	public async Task RunAsync_WithOutputOptionMissingValue_Returns1()
	{
		// Act: --output の直後に値がない場合（--output が末尾、または次が別オプション）
		var resultNoValue = await _app.RunAsync(["--title", "ファイト・クラブ", "--output"], CancellationToken.None);
		var resultFollowedByOption = await _app.RunAsync(["--output", "--title", "ファイト・クラブ"], CancellationToken.None);

		// Assert
		resultNoValue.Should().Be(1);
		resultFollowedByOption.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WithInputDirAndOutputDir_ProcessesAllTextFilesAndWritesCsvToOutputDir()
	{
		// Arrange
		var inputDir = Directory.CreateTempSubdirectory();
		var outputDir = Directory.CreateTempSubdirectory();
		try
		{
			await File.WriteAllLinesAsync(Path.Combine(inputDir.FullName, "movies.txt"), ["ファイト・クラブ", "スパイダーマン"], System.Text.Encoding.UTF8);
			await File.WriteAllLinesAsync(Path.Combine(inputDir.FullName, "anime.txt"), ["となりのトトロ"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("550");
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("スパイダーマン", It.IsAny<CancellationToken>()))
				.ReturnsAsync("557");
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("となりのトトロ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("8392");

			// Act
			var result = await _app.RunAsync(["--provider", "tmdb", "--input-dir", inputDir.FullName, "--output-dir", outputDir.FullName], CancellationToken.None);

			// Assert
			result.Should().Be(0);
			var moviesContent = await File.ReadAllTextAsync(Path.Combine(outputDir.FullName, "movies.csv"), System.Text.Encoding.UTF8);
			moviesContent.Should().Be("タイトル,TMDB ID\r\nファイト・クラブ,550\r\nスパイダーマン,557\r\n");
			var animeContent = await File.ReadAllTextAsync(Path.Combine(outputDir.FullName, "anime.csv"), System.Text.Encoding.UTF8);
			animeContent.Should().Be("タイトル,TMDB ID\r\nとなりのトトロ,8392\r\n");
			// --input-dir 指定時は DI で注入した _mockOutputStrategy は使用しない
			_mockOutputStrategy.Verify(o => o.WriteResult(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
		}
		finally
		{
			inputDir.Delete(recursive: true);
			outputDir.Delete(recursive: true);
		}
	}

	[Fact]
	public async Task RunAsync_WithInputDirAndOutputDir_OutputFileNameMatchesInputFileName()
	{
		// Arrange: 入力ファイル名と出力ファイル名（拡張子なし部分）が同じであることを確認する
		var inputDir = Directory.CreateTempSubdirectory();
		var outputDir = Directory.CreateTempSubdirectory();
		try
		{
			await File.WriteAllLinesAsync(Path.Combine(inputDir.FullName, "my_titles.txt"), ["ファイト・クラブ"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("550");

			// Act
			var result = await _app.RunAsync(["--input-dir", inputDir.FullName, "--output-dir", outputDir.FullName], CancellationToken.None);

			// Assert
			result.Should().Be(0);
			File.Exists(Path.Combine(outputDir.FullName, "my_titles.csv")).Should().BeTrue("出力ファイル名は入力ファイルと同じ名前 (my_titles.csv) であること");
		}
		finally
		{
			inputDir.Delete(recursive: true);
			outputDir.Delete(recursive: true);
		}
	}

	[Fact]
	public async Task RunAsync_WithInputDirContainingNoTextFiles_Returns0()
	{
		// Arrange
		var inputDir = Directory.CreateTempSubdirectory();
		var outputDir = Directory.CreateTempSubdirectory();
		try
		{
			// .txt 以外のファイルは無視されること
			await File.WriteAllTextAsync(Path.Combine(inputDir.FullName, "readme.md"), "# Test");

			// Act
			var result = await _app.RunAsync(["--input-dir", inputDir.FullName, "--output-dir", outputDir.FullName], CancellationToken.None);

			// Assert
			result.Should().Be(0);
			_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
		}
		finally
		{
			inputDir.Delete(recursive: true);
			outputDir.Delete(recursive: true);
		}
	}

	[Fact]
	public async Task RunAsync_WithNonExistentInputDir_Returns1()
	{
		// Arrange
		var nonExistentDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
		var outputDir = Directory.CreateTempSubdirectory();
		try
		{
			// Act
			var result = await _app.RunAsync(["--input-dir", nonExistentDir, "--output-dir", outputDir.FullName], CancellationToken.None);

			// Assert
			result.Should().Be(1);
			_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
		}
		finally
		{
			outputDir.Delete(recursive: true);
		}
	}

	[Fact]
	public async Task RunAsync_WithNonExistentOutputDir_CreatesDirectoryAndProcessesFiles()
	{
		// Arrange: 存在しない出力フォルダを指定しても自動作成されること
		var inputDir = Directory.CreateTempSubdirectory();
		// CreateTempSubdirectory は実際にディレクトリを作成してしまうため、
		// 意図的にパスのみ生成して存在しない状態を再現する
		var nonExistentOutputDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
		try
		{
			await File.WriteAllLinesAsync(Path.Combine(inputDir.FullName, "movies.txt"), ["ファイト・クラブ"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("550");

			// Act
			var result = await _app.RunAsync(["--input-dir", inputDir.FullName, "--output-dir", nonExistentOutputDir], CancellationToken.None);

			// Assert: 出力フォルダが自動作成されファイルが書き込まれること
			result.Should().Be(0);
			Directory.Exists(nonExistentOutputDir).Should().BeTrue("出力フォルダが自動作成されること");
			var content = await File.ReadAllTextAsync(Path.Combine(nonExistentOutputDir, "movies.csv"), System.Text.Encoding.UTF8);
			content.Should().Be("タイトル,TMDB ID\r\nファイト・クラブ,550\r\n");
		}
		finally
		{
			inputDir.Delete(recursive: true);
			if (Directory.Exists(nonExistentOutputDir))
				Directory.Delete(nonExistentOutputDir, recursive: true);
		}
	}

	[Fact]
	public async Task RunAsync_WithInputDirButNoOutputDir_Returns1()
	{
		// Arrange
		var inputDir = Directory.CreateTempSubdirectory();
		try
		{
			// Act: --output-dir が指定されていない場合は無効
			var result = await _app.RunAsync(["--input-dir", inputDir.FullName], CancellationToken.None);

			// Assert
			result.Should().Be(1);
			_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
		}
		finally
		{
			inputDir.Delete(recursive: true);
		}
	}

	[Fact]
	public async Task RunAsync_WithInputDirAndTitle_Returns1()
	{
		// Act: --input-dir と --title の同時指定は無効
		var result = await _app.RunAsync(["--input-dir", "/some/dir", "--output-dir", "/some/out", "--title", "ファイト・クラブ"], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WithInputDirAndInputFile_Returns1()
	{
		// Act: --input-dir と --input-file の同時指定は無効
		var result = await _app.RunAsync(["--input-dir", "/some/dir", "--output-dir", "/some/out", "--input-file", "/some/file.txt"], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WithInputDirAndOutput_Returns1()
	{
		// Act: --input-dir と --output の同時指定は無効
		var result = await _app.RunAsync(["--input-dir", "/some/dir", "--output-dir", "/some/out", "--output", "/some/out.csv"], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WithInputDirAndOutputDir_WhenOneFileHasSearchError_ContinuesAndReturns1()
	{
		// Arrange
		var inputDir = Directory.CreateTempSubdirectory();
		var outputDir = Directory.CreateTempSubdirectory();
		try
		{
			await File.WriteAllLinesAsync(Path.Combine(inputDir.FullName, "movies.txt"), ["ファイト・クラブ"], System.Text.Encoding.UTF8);
			await File.WriteAllLinesAsync(Path.Combine(inputDir.FullName, "anime.txt"), ["となりのトトロ"], System.Text.Encoding.UTF8);
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
				.ThrowsAsync(new HttpRequestException("接続エラー"));
			_mockStrategy
				.Setup(s => s.SearchUniqueIdAsync("となりのトトロ", It.IsAny<CancellationToken>()))
				.ReturnsAsync("8392");

			// Act
			var result = await _app.RunAsync(["--input-dir", inputDir.FullName, "--output-dir", outputDir.FullName], CancellationToken.None);

			// Assert: エラーがあっても残りのファイルは処理され、終了コードは1
			result.Should().Be(1);
			var animeContent = await File.ReadAllTextAsync(Path.Combine(outputDir.FullName, "anime.csv"), System.Text.Encoding.UTF8);
			animeContent.Should().Be("タイトル,TMDB ID\r\nとなりのトトロ,8392\r\n");
		}
		finally
		{
			inputDir.Delete(recursive: true);
			outputDir.Delete(recursive: true);
		}
	}

	[Fact]
	public async Task RunAsync_WithOutputDirOptionMissingValue_Returns1()
	{
		// Act: --output-dir の直後に値がない場合
		var result = await _app.RunAsync(["--input-dir", "/some/dir", "--output-dir"], CancellationToken.None);

		// Assert
		result.Should().Be(1);
		_mockStrategy.Verify(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
	}

	[Fact]
	public async Task RunAsync_WhenCancelled_ThrowsOperationCanceledException()
	{
		// Arrange
		using var cts = new CancellationTokenSource();
		_mockStrategy
			.Setup(s => s.SearchUniqueIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ThrowsAsync(new OperationCanceledException());

		// Act
		var act = async () => await _app.RunAsync(["--title", "テスト映画"], cts.Token);

		// Assert
		await act.Should().ThrowAsync<OperationCanceledException>();
		_mockOutputStrategy.Verify(o => o.WriteResult(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>()), Times.Never);
	}
}
