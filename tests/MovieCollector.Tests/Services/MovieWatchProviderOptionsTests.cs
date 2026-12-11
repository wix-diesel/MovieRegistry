using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieCollector.Tests.Services;

public class MovieWatchProviderOptionsTests
{
    private static MovieWatchProviderOptions Bind(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var options = new MovieWatchProviderOptions();
        options.LoadFrom(configuration.GetSection("MovieWatchProvider"));
        return options;
    }

    [Fact]
    public void 未設定のときは既定値が使われる()
    {
        var options = Bind(new Dictionary<string, string?>());

        options.Enabled.Should().BeTrue();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(30));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(5));
        options.NormalizedMaxMoviesPerRun.Should().Be(500);
        options.NormalizedRequestDelayMilliseconds.Should().Be(250);
        options.NormalizedMaxRetryCount.Should().Be(3);
        options.NormalizedRegistrationQueueCapacity.Should().Be(500);
    }

    [Fact]
    public void 設定値が指定されている場合はそれが使われる()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["MovieWatchProvider:Enabled"] = "false",
            ["MovieWatchProvider:PollingInterval"] = "00:03:00",
            ["MovieWatchProvider:MaxRunDuration"] = "00:00:30",
            ["MovieWatchProvider:MaxMoviesPerRun"] = "5",
            ["MovieWatchProvider:RequestDelayMilliseconds"] = "100",
            ["MovieWatchProvider:MaxRetryCount"] = "1",
            ["MovieWatchProvider:RegistrationQueueCapacity"] = "10",
        });

        options.Enabled.Should().BeFalse();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromMinutes(3));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.NormalizedMaxMoviesPerRun.Should().Be(5);
        options.NormalizedRequestDelayMilliseconds.Should().Be(100);
        options.NormalizedMaxRetryCount.Should().Be(1);
        options.NormalizedRegistrationQueueCapacity.Should().Be(10);
    }

    [Fact]
    public void ゼロや負の値は既定値へフォールバックする()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["MovieWatchProvider:PollingInterval"] = "-1.00:00:00",
            ["MovieWatchProvider:MaxRunDuration"] = "00:00:00",
            ["MovieWatchProvider:MaxMoviesPerRun"] = "0",
            ["MovieWatchProvider:RequestDelayMilliseconds"] = "-1",
            ["MovieWatchProvider:MaxRetryCount"] = "-5",
            ["MovieWatchProvider:RegistrationQueueCapacity"] = "0",
        });

        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(30));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(5));
        options.NormalizedMaxMoviesPerRun.Should().Be(500);
        options.NormalizedRequestDelayMilliseconds.Should().Be(250);
        options.NormalizedMaxRetryCount.Should().Be(3);
        options.NormalizedRegistrationQueueCapacity.Should().Be(500);
    }

    [Fact]
    public void 待機なしと再試行なしは有効な設定として扱う()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["MovieWatchProvider:RequestDelayMilliseconds"] = "0",
            ["MovieWatchProvider:MaxRetryCount"] = "0",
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
            ["MovieWatchProvider:Enabled"] = "yes",
            ["MovieWatchProvider:PollingInterval"] = "abc",
            ["MovieWatchProvider:MaxRunDuration"] = "毎日",
            ["MovieWatchProvider:MaxMoviesPerRun"] = "not-a-number",
            ["MovieWatchProvider:MaxRetryCount"] = "three",
            ["MovieWatchProvider:RegistrationQueueCapacity"] = "たくさん",
        });

        options.Enabled.Should().BeTrue();
        options.NormalizedPollingInterval.Should().Be(TimeSpan.FromDays(30));
        options.NormalizedMaxRunDuration.Should().Be(TimeSpan.FromMinutes(5));
        options.NormalizedMaxMoviesPerRun.Should().Be(500);
        options.NormalizedMaxRetryCount.Should().Be(3);
        options.NormalizedRegistrationQueueCapacity.Should().Be(500);
    }
}
