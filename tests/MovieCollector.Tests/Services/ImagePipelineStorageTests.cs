using System.Text.Json;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;
using MovieRegistry.ImageConversion.Worker;
using MovieRegistry.ImageJobs;
using MovieRegistry.ImageProcessing;

namespace MovieCollector.Tests.Services;

/// <summary>実際の Azurite を通じて画像変換のデータ経路を検証します。</summary>
public sealed class ImagePipelineStorageTests
{
    /// <summary>ストレージ結合テストの実行条件。</summary>
    public static bool HasStorage => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IMAGE_TEST_STORAGE"));

    /// <summary>原本の作成通知を処理し、再通知でも出力を上書きしません。</summary>
    [Fact(Skip = "IMAGE_TEST_STORAGE を設定すると Azurite 結合テストを実行します。", SkipUnless = nameof(HasStorage))]
    public async Task EventConvertsImageAndDuplicateIsIdempotent()
    {
        var store = await CreateAsync();
        try
        {
            using var processor = new ImageUploadProcessor();
            var handler = new ImageConversionHandler(store, processor);
            var key = $"movies/1/1-{Guid.NewGuid():N}.webp";
            var input = store.Blob(store.Options.InputContainer, key);
            using var raw = new MemoryStream(ImageUploadTestData.CreateBytes("image/png"));
            var uploaded = await input.UploadAsync(raw, new BlobUploadOptions
            {
                Metadata = new Dictionary<string, string> { ["originalcontenttype"] = "image/png" }
            });
            await store.Queue.SendMessageAsync(store.Event(key, uploaded.Value.ETag.ToString()));
            var messages = await store.Queue.ReceiveMessagesAsync(1);
            Assert.Single(messages.Value);
            await handler.HandleAsync(messages.Value[0].MessageText);
            await store.Queue.DeleteMessageAsync(messages.Value[0].MessageId, messages.Value[0].PopReceipt);
            var output = store.Blob(store.Options.OutputContainer, key);
            var etag = (await output.GetPropertiesAsync()).Value.ETag;
            Assert.Equal("image/webp", (await output.GetPropertiesAsync()).Value.ContentType);
            var result = await store.Blob(store.Options.StatusContainer, key).DownloadContentAsync();
            Assert.Equal("Ready", JsonSerializer.Deserialize<ImageJobResult>(result.Value.Content, ImageJobStorage.Json)!.Status);
            Assert.False((await input.ExistsAsync()).Value);
            await handler.HandleAsync(store.Event(key, uploaded.Value.ETag.ToString()));
            Assert.Equal(etag, (await output.GetPropertiesAsync()).Value.ETag);
        }
        finally { await DeleteAsync(store); }
    }

    /// <summary>不正画像を配信せず、失敗状態だけを公開します。</summary>
    [Fact(Skip = "IMAGE_TEST_STORAGE を設定すると Azurite 結合テストを実行します。", SkipUnless = nameof(HasStorage))]
    public async Task InvalidImageIsNotPublished()
    {
        var store = await CreateAsync();
        try
        {
            using var processor = new ImageUploadProcessor();
            var key = $"persons/1/1-{Guid.NewGuid():N}.webp";
            var uploaded = await store.Blob(store.Options.InputContainer, key).UploadAsync(BinaryData.FromString("<script>invalid</script>"),
                new BlobUploadOptions { Metadata = new Dictionary<string, string> { ["originalcontenttype"] = "image/jpeg" } });
            await new ImageConversionHandler(store, processor).HandleAsync(store.Event(key, uploaded.Value.ETag.ToString()));
            Assert.False((await store.Blob(store.Options.OutputContainer, key).ExistsAsync()).Value);
            var result = await store.Blob(store.Options.StatusContainer, key).DownloadContentAsync();
            Assert.Equal("Failed", JsonSerializer.Deserialize<ImageJobResult>(result.Value.Content, ImageJobStorage.Json)!.Status);
            Assert.False((await store.Blob(store.Options.InputContainer, key).ExistsAsync()).Value);
        }
        finally { await DeleteAsync(store); }
    }

    /// <summary>別コンテナ・パストラバーサル・古い ETag の通知を処理しません。</summary>
    [Fact(Skip = "IMAGE_TEST_STORAGE を設定すると Azurite 結合テストを実行します。", SkipUnless = nameof(HasStorage))]
    public async Task StaleAndUntrustedEventsAreIgnored()
    {
        var store = await CreateAsync();
        try
        {
            using var processor = new ImageUploadProcessor();
            var key = $"movies/1/1-{Guid.NewGuid():N}.webp";
            var input = store.Blob(store.Options.InputContainer, key);
            await input.UploadAsync(BinaryData.FromBytes(ImageUploadTestData.CreateBytes("image/png")));
            var handler = new ImageConversionHandler(store, processor);
            await handler.HandleAsync(store.Event(key, "stale"));
            Assert.True((await input.ExistsAsync()).Value);
            Assert.False((await store.Blob(store.Options.StatusContainer, key).ExistsAsync()).Value);
            Assert.Empty(store.ParseEvents(store.Event("../../evil", "tag")));
            Assert.Empty(store.ParseEvents(store.Event(key, "tag").Replace(store.Options.InputContainer, "other")));
        }
        finally { await DeleteAsync(store); }
    }

    /// <summary>削除の後に遅れて届いた通知は画像を再生成しません。</summary>
    [Fact(Skip = "IMAGE_TEST_STORAGE を設定してください。", SkipUnless = nameof(HasStorage))]
    public async Task DeletedJobIsNotResurrected()
    {
        var store = await CreateAsync();
        try
        {
            using var processor = new ImageUploadProcessor();
            var key = $"movies/1/1-{Guid.NewGuid():N}.webp";
            var input = store.Blob(store.Options.InputContainer, key);
            var response = await input.UploadAsync(BinaryData.FromBytes(ImageUploadTestData.CreateBytes("image/png")));
            await store.Blob(store.Options.StatusContainer, key).UploadAsync(BinaryData.FromString(
                JsonSerializer.Serialize(new ImageJobResult("Deleted"), ImageJobStorage.Json)));
            await new ImageConversionHandler(store, processor).HandleAsync(store.Event(key, response.Value.ETag.ToString()));
            Assert.False((await store.Blob(store.Options.OutputContainer, key).ExistsAsync()).Value);
            Assert.False((await input.ExistsAsync()).Value);
        }
        finally { await DeleteAsync(store); }
    }

    /// <summary>実 API の受付から Function の変換、DB 反映、削除までを検証する。</summary>
    [Fact(Skip = "IMAGE_TEST_STORAGE を設定してください。", SkipUnless = nameof(HasStorage))]
    public async Task ApiAndWorkerCompletePipeline()
    {
        var store = await CreateAsync();
        try
        {
            using var root = new MovieCollector.Tests.Integration.MovieCollectorApiFactory();
            using var factory = root.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                Microsoft.Extensions.DependencyInjection.OptionsServiceCollectionExtensions.Configure<ImageJobOptions>(services, options =>
                {
                    options.ConnectionString = store.Options.ConnectionString;
                    options.InputContainer = store.Options.InputContainer;
                    options.OutputContainer = store.Options.OutputContainer;
                    options.StatusContainer = store.Options.StatusContainer;
                    options.QueueName = store.Options.QueueName;
                    options.PublicBaseUrl = "https://images.example.test/" + store.Options.OutputContainer;
                })));
            using (var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(factory.Services))
            {
                var db = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<MovieRegistry.Catalog.API.Infrastructures.Repository.MovieDbContext>(scope.ServiceProvider);
                db.Database.EnsureCreated();
                db.Movies.Add(new MovieRegistry.Catalog.API.Domain.Entities.Movie { Id = 1, Title = "結合テスト" });
                await db.SaveChangesAsync();
            }
            using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
            client.DefaultRequestHeaders.Authorization = new("Bearer", "Writer");
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(ImageUploadTestData.CreateBytes("image/png"));
            file.Headers.ContentType = new("image/png"); form.Add(file, "file", "../../canary.png");
            using var accepted = await client.PostAsync("/api/v1/movies/1/images", form);
            Assert.Equal(System.Net.HttpStatusCode.Accepted, accepted.StatusCode);
            var image = await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<MovieCollector.Shared.DTOs.ImageDto>(accepted.Content);
            Assert.Equal("Pending", image!.ProcessingStatus);
            var key = image.Path[(image.Path.IndexOf(store.Options.OutputContainer, StringComparison.Ordinal) + store.Options.OutputContainer.Length + 1)..];
            Assert.Matches($@"^movies/1/{image.Id}-[0-9a-f]{{32}}\.webp$", key);
            var input = store.Blob(store.Options.InputContainer, key);
            Assert.Equal("application/octet-stream", (await input.GetPropertiesAsync()).Value.ContentType);
            var message = store.Event(key, (await input.GetPropertiesAsync()).Value.ETag.ToString());
            using var processor = new ImageUploadProcessor();
            var handler = new ImageConversionHandler(store, processor);
            await handler.HandleAsync(message);
            using var completed = await client.GetAsync(accepted.Headers.Location);
            completed.EnsureSuccessStatusCode();
            var ready = await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<MovieCollector.Shared.DTOs.ImageDto>(completed.Content);
            Assert.Equal("Ready", ready!.ProcessingStatus);
            using var deleted = await client.DeleteAsync($"/api/v1/movies/1/images/{image.Id}");
            Assert.Equal(System.Net.HttpStatusCode.NoContent, deleted.StatusCode);
            await handler.HandleAsync(message);
            Assert.False((await store.Blob(store.Options.OutputContainer, key).ExistsAsync()).Value);
            using var missing = await client.GetAsync(accepted.Headers.Location);
            Assert.Equal(System.Net.HttpStatusCode.NotFound, missing.StatusCode);
        }
        finally { await DeleteAsync(store); }
    }

    private static async Task<ImageJobStorage> CreateAsync()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var store = new ImageJobStorage(Options.Create(new ImageJobOptions
        {
            ConnectionString = Environment.GetEnvironmentVariable("IMAGE_TEST_STORAGE")!,
            InputContainer = "input-" + suffix, OutputContainer = "output-" + suffix,
            StatusContainer = "status-" + suffix, QueueName = "events-" + suffix
        }));
        foreach (var name in new[] { store.Options.InputContainer, store.Options.OutputContainer, store.Options.StatusContainer })
            await store.Blobs.GetBlobContainerClient(name).CreateIfNotExistsAsync();
        await store.Queue.CreateIfNotExistsAsync();
        return store;
    }

    private static async Task DeleteAsync(ImageJobStorage store)
    {
        foreach (var name in new[] { store.Options.InputContainer, store.Options.OutputContainer, store.Options.StatusContainer })
            await store.Blobs.GetBlobContainerClient(name).DeleteIfExistsAsync();
        await store.Queue.DeleteIfExistsAsync();
    }
}
