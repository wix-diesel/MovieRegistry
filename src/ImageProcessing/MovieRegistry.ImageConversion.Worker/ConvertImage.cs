using Microsoft.Azure.Functions.Worker;

namespace MovieRegistry.ImageConversion.Worker;

/// <summary>Event Grid が Queue に配信した Blob 作成通知を処理します。</summary>
public sealed class ConvertImage(ImageConversionHandler handler)
{
    /// <summary>クラウドとローカルで共通の変換処理を実行します。</summary>
    [Function("ConvertImage")]
    public Task RunAsync([QueueTrigger("%ImageJobs:QueueName%", Connection = "ImageEvents")] string message,
        CancellationToken cancellationToken) => handler.HandleAsync(message, cancellationToken);
}
