using System.IO.Compression;
using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Infrastructures.Imdb;

namespace MovieCollector.Tests.Services;

public class ImdbRatingsDatasetClientTests
{
    private const string DatasetUrl = "https://datasets.example/title.ratings.tsv.gz";

    /// <summary>データセットを模した応答を返すテスト用ハンドラー</summary>
    private sealed class StubHandler(HttpStatusCode statusCode, byte[] body) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            LastRequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new ByteArrayContent(body)
            });
        }
    }

    /// <summary>TSV 本文を gzip 圧縮する（実際のデータセットと同じ形式にする）</summary>
    private static byte[] GzipTsv(string tsv)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(tsv);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return output.ToArray();
    }

    private static (ImdbRatingsDatasetClient Client, StubHandler Handler) CreateClient(
        string tsv,
        HttpStatusCode statusCode = HttpStatusCode.OK,
        int maxRetryCount = 0)
    {
        var handler = new StubHandler(statusCode, GzipTsv(tsv));
        return (CreateClient(handler), handler);
    }

    private static ImdbRatingsDatasetClient CreateClient(HttpMessageHandler handler, TimeSpan? datasetTimeout = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Imdb:DatasetUrl"] = DatasetUrl })
            .Build();

        var options = new ImdbReviewScoreOptions { MaxRetryCount = 0 };
        if (datasetTimeout is not null)
        {
            options.DatasetTimeout = datasetTimeout.Value;
        }

        return new ImdbRatingsDatasetClient(
            new HttpClient(handler),
            configuration,
            Options.Create(options),
            NullLogger<ImdbRatingsDatasetClient>.Instance);
    }

    /// <summary>
    /// ヘッダーだけ返し、本文の読み取りで停止し続けるストリームを返すハンドラー。
    /// 配信側が本文送信を止めた状況を再現する。
    /// </summary>
    private sealed class StallingBodyHandler : HttpMessageHandler
    {
        private sealed class StallingStream : Stream
        {
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => 0; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            // キャンセルされるまで完了しない
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                return 0;
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StallingStream())
            });
    }

    private const string SampleDataset =
        "tconst\taverageRating\tnumVotes\n" +
        "tt0000001\t5.7\t2119\n" +
        "tt0111161\t9.3\t2845123\n" +
        "tt0137523\t8.8\t2360000\n" +
        "tt9999999\t6.1\t42\n";

    [Fact]
    public async Task 対象のIMDbIDのレーティングだけを返す()
    {
        var (client, handler) = CreateClient(SampleDataset);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tt0111161", "tt0137523" };

        var ratings = await client.GetRatingsAsync(ids, TestContext.Current.CancellationToken);

        ratings.Should().NotBeNull();
        ratings!.Should().HaveCount(2);
        ratings["tt0111161"].Should().Be(new ReviewScoreFetchResult(9.3m, 2845123));
        ratings["tt0137523"].Should().Be(new ReviewScoreFetchResult(8.8m, 2360000));
        handler.LastRequestUri!.ToString().Should().Be(DatasetUrl);
    }

    [Fact]
    public async Task データセットに存在しないIDは戻り値に含まれない()
    {
        // 評価が 1 件もない作品は title.ratings に収録されない
        var (client, _) = CreateClient(SampleDataset);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tt0111161", "tt5555555" };

        var ratings = await client.GetRatingsAsync(ids, TestContext.Current.CancellationToken);

        ratings.Should().ContainKey("tt0111161");
        ratings.Should().NotContainKey("tt5555555");
    }

    [Fact]
    public async Task IMDbIDの大文字小文字の違いを吸収する()
    {
        var (client, _) = CreateClient(SampleDataset);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TT0111161" };

        var ratings = await client.GetRatingsAsync(ids, TestContext.Current.CancellationToken);

        ratings.Should().NotBeNull();
        ratings!["TT0111161"].Should().Be(new ReviewScoreFetchResult(9.3m, 2845123));
    }

    [Fact]
    public async Task 解釈できない行は無視して残りを取り込む()
    {
        var dataset =
            "tconst\taverageRating\tnumVotes\n" +
            "tt0111161\tN/A\tN/A\n" +
            "tt0137523\t8.8\t2360000\n" +
            "壊れた行\n" +
            "\n";
        var (client, _) = CreateClient(dataset);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tt0111161", "tt0137523" };

        var ratings = await client.GetRatingsAsync(ids, TestContext.Current.CancellationToken);

        ratings.Should().NotBeNull();
        ratings!.Should().HaveCount(1);
        ratings.Should().NotContainKey("tt0111161");
        ratings["tt0137523"].Should().Be(new ReviewScoreFetchResult(8.8m, 2360000));
    }

    [Fact]
    public async Task 小数点はロケールに依存せず解釈する()
    {
        // データセットは常に "." 区切り。実行環境のカルチャに影響されないこと
        var originalCulture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try
        {
            var (client, _) = CreateClient(SampleDataset);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tt0111161" };

            var ratings = await client.GetRatingsAsync(ids, TestContext.Current.CancellationToken);

            ratings!["tt0111161"].Score.Should().Be(9.3m);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public async Task 対象が空のときはダウンロードしない()
    {
        var (client, handler) = CreateClient(SampleDataset);

        var ratings = await client.GetRatingsAsync(new HashSet<string>(), TestContext.Current.CancellationToken);

        ratings.Should().BeEmpty();
        handler.RequestCount.Should().Be(0);
    }

    [Fact]
    public async Task 本文の送信が止まってもタイムアウトで打ち切られる()
    {
        // ResponseHeadersRead では HttpClient.Timeout が本文の読み取りに効かないため、
        // クライアント側のタイムアウトがないと無期限にブロックする
        var client = CreateClient(new StallingBodyHandler(), datasetTimeout: TimeSpan.FromMilliseconds(200));
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tt0111161" };

        var task = client.GetRatingsAsync(ids, TestContext.Current.CancellationToken);
        var completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        completed.Should().BeSameAs(task, "タイムアウトで打ち切られず処理がブロックしている");
        (await task).Should().BeNull();
    }

    [Fact]
    public async Task 呼び出し元のキャンセルは伝播する()
    {
        // アプリ停止時はタイムアウトを待たずに即座に中断すること
        using var cts = new CancellationTokenSource();
        var client = CreateClient(new StallingBodyHandler(), datasetTimeout: TimeSpan.FromMinutes(5));
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tt0111161" };

        var task = client.GetRatingsAsync(ids, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task ダウンロードに失敗したときはnullを返す()
    {
        // 部分的な結果を返すと既存スコアを誤って上書きするため、null で失敗を伝える
        var (client, _) = CreateClient(SampleDataset, HttpStatusCode.ServiceUnavailable);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tt0111161" };

        var ratings = await client.GetRatingsAsync(ids, TestContext.Current.CancellationToken);

        ratings.Should().BeNull();
    }
}
