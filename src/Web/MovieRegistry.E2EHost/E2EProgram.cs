using System.Collections.Concurrent;
using UserManager.Cosmos;

namespace MovieRegistry.E2EHost;

internal static class E2EProgram
{
    internal static async Task Main(string[] args)
    {
        // 最小ホストのサービス登録時にも、実環境の接続設定を読み込ませない。
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["ConnectionStrings__DefaultConnection"] = "Server=unused;Database=e2e;Trusted_Connection=True",
            ["ConnectionStrings__ImportTasks"] = "Server=unused;Database=e2e;Trusted_Connection=True",
            ["ConnectionStrings__Redis"] = "",
            ["BlobStorage__ConnectionString"] = "UseDevelopmentStorage=true",
            ["Migrations__RunOnStartup"] = "false",
            ["Logging__LogLevel__Default"] = "Warning",
        }) Environment.SetEnvironmentVariable(key, value);
        var emulator = args is ["--auth-emulator"];
        var sourceRoot = FindSourceRoot();
        var certificate = Environment.GetEnvironmentVariable("USERMANAGER_COSMOS_TEST_CERT") ??
            throw new InvalidOperationException("UserManager の Cosmos DB Emulator 証明書を指定してください。");
        var port = Environment.GetEnvironmentVariable("USERMANAGER_COSMOS_PORT") ?? "18081";
        using var cosmos = UserManagerCosmosClient.CreateEmulator(new Uri($"https://localhost:{port}/"), certificate);
        var response = await cosmos.CreateDatabaseAsync($"usermanager-e2e-{Guid.NewGuid():N}");
        var database = response.Database;
        var scenarios = new ConcurrentDictionary<string, Scenario>();
        var builder = WebApplication.CreateBuilder(emulator ? [] : args);
        builder.WebHost.UseUrls(emulator ? "http://127.0.0.1:5200" : "http://127.0.0.1:5199");
        var app = builder.Build();
        app.MapGet("/__test/health", () => Results.Ok(new { ready = true }));
        app.MapGet("/__test/pixel.png", () => Results.File(TestImages.Pixel, "image/png"));
        app.MapPost("/__test/scenarios", async (bool? friendsEnabled) =>
        {
            var container = (await database.CreateContainerAsync(Guid.NewGuid().ToString("N"), "/pk")).Container;
            Scenario? scenario = null;
            try
            {
                scenario = new Scenario(sourceRoot, emulator, friendsEnabled == true, container);
                await scenario.InitializeAsync();
                scenarios[scenario.Id] = scenario;
                return Results.Ok(scenario.Describe());
            }
            catch
            {
                if (scenario is null)
                    await container.DeleteContainerAsync();
                else
                    await scenario.DisposeAsync();
                throw;
            }
        });
        app.MapDelete("/__test/scenarios/{id}", async (string id) =>
        {
            if (scenarios.TryRemove(id, out var scenario)) await scenario.DisposeAsync();
            return Results.NoContent();
        });
        app.MapGet("/__test/assets/{id}/{**key}", async (string id, string key) =>
        {
            if (!scenarios.TryGetValue(id, out var scenario)) return Results.NotFound();
            var file = await scenario.Images.DownloadAsync(Uri.UnescapeDataString(key));
            return file is null ? Results.NotFound() : Results.File(file.Value.Stream, file.Value.ContentType);
        });
        app.MapFallback("/{**path}", async context =>
        {
            var token = context.Request.Headers.Authorization.ToString().Replace("Bearer ", "", StringComparison.Ordinal);
            var scenarioId = emulator || string.IsNullOrEmpty(token)
                ? context.Request.Cookies["e2e-scenario"] ?? ""
                : token.Split(':')[0];
            if (!scenarios.TryGetValue(scenarioId, out var scenario))
            {
                context.Response.StatusCode = 401;
                return;
            }
            var path = context.Request.Path.Value ?? "/";
            var client = scenario.CollectorClient;
            if (path.StartsWith("/user-api/", StringComparison.Ordinal)) { client = scenario.UserClient; path = path[9..]; }
            else if (path.StartsWith("/register-api/", StringComparison.Ordinal)) { client = scenario.RegisterClient; path = path[13..]; }
            using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), path + context.Request.QueryString);
            if (context.Request.ContentLength > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
                request.Content = new StreamContent(context.Request.Body);
            foreach (var header in context.Request.Headers)
            {
                if (header.Key is "Host" or "Connection" or "Transfer-Encoding" or "Content-Length") continue;
                if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                    request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
            context.Response.StatusCode = (int)response.StatusCode;
            foreach (var header in response.Headers.Concat(response.Content.Headers))
                if (header.Key is not ("Transfer-Encoding" or "Connection")) context.Response.Headers[header.Key] = header.Value.ToArray();
            await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        });
        try { await app.RunAsync(); }
        finally
        {
            foreach (var scenario in scenarios.Values)
                await scenario.DisposeAsync();
            await database.DeleteAsync();
        }
    }

    private static string FindSourceRoot()
    {
        for (var directory = new DirectoryInfo(Environment.CurrentDirectory); directory is not null; directory = directory.Parent)
        {
            var source = Path.Combine(directory.FullName, "src");
            var catalogProject = Path.Combine(source, "CatalogService", "CatalogServce.API", "CatalogServce.API.csproj");
            if (File.Exists(catalogProject)) return source;
        }
        throw new DirectoryNotFoundException("リポジトリ内から E2E ホストを起動してください。");
    }
}
