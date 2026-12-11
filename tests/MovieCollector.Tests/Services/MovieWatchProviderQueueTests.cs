using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieCollector.Tests.Services;

public class MovieWatchProviderQueueTests
{
    private static MovieWatchProviderQueue CreateQueue(int capacity)
        => new(
            NullLogger<MovieWatchProviderQueue>.Instance,
            Options.Create(new MovieWatchProviderOptions { RegistrationQueueCapacity = capacity }));

    [Fact]
    public void 容量まで投入できる()
    {
        var queue = CreateQueue(2);

        queue.TryEnqueue(1).Should().BeTrue();
        queue.TryEnqueue(2).Should().BeTrue();
    }

    [Fact]
    public void 満杯時は投入が失敗し例外にならない()
    {
        // 捨てられた映画は状態行を持たないため、次回の定期取り込みで最優先の対象になる
        var queue = CreateQueue(1);
        queue.TryEnqueue(1).Should().BeTrue();

        var act = () => queue.TryEnqueue(2);

        act.Should().NotThrow();
        act().Should().BeFalse();
    }

    [Fact]
    public async Task 投入した順に取り出せる()
    {
        var queue = CreateQueue(5);
        queue.TryEnqueue(10);
        queue.TryEnqueue(20);

        (await queue.DequeueAsync(TestContext.Current.CancellationToken)).Should().Be(10);
        (await queue.DequeueAsync(TestContext.Current.CancellationToken)).Should().Be(20);
    }

    [Fact]
    public async Task 取り出しはキャンセルで中断できる()
    {
        var queue = CreateQueue(5);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = async () => await queue.DequeueAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
