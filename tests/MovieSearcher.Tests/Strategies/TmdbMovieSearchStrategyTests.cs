using FluentAssertions;
using Moq;
using MovieSearcher.Strategies;
using MovieSearcher.Tmdb;
using MovieSearcher.Tmdb.Dto;

namespace MovieSearcher.Tests.Strategies;

public class TmdbMovieSearchStrategyTests
{
	private readonly Mock<ITmdbSearchApiClient> _mockClient;
	private readonly TmdbMovieSearchStrategy _strategy;

	public TmdbMovieSearchStrategyTests()
	{
		_mockClient = new Mock<ITmdbSearchApiClient>();
		_strategy = new TmdbMovieSearchStrategy(_mockClient.Object);
	}

	[Fact]
	public void ExternalIdColumnName_ReturnsTmdbId()
	{
		_strategy.ExternalIdColumnName.Should().Be("TMDB ID");
	}

	[Fact]
	public async Task SearchUniqueIdAsync_WhenExactlyOneResult_ReturnsTmdbId()
	{
		// Arrange
		_mockClient
			.Setup(c => c.SearchMovieAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TmdbSearchResponse
			{
				TotalResults = 1,
				Results = [new TmdbSearchResult { Id = 550, Title = "ファイト・クラブ" }]
			});

		// Act
		var result = await _strategy.SearchUniqueIdAsync("ファイト・クラブ", CancellationToken.None);

		// Assert
		result.Should().Be("550");
	}

	[Fact]
	public async Task SearchUniqueIdAsync_WhenNoResults_ReturnsNull()
	{
		// Arrange
		_mockClient
			.Setup(c => c.SearchMovieAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TmdbSearchResponse
			{
				TotalResults = 0,
				Results = []
			});

		// Act
		var result = await _strategy.SearchUniqueIdAsync("存在しない映画", CancellationToken.None);

		// Assert
		result.Should().BeNull();
	}

	[Fact]
	public async Task SearchUniqueIdAsync_WhenMultipleResults_NoExactMatch_ReturnsNull()
	{
		// Arrange
		_mockClient
			.Setup(c => c.SearchMovieAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TmdbSearchResponse
			{
				TotalResults = 3,
				Results =
				[
					new TmdbSearchResult { Id = 1, Title = "テスト映画1" },
					new TmdbSearchResult { Id = 2, Title = "テスト映画2" },
					new TmdbSearchResult { Id = 3, Title = "テスト映画3" }
				]
			});

		// Act
		var result = await _strategy.SearchUniqueIdAsync("テスト", CancellationToken.None);

		// Assert
		result.Should().BeNull();
	}

	[Fact]
	public async Task SearchUniqueIdAsync_WhenMultipleResults_OneExactTitleMatch_ReturnsTmdbId()
	{
		// Arrange
		_mockClient
			.Setup(c => c.SearchMovieAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TmdbSearchResponse
			{
				TotalResults = 3,
				Results =
				[
					new TmdbSearchResult { Id = 1, Title = "スパイダーマン" },
					new TmdbSearchResult { Id = 2, Title = "スパイダーマン2" },
					new TmdbSearchResult { Id = 3, Title = "スパイダーマン3" }
				]
			});

		// Act
		var result = await _strategy.SearchUniqueIdAsync("スパイダーマン", CancellationToken.None);

		// Assert
		result.Should().Be("1");
	}

	[Fact]
	public async Task SearchUniqueIdAsync_WhenMultipleResults_OneExactTitleMatchWithSpaces_ReturnsTmdbId()
	{
		// Arrange: 検索クエリと結果タイトルの両方にスペース有り（空白除去後に一致）
		_mockClient
			.Setup(c => c.SearchMovieAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TmdbSearchResponse
			{
				TotalResults = 2,
				Results =
				[
					new TmdbSearchResult { Id = 10, Title = "ファイト クラブ" },
					new TmdbSearchResult { Id = 20, Title = "ファイトクラブ特別編" }
				]
			});

		// Act: 検索クエリの空白を除去後「ファイトクラブ」と結果1件目が一致
		var result = await _strategy.SearchUniqueIdAsync("ファイト クラブ", CancellationToken.None);

		// Assert
		result.Should().Be("10");
	}

	[Fact]
	public async Task SearchUniqueIdAsync_WhenMultipleResults_MultipleExactTitleMatches_ReturnsNull()
	{
		// Arrange: 複数件が同じタイトル（空白除去後）で一致する場合
		_mockClient
			.Setup(c => c.SearchMovieAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
			.ReturnsAsync(new TmdbSearchResponse
			{
				TotalResults = 2,
				Results =
				[
					new TmdbSearchResult { Id = 1, Title = "テスト映画" },
					new TmdbSearchResult { Id = 2, Title = "テスト映画" }
				]
			});

		// Act
		var result = await _strategy.SearchUniqueIdAsync("テスト映画", CancellationToken.None);

		// Assert
		result.Should().BeNull();
	}
}
