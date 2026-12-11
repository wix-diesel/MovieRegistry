namespace MovieRegistry.Import.API.Application.Background;

internal static class ImportMaintenancePolling
{
    internal static async Task RunAsync(
        Func<CancellationToken, Task<bool>> scan,
        TimeSpan initialInterval,
        TimeSpan maxInterval,
        TimeProvider timeProvider,
        Action<Exception> logFailure,
        bool scanImmediately,
        CancellationToken cancellationToken)
    {
        if (scanImmediately)
            await TryScanAsync();

        var interval = initialInterval;
        while (true)
        {
            await Task.Delay(interval, timeProvider, cancellationToken);
            interval = await TryScanAsync() ? initialInterval : TimeSpan.FromTicks(Math.Min(interval.Ticks * 2, maxInterval.Ticks));
        }

        async Task<bool> TryScanAsync()
        {
            try { return await scan(cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logFailure(ex);
                return true;
            }
        }
    }
}
