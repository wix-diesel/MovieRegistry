using System.Globalization;
using System.Text;
using FluentAssertions;
using MovieSearcher.Strategies;

namespace MovieSearcher.Tests.Strategies;

public class CsvConsoleOutputStrategyTests
{
	[Fact]
	public void WriteResult_WithValidId_WritesHeaderAndData()
	{
		// Arrange
		using var writer = new StringWriter(new StringBuilder(), CultureInfo.InvariantCulture);
		var strategy = new CsvConsoleOutputStrategy(writer);

		// Act
		strategy.WriteResult("ファイト・クラブ", "550", "TMDB ID");

		// Assert
		writer.ToString().Should().Be("タイトル,TMDB ID\r\nファイト・クラブ,550\r\n");
	}

	[Fact]
	public void WriteResult_WithNullId_WritesEmptyIdField()
	{
		// Arrange
		using var writer = new StringWriter(new StringBuilder(), CultureInfo.InvariantCulture);
		var strategy = new CsvConsoleOutputStrategy(writer);

		// Act
		strategy.WriteResult("存在しない映画", null, "TMDB ID");

		// Assert
		writer.ToString().Should().Be("タイトル,TMDB ID\r\n存在しない映画,\r\n");
	}

	[Fact]
	public void WriteResult_UsesProvidedColumnName()
	{
		// Arrange
		using var writer = new StringWriter(new StringBuilder(), CultureInfo.InvariantCulture);
		var strategy = new CsvConsoleOutputStrategy(writer);

		// Act
		strategy.WriteResult("テスト映画", "999", "IMDb ID");

		// Assert
		writer.ToString().Should().StartWith("タイトル,IMDb ID\r\n");
	}

	[Fact]
	public void WriteResult_CalledMultipleTimes_WritesHeaderOnlyOnce()
	{
		// Arrange
		using var writer = new StringWriter(new StringBuilder(), CultureInfo.InvariantCulture);
		var strategy = new CsvConsoleOutputStrategy(writer);

		// Act
		strategy.WriteResult("ファイト・クラブ", "550", "TMDB ID");
		strategy.WriteResult("スパイダーマン", "557", "TMDB ID");

		// Assert
		writer.ToString().Should().Be("タイトル,TMDB ID\r\nファイト・クラブ,550\r\nスパイダーマン,557\r\n");
	}

	[Fact]
	public void WriteResult_CalledWithDifferentColumnName_ThrowsInvalidOperationException()
	{
		// Arrange
		using var writer = new StringWriter(new StringBuilder(), CultureInfo.InvariantCulture);
		var strategy = new CsvConsoleOutputStrategy(writer);
		strategy.WriteResult("ファイト・クラブ", "550", "TMDB ID");

		// Act
		var act = () => strategy.WriteResult("別の映画", "tt1234567", "IMDb ID");

		// Assert
		act.Should().Throw<InvalidOperationException>();
	}

	/// <summary>引用符が必要なタイトルと前後の空白を従来どおり出力します。</summary>
	[Theory]
	[InlineData("A,B", "\"A,B\"")]
	[InlineData("A\"B", "\"A\"\"B\"")]
	[InlineData("A\nB", "\"A\nB\"")]
	[InlineData(" title ", "\" title \"")]
	public void WriteResult_SpecialCharacters_PreservesCsvEscaping(string title, string expected)
	{
		using var writer = new StringWriter(CultureInfo.InvariantCulture);
		using var strategy = new CsvConsoleOutputStrategy(writer);

		strategy.WriteResult(title, "550", "TMDB ID");

		writer.ToString().Should().Be($"タイトル,TMDB ID\r\n{expected},550\r\n");
	}
}
