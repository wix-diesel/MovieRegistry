using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Tests.Services;
using Moq;

namespace MovieCollector.Tests.Integration;

/// <summary>実際の HTTP パイプラインで画像アップロードの制限を検証する。</summary>
public sealed class ImageUploadTests : IClassFixture<MovieCollectorApiFactory>
{
    private readonly MovieCollectorApiFactory _factory;

    /// <summary>テストホストを受け取る。</summary>
    public ImageUploadTests(MovieCollectorApiFactory factory) => _factory = factory;

    /// <summary>アップロードを 202 と状態確認先付きで受け付ける。</summary>
    [Theory]
    [InlineData("movies")]
    [InlineData("persons")]
    public async Task UploadReturnsAccepted(string collection)
    {
        var dispatcher = new Mock<IImageUploadDispatcher>();
        dispatcher.Setup(d => d.StageAsync(It.IsAny<Stream>(), "image/png", collection, 1,
            It.IsAny<Image>(), It.IsAny<CancellationToken>())).ReturnsAsync("https://storage.example.com/image.webp");
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IImageUploadDispatcher>();
            services.AddSingleton(dispatcher.Object);
        }));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>(); db.Database.EnsureCreated();
            if (collection == "movies") db.Movies.Add(new Movie { Id = 1, Title = "テスト" });
            else db.Persons.Add(new Person { Id = 1, Name = "テスト" });
            await db.SaveChangesAsync();
        }
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", "Writer");
        using var form = CreateForm(ImageUploadTestData.CreateBytes("image/png"));
        using var response = await client.PostAsync($"/api/v1/{collection}/1/images", form);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains("/processing", response.Headers.Location!.ToString());
        var image = await response.Content.ReadFromJsonAsync<MovieCollector.Shared.DTOs.ImageDto>();
        Assert.Equal("Pending", image!.ProcessingStatus);

        dispatcher.Setup(d => d.GetAsync(image.Id, It.IsAny<CancellationToken>())).ReturnsAsync(image);
        client.DefaultRequestHeaders.Authorization = null;
        using var unauthorized = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "User");
        using var status = await client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
    }

    /// <summary>非対応 MIME を拒否し、Reader にはアップロードを許可しない。</summary>
    [Theory]
    [InlineData("movies", "Writer", HttpStatusCode.BadRequest)]
    [InlineData("persons", "Writer", HttpStatusCode.BadRequest)]
    [InlineData("movies", "User", HttpStatusCode.Forbidden)]
    [InlineData("persons", "User", HttpStatusCode.Forbidden)]
    public async Task InvalidOrUnauthorizedUploadIsRejected(string collection, string user, HttpStatusCode expected)
    {
        using var client = _factory.CreateTestClient(user);
        using var form = CreateForm([1], "image/svg+xml");
        using var response = await client.PostAsync($"/api/v1/{collection}/1/images", form);
        Assert.Equal(expected, response.StatusCode);
    }

    /// <summary>multipart のファイル上限をフォームの読み込み時に適用する。</summary>
    [Theory]
    [InlineData("movies")]
    [InlineData("persons")]
    public async Task MultipartFileSizeIsLimited(string collection)
    {
        using var client = _factory.CreateTestClient("Writer");
        using var form = CreateForm(new byte[ImageUploadLimits.MaxFileBytes + 1]);
        using var response = await client.PostAsync($"/api/v1/{collection}/1/images", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>映画と人物で受付枠を共有し、超過リクエストを待機させず 429 で拒否する。</summary>
    [Fact]
    public async Task ConcurrentUploadsAreRejectedBeforeConversion()
    {
        var processor = new BlockingProcessor();
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IImageUploadDispatcher>();
            services.AddSingleton<IImageUploadDispatcher>(processor);
        }));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "Writer");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>(); db.Database.EnsureCreated();
            db.Movies.Add(new Movie { Id = 1, Title = "テスト" }); db.Persons.Add(new Person { Id = 1, Name = "テスト" });
            await db.SaveChangesAsync();
        }
        using var firstForm = CreateForm([1]);
        using var secondForm = CreateForm([1]);
        var first = client.PostAsync("/api/v1/movies/1/images", firstForm);
        await processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = client.PostAsync("/api/v1/persons/1/images", secondForm);
        try
        {
            await processor.BothEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var thirdForm = CreateForm([1]);
            using var response = await client.PostAsync("/api/v1/movies/1/images", thirdForm);
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
            Assert.Equal(2, processor.Calls);
        }
        finally
        {
            processor.Release.TrySetResult();
            foreach (var response in await Task.WhenAll(first, second))
            {
                response.Dispose();
            }
        }
        using var afterForm = CreateForm([1]);
        using var after = await client.PostAsync("/api/v1/movies/1/images", afterForm);
        Assert.Equal(HttpStatusCode.BadRequest, after.StatusCode);
        Assert.Equal(3, processor.Calls);
    }

    private static MultipartFormDataContent CreateForm(byte[] bytes, string contentType = "image/png")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", "image.png");
        return form;
    }

    private sealed class BlockingProcessor : IImageUploadDispatcher
    {
        /// <summary>2 件の変換開始を通知する。</summary>
        public TaskCompletionSource FirstEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>2 件の処理開始を通知する。</summary>
        public TaskCompletionSource BothEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>処理の再開を通知する。</summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        /// <inheritdoc />
        public Task<MovieCollector.Shared.DTOs.ImageDto?> GetAsync(long imageId, CancellationToken cancellationToken = default) => Task.FromResult<MovieCollector.Shared.DTOs.ImageDto?>(null);
        /// <summary>呼び出し回数。</summary>
        public int Calls => Volatile.Read(ref _calls);

        /// <inheritdoc />
        public async Task<string> StageAsync(Stream input, string contentType, string folder, long entityId, Image image, CancellationToken cancellationToken = default)
        {
            var count = Interlocked.Increment(ref _calls);
            if (count == 1) FirstEntered.TrySetResult();
            if (count == 2)
            {
                BothEntered.TrySetResult();
            }
            await Release.Task.WaitAsync(cancellationToken);
            throw new ArgumentException("テスト用の変換失敗");
        }
    }
}
