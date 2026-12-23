using System.Diagnostics;
using System.Diagnostics.Metrics;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Errors;

namespace UserManager.API.Application.Services;

/// <summary>文書判定と書込みの結果を、固定の区分だけで集計する。</summary>
internal static class DocumentMonitoring
{
    internal const string MeterName = "MovieRegistry.UserManager.Documents";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Histogram<double> AuthorizationDuration =
        Meter.CreateHistogram<double>("movieregistry.documents.authorization.duration", "ms");
    private static readonly Counter<long> SubmissionFailures =
        Meter.CreateCounter<long>("movieregistry.documents.submission.failures");

    internal static void RecordAuthorization(long started, DocumentAuthorizationStatus outcome) =>
        AuthorizationDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            new KeyValuePair<string, object?>("outcome", outcome.ToString()));

    internal static void RecordSubmissionFailure(string operation, Exception? error)
    {
        var outcome = error switch
        {
            FirebaseAdminUserError { Code: "document_actions_changed" } => "stale",
            FirebaseAdminUserError { Kind: not FirebaseAdminUserErrorKind.Unavailable } => "rejected",
            _ => "unavailable"
        };
        SubmissionFailures.Add(1, new("operation", operation), new("outcome", outcome));
    }
}
