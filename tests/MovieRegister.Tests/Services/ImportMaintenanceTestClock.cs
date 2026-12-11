using System.Threading.Channels;

namespace MovieRegister.Tests.Services;

internal sealed class ImportMaintenanceTestClock : TimeProvider
{
    private readonly Channel<ScheduledTimer> _timers = Channel.CreateUnbounded<ScheduledTimer>();

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ScheduledTimer(callback, state, dueTime, period);
        _timers.Writer.TryWrite(timer);
        return timer;
    }

    internal async Task<ScheduledTimer> NextTimerAsync() =>
        await _timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

    internal sealed class ScheduledTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) : ITimer
    {
        internal TimeSpan DueTime { get; } = dueTime;
        internal TimeSpan Period { get; } = period;

        internal void Tick() => callback(state);

        /// <inheritdoc />
        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        /// <inheritdoc />
        public void Dispose() { }

        /// <inheritdoc />
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
