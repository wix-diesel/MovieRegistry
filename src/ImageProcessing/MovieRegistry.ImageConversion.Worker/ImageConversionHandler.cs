using System.Text.Json;
using Azure;
using Azure.Storage.Blobs.Models;
using MovieRegistry.ImageJobs;
using MovieRegistry.ImageProcessing;

namespace MovieRegistry.ImageConversion.Worker;

/// <summary>DB の資格情報を持たずに画像の検証・変換・結果通知を行います。</summary>
public sealed class ImageConversionHandler(ImageJobStorage storage, ImageUploadProcessor processor)
{
    /// <summary>通知中の URL は使用せず、許可したコンテナとキーから Blob を取得します。</summary>
    public async Task HandleAsync(string message, CancellationToken cancellationToken = default)
    {
        foreach (var (key, etag) in storage.ParseEvents(message))
        {
            var input = storage.Blob(storage.Options.InputContainer, key);
            var output = storage.Blob(storage.Options.OutputContainer, key);
            var status = storage.Blob(storage.Options.StatusContainer, key);
            if ((await status.ExistsAsync(cancellationToken)).Value)
            {
                await input.DeleteIfExistsAsync(cancellationToken: cancellationToken);
                continue;
            }
            BlobProperties properties;
            try { properties = (await input.GetPropertiesAsync(cancellationToken: cancellationToken)).Value; }
            catch (RequestFailedException e) when (e.Status == 404) { continue; }
            if (properties.ETag.ToString() != etag) continue;
            ImageJobResult result;
            try
            {
                if (properties.ContentLength <= 0 || properties.ContentLength > ImageUploadLimits.MaxFileBytes)
                    throw new ArgumentException("画像サイズが上限を超えています。");
                if (!properties.Metadata.TryGetValue("originalcontenttype", out var contentType))
                    throw new ArgumentException("画像形式が指定されていません。");
                await using var source = await input.OpenReadAsync(new BlobOpenReadOptions(false)
                {
                    Conditions = new BlobRequestConditions { IfMatch = properties.ETag },
                    BufferSize = 81920
                }, cancellationToken);
                using var webp = await processor.ConvertAsync(source, properties.ContentLength, contentType, cancellationToken);
                try
                {
                    await output.UploadAsync(webp, new BlobUploadOptions
                    {
                        Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                        HttpHeaders = new BlobHttpHeaders { ContentType = "image/webp" }
                    }, cancellationToken);
                }
                catch (RequestFailedException e) when (e.Status is 409 or 412) { }
                result = new("Ready");
            }
            catch (ArgumentException)
            {
                result = new("Failed", "画像の形式・寸法・内容を確認して再アップロードしてください。");
            }
            try
            {
                await status.UploadAsync(BinaryData.FromString(JsonSerializer.Serialize(result, ImageJobStorage.Json)),
                    new BlobUploadOptions
                    {
                        Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                        HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" }
                    }, cancellationToken);
            }
            catch (RequestFailedException e) when (e.Status is 409 or 412)
            {
                var existing = JsonSerializer.Deserialize<ImageJobResult>((await status.DownloadContentAsync(cancellationToken)).Value.Content, ImageJobStorage.Json);
                if (existing?.Status == "Deleted") await output.DeleteIfExistsAsync(cancellationToken: cancellationToken);
            }
            await input.DeleteIfExistsAsync(cancellationToken: cancellationToken);
        }
    }
}
