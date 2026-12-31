using System.Data.Common;
using System.Net;
using Microsoft.EntityFrameworkCore;

namespace MovieRegistry.Import.API.Application.Services;

internal sealed class ImportRetryableException(TimeSpan? retryAfter = null) : Exception("インポートを再試行できる障害で中断しました。")
{
    internal TimeSpan? RetryAfter { get; } = retryAfter;

    internal static bool IsTransient(Exception exception) => exception switch
    {
        ImportRetryableException or DbUpdateException or DbException or TimeoutException or IOException => true,
        OperationCanceledException => true,
        HttpRequestException { StatusCode: null or HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout } => true,
        HttpRequestException { StatusCode: { } status } => (int)status >= 500,
        _ => false
    };

    internal static TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        var retry = response.Headers.RetryAfter;
        return retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow);
    }
}

internal sealed class ImportRateLimitHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            using (response)
                throw new ImportRetryableException(ImportRetryableException.GetRetryAfter(response));
        }
        return response;
    }
}
