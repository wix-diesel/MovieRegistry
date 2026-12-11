using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieCollector.Tests.Services;

public class TmdbReviewScoreOptionsTests
{
    private static TmdbReviewScoreOptions Bind(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var options = new TmdbReviewScoreOptions();
        options.LoadFrom(configuration.GetSection("TmdbReviewScore"));
        return options;
    }

    [Fact]
    public void 未設定のときは既定値が使われる()
    {
        var options = Bind(new Dictionary<string, string?>());

        options.Enabled.Should().BeTrue();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(7));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(2));
        options.NormalizedMaxMoviesPerRun.Should().Be(500);
        options.NormalizedRequestDelayMilliseconds.Should().Be(250);
        options.NormalizedMaxRetryCount.Should().Be(3);
    }

    [Fact]
    public void 設定値が指定されている場合はそれが使われる()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["TmdbReviewScore:Enabled"] = "false",
            ["TmdbReviewScore:PollingInterval"] = "1.00:00:00",
            ["TmdbReviewScore:MaxRunDuration"] = "00:00:30",
            ["TmdbReviewScore:MaxMoviesPerRun"] = "5",
            ["TmdbReviewScore:RequestDelayMilliseconds"] = "100",
            ["TmdbReviewScore:MaxRetryCount"] = "1",
        });

        options.Enabled.Should().BeFalse();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(1));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.NormalizedMaxMoviesPerRun.Should().Be(5);
        options.NormalizedRequestDelayMilliseconds.Should().Be(100);
        options.NormalizedMaxRetryCount.Should().Be(1);
    }

    [Fact]
    public void ゼロや負の値は既定値へフォールバックする()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["TmdbReviewScore:PollingInterval"] = "-1.00:00:00",
            ["TmdbReviewScore:MaxRunDuration"] = "00:00:00",
            ["TmdbReviewScore:MaxMoviesPerRun"] = "0",
            ["TmdbReviewScore:RequestDelayMilliseconds"] = "-1",
            ["TmdbReviewScore:MaxRetryCount"] = "-5",
        });

        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(7));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(2));
        options.NormalizedMaxMoviesPerRun.Should().Be(500);
        options.NormalizedRequestDelayMilliseconds.Should().Be(250);
        options.NormalizedMaxRetryCount.Should().Be(3);
    }

    [Fact]
    public void 待機なしと再試行なしは有効な設定として扱う()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["TmdbReviewScore:RequestDelayMilliseconds"] = "0",
            ["TmdbReviewScore:MaxRetryCount"] = "0",
        });

        options.NormalizedRequestDelayMilliseconds.Should().Be(0);
        options.NormalizedMaxRetryCount.Should().Be(0);
    }

    [Fact]
    public void 解釈できない値は例外にせず既定値へフォールバックする()
    {
        // 標準の Bind と異なり、変換できない値でも例外をスローしない（起動を失敗させないため）
        var options = Bind(new Dictionary<string, string?>
        {
            ["TmdbReviewScore:MaxMoviesPerRun"] = "not-a-number",
            ["TmdbReviewScore:PollingInterval"] = "毎週",
            ["TmdbReviewScore:MaxRunDuration"] = "abc",
            ["TmdbReviewScore:MaxRetryCount"] = "three",
            ["TmdbReviewScore:Enabled"] = "yes",
        });

        options.Enabled.Should().BeTrue();
        options.NormalizedMaxMoviesPerRun.Should().Be(500);
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(7));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(2));
        options.NormalizedMaxRetryCount.Should().Be(3);
    }
}
