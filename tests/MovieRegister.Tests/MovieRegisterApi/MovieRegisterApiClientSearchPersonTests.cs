using System.Net;
using System.Text.Json;
using FluentAssertions;
using MovieCollector.Shared.DTOs;
using MovieRegister.MovieRegisterApi;

namespace MovieRegister.Tests.MovieRegisterApi;

/// <summary>
/// <see cref="MovieRegisterApiClient.SearchPersonAsync"/> のページネーション動作に関するユニットテスト。
/// </summary>
public class MovieRegisterApiClientSearchPersonTests
{
	private static readonly JsonSerializerOptions JsonOptions =
		new JsonSerializerOptions(JsonSerializerDefaults.Web);

	/// <summary>
	/// 指定した URL パターンに対して返却する <see cref="PersonsListDto"/> を定義するハンドラー。
	/// </summary>
	private sealed class SequentialHttpMessageHandler : HttpMessageHandler
	{
		private readonly Queue<PersonsListDto> _responses;
		public List<string> RequestedUris { get; } = new();

		public SequentialHttpMessageHandler(IEnumerable<PersonsListDto> responses)
		{
			_responses = new Queue<PersonsListDto>(responses);
		}

		protected override Task<HttpResponseMessage> SendAsync(
			HttpRequestMessage request,
			CancellationToken cancellationToken)
		{
			RequestedUris.Add(request.RequestUri!.PathAndQuery);
			var dto = _responses.Dequeue();
			var json = JsonSerializer.Serialize(dto, JsonOptions);
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
			});
		}
	}

	private static MovieRegisterApiClient CreateClient(SequentialHttpMessageHandler handler)
	{
		var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com/") };
		return new MovieRegisterApiClient(httpClient);
	}

	private static PersonsListDto MakePagedResult(
		IEnumerable<PersonSummaryDto> results,
		int totalResults,
		int page = 1,
		int totalPage = 1)
	{
		return new PersonsListDto
		{
			Page = page,
			TotalPage = totalPage,
			TotalResults = totalResults,
			Results = results.ToList()
		};
	}

	/// <summary>
	/// 1ページ目で一致する場合、追加リクエストが発生せず結果を返すこと。
	/// </summary>
	[Fact]
	public async Task SearchPersonAsync_WhenMatchOnFirstPage_ReturnsMatchWithoutAdditionalRequests()
	{
		// Arrange
		var page1 = MakePagedResult(
			new[] { new PersonSummaryDto { Id = 1, Name = "Brad Pitt" } },
			totalResults: 1);
		var handler = new SequentialHttpMessageHandler(new[] { page1 });
		var client = CreateClient(handler);

		// Act
		var result = await client.SearchPersonAsync("Brad Pitt", CancellationToken.None);

		// Assert
		result.Should().NotBeNull();
		result!.Id.Should().Be(1);
		result.Name.Should().Be("Brad Pitt");
		handler.RequestedUris.Should().HaveCount(1);
	}

	/// <summary>
	/// 2ページ目に一致する人物がいる場合、2回目のリクエストで結果を返すこと。
	/// </summary>
	[Fact]
	public async Task SearchPersonAsync_WhenMatchOnSecondPage_ReturnsMatchAfterTwoRequests()
	{
		// Arrange
		var page1 = MakePagedResult(
			new[] { new PersonSummaryDto { Id = 1, Name = "Alice" } },
			totalResults: 150,
			page: 1,
			totalPage: 2);
		var page2 = MakePagedResult(
			new[] { new PersonSummaryDto { Id = 2, Name = "Brad Pitt" } },
			totalResults: 150,
			page: 2,
			totalPage: 2);
		var handler = new SequentialHttpMessageHandler(new[] { page1, page2 });
		var client = CreateClient(handler);

		// Act
		var result = await client.SearchPersonAsync("Brad Pitt", CancellationToken.None);

		// Assert
		result.Should().NotBeNull();
		result!.Id.Should().Be(2);
		handler.RequestedUris.Should().HaveCount(2);
		handler.RequestedUris[1].Should().Contain("skip=100");
	}

	/// <summary>
	/// 全ページ（最大3回）検索しても一致しない場合、null を返すこと。
	/// </summary>
	[Fact]
	public async Task SearchPersonAsync_WhenNotFoundAfterAllPages_ReturnsNull()
	{
		// Arrange: 3ページ分、各100件、合計300件存在するが一致なし
		var makePage = (int page) => MakePagedResult(
			new[] { new PersonSummaryDto { Id = page, Name = "Nobody" } },
			totalResults: 300,
			page: page,
			totalPage: 3);
		var handler = new SequentialHttpMessageHandler(new[] { makePage(1), makePage(2), makePage(3) });
		var client = CreateClient(handler);

		// Act
		var result = await client.SearchPersonAsync("Brad Pitt", CancellationToken.None);

		// Assert
		result.Should().BeNull();
		handler.RequestedUris.Should().HaveCount(3);
	}

	/// <summary>
	/// 上限3回のリクエスト後は4ページ目以降を問い合わせないこと。
	/// </summary>
	[Fact]
	public async Task SearchPersonAsync_WhenTotalResultsExceedThreePages_StopsAfterThreeRequests()
	{
		// Arrange: 400件存在（4ページ相当）、最初の3ページには一致なし
		var makePage = (int page) => MakePagedResult(
			new[] { new PersonSummaryDto { Id = page, Name = "Nobody" } },
			totalResults: 400,
			page: page,
			totalPage: 4);
		var handler = new SequentialHttpMessageHandler(new[] { makePage(1), makePage(2), makePage(3) });
		var client = CreateClient(handler);

		// Act
		var result = await client.SearchPersonAsync("Brad Pitt", CancellationToken.None);

		// Assert
		result.Should().BeNull();
		handler.RequestedUris.Should().HaveCount(3, "最大3回を超えてリクエストしてはならない");
	}

	/// <summary>
	/// 検索結果が空の場合、null を返すこと。
	/// </summary>
	[Fact]
	public async Task SearchPersonAsync_WhenResultsEmpty_ReturnsNull()
	{
		// Arrange
		var emptyPage = MakePagedResult(Array.Empty<PersonSummaryDto>(), totalResults: 0);
		var handler = new SequentialHttpMessageHandler(new[] { emptyPage });
		var client = CreateClient(handler);

		// Act
		var result = await client.SearchPersonAsync("Brad Pitt", CancellationToken.None);

		// Assert
		result.Should().BeNull();
		handler.RequestedUris.Should().HaveCount(1);
	}

	/// <summary>
	/// 大小文字が異なる場合でも一致を返すこと（大小文字を区別しない比較）。
	/// </summary>
	[Fact]
	public async Task SearchPersonAsync_WhenNameDiffersByCase_ReturnsMatch()
	{
		// Arrange
		var page = MakePagedResult(
			new[] { new PersonSummaryDto { Id = 5, Name = "Brad Pitt" } },
			totalResults: 1);
		var handler = new SequentialHttpMessageHandler(new[] { page });
		var client = CreateClient(handler);

		// Act
		var result = await client.SearchPersonAsync("brad pitt", CancellationToken.None);

		// Assert
		result.Should().NotBeNull();
		result!.Id.Should().Be(5);
	}
}
