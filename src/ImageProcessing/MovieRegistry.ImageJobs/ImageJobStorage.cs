using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;

namespace MovieRegistry.ImageJobs;

/// <summary>画像処理用ストレージの接続設定。</summary>
public sealed class ImageJobOptions
{
    /// <summary>開発用接続文字列。本番ではサービス URI と Managed Identity を使用します。</summary>
    public string ConnectionString { get; set; } = "";
    /// <summary>Blob サービスの URI。</summary>
    public string BlobServiceUri { get; set; } = "";
    /// <summary>Queue サービスの URI。</summary>
    public string QueueServiceUri { get; set; } = "";
    /// <summary>ブラウザーから参照する出力コンテナの URL。</summary>
    public string PublicBaseUrl { get; set; } = "";
    /// <summary>非公開の入力コンテナ。</summary>
    public string InputContainer { get; set; } = "image-incoming";
    /// <summary>出力コンテナ。</summary>
    public string OutputContainer { get; set; } = "images";
    /// <summary>非公開の処理状態コンテナ。</summary>
    public string StatusContainer { get; set; } = "image-status";
    /// <summary>Event Grid の送信先キュー。</summary>
    public string QueueName { get; set; } = "image-events";
    /// <summary>Azurite 用のローカルイベント送信を有効にします。</summary>
    public bool LocalEvents { get; set; }
}

/// <summary>ワーカーが公開する処理結果。入力データや例外詳細は含めません。</summary>
public sealed record ImageJobResult(string Status, string? Error = null);

/// <summary>API とワーカーで共有するストレージ接続とイベント形式。</summary>
public sealed partial class ImageJobStorage
{
    /// <summary>共有する JSON シリアライザー設定。</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    /// <summary>画像ジョブの設定。</summary>
    public ImageJobOptions Options { get; }
    /// <summary>Blob クライアント。</summary>
    public BlobServiceClient Blobs { get; }
    /// <summary>イベントキュー。</summary>
    public QueueClient Queue { get; }
    /// <summary>接続先を構成します。</summary>
    public ImageJobStorage(Microsoft.Extensions.Options.IOptions<ImageJobOptions> options)
    {
        Options = options.Value;
        if (Options.InputContainer == Options.OutputContainer || Options.InputContainer == Options.StatusContainer || Options.StatusContainer == Options.OutputContainer)
            throw new InvalidOperationException("画像の入力・出力・状態コンテナは分離してください。");
        if (!string.IsNullOrWhiteSpace(Options.ConnectionString))
        {
            Blobs = new(Options.ConnectionString, new BlobClientOptions(BlobClientOptions.ServiceVersion.V2024_08_04));
            Queue = new(Options.ConnectionString, Options.QueueName, new QueueClientOptions(QueueClientOptions.ServiceVersion.V2024_08_04) { MessageEncoding = QueueMessageEncoding.None });
        }
        else
        {
            var credential = new DefaultAzureCredential();
            Blobs = new(new Uri(Options.BlobServiceUri), credential);
            Queue = new(new Uri($"{Options.QueueServiceUri.TrimEnd('/')}/{Options.QueueName}"), credential,
                new QueueClientOptions(QueueClientOptions.ServiceVersion.V2024_08_04) { MessageEncoding = QueueMessageEncoding.None });
        }
    }
    /// <summary>許可したジョブキーのみを受け付けます。</summary>
    public static bool IsValidKey(string key) => JobKey().IsMatch(key);
    [GeneratedRegex(@"\A(movies|persons)/[1-9][0-9]*/[1-9][0-9]*-[a-f0-9]{32}\.webp\z", RegexOptions.CultureInvariant)]
    private static partial Regex JobKey();
    /// <summary>指定したコンテナ内のジョブを取得します。</summary>
    public BlobClient Blob(string container, string key)
    {
        if (!IsValidKey(key)) throw new ArgumentException("無効な画像ジョブキーです。");
        return Blobs.GetBlobContainerClient(container).GetBlobClient(key);
    }
    /// <summary>Event Grid と同じ形式のローカル通知を作成します。</summary>
    public string Event(string key, string etag) => JsonSerializer.Serialize(new
    {
        id = Guid.NewGuid().ToString(), eventType = "Microsoft.Storage.BlobCreated",
        subject = $"/blobServices/default/containers/{Options.InputContainer}/blobs/{key}",
        eventTime = DateTimeOffset.UtcNow, dataVersion = "1",
        data = new { eTag = etag }
    }, Json);
    /// <summary>Event Grid のオブジェクトまたは配列から入力コンテナの通知のみを取り出します。</summary>
    public IEnumerable<(string Key, string ETag)> ParseEvents(string message)
    {
        using var doc = JsonDocument.Parse(message);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToArray() : [doc.RootElement];
        var results = new List<(string, string)>();
        var prefix = $"/blobServices/default/containers/{Options.InputContainer}/blobs/";
        foreach (var item in items)
        {
            if (!item.TryGetProperty("eventType", out var type) || type.GetString() != "Microsoft.Storage.BlobCreated" ||
                !item.TryGetProperty("subject", out var subject)) continue;
            var text = subject.GetString() ?? "";
            if (!text.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var key = text[prefix.Length..];
            if (!IsValidKey(key) || !item.TryGetProperty("data", out var data) || !data.TryGetProperty("eTag", out var etag)) continue;
            if (!string.IsNullOrEmpty(etag.GetString())) results.Add((key, etag.GetString()!));
        }
        return results;
    }
}
