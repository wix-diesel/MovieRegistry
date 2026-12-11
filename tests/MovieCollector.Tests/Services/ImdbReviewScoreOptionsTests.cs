using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieCollector.Tests.Services;

public class ImdbReviewScoreOptionsTests
{
    private static ImdbReviewScoreOptions Bind(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var options = new ImdbReviewScoreOptions();
        options.LoadFrom(configuration.GetSection("ImdbReviewScore"));
        return options;
    }

    [Fact]
    public void 取り込み周期の既定値はTMDBと同じ7日()
    {
        var options = Bind(new Dictionary<string, string?>());

        options.Enabled.Should().BeTrue();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(7));
        options.NormalizedMaxRetryCount.Should().Be(3);
    }

    [Fact]
    public void 一括取得に合わせた既定値が使われる()
    {
        // データセットを 1 回ダウンロードして反映するため、件数上限は大きく、リクエスト間隔は 0
        var options = Bind(new Dictionary<string, string?>());

        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(5));
        options.NormalizedMaxMoviesPerRun.Should().Be(20000);
        options.NormalizedRequestDelayMilliseconds.Should().Be(0);
    }

    [Fact]
    public void データセット取得のタイムアウトを設定できる()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["ImdbReviewScore:DatasetTimeout"] = "00:10:00",
        });

        options.NormalizedDatasetTimeout.Should().Be(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void データセット取得のタイムアウトの既定値は5分()
    {
        var options = Bind(new Dictionary<string, string?>());

        options.NormalizedDatasetTimeout.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void データセット取得のタイムアウトが0以下なら既定値へフォールバックする()
    {
        // 0 を許容すると即時タイムアウトで永久に取得できなくなるため
        var options = Bind(new Dictionary<string, string?>
        {
            ["ImdbReviewScore:DatasetTimeout"] = "00:00:00",
        });

        options.NormalizedDatasetTimeout.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void ゼロや負の値はIMDb側の既定値へフォールバックする()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["ImdbReviewScore:MaxRunDuration"] = "00:00:00",
            ["ImdbReviewScore:MaxMoviesPerRun"] = "0",
            ["ImdbReviewScore:RequestDelayMilliseconds"] = "-1",
        });

        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(5));
        options.NormalizedMaxMoviesPerRun.Should().Be(20000);
        options.NormalizedRequestDelayMilliseconds.Should().Be(0);
    }

    [Fact]
    public void 設定値が指定されている場合はそれが使われる()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["ImdbReviewScore:Enabled"] = "false",
            ["ImdbReviewScore:PollingInterval"] = "1.00:00:00",
            ["ImdbReviewScore:MaxRunDuration"] = "00:00:30",
            ["ImdbReviewScore:MaxMoviesPerRun"] = "5",
            ["ImdbReviewScore:RequestDelayMilliseconds"] = "100",
            ["ImdbReviewScore:MaxRetryCount"] = "1",
        });

        options.Enabled.Should().BeFalse();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(1));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.NormalizedMaxMoviesPerRun.Should().Be(5);
        options.NormalizedRequestDelayMilliseconds.Should().Be(100);
        options.NormalizedMaxRetryCount.Should().Be(1);
    }

    [Fact]
    public void TMDBの設定セクションからは読み込まれない()
    {
        // 提供元ごとに独立して設定できること
        var options = Bind(new Dictionary<string, string?>
        {
            ["TmdbReviewScore:PollingInterval"] = "1.00:00:00",
            ["TmdbReviewScore:Enabled"] = "false",
        });

        options.Enabled.Should().BeTrue();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(7));
    }

    [Fact]
    public void 解釈できない値は例外にせず既定値へフォールバックする()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["ImdbReviewScore:MaxMoviesPerRun"] = "not-a-number",
            ["ImdbReviewScore:PollingInterval"] = "毎週",
            ["ImdbReviewScore:MaxRetryCount"] = "three",
            ["ImdbReviewScore:Enabled"] = "yes",
        });

        options.Enabled.Should().BeTrue();
        options.NormalizedMaxMoviesPerRun.Should().Be(20000);
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(7));
        options.NormalizedMaxRetryCount.Should().Be(3);
    }
}
