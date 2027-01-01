using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Azure.Cosmos;

namespace UserManager.Cosmos.Tests;

/// <summary>Emulator に試験専用 DB を作成し、全テスト終了時に削除する。</summary>
public sealed class CosmosEmulatorFixture : IAsyncLifetime
{
    private readonly string databaseId = $"usermanager-test-{Guid.NewGuid():N}";
    private Database? database;
    private X509Certificate2? certificate;
    internal CosmosClient Client { get; private set; } = null!;

    /// <summary>テストごとに独立したコンテナを作成し、別クライアントからも読み書きできるようにする。</summary>
    internal async Task<(string Id, CosmosStateStore Store)> CreateStoreAsync(CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N");
        var response = await database!.CreateContainerAsync(id, "/pk", cancellationToken: ct);
        return (id, new CosmosStateStore(response.Container));
    }

    internal Task DeleteStoreAsync(string id, CancellationToken ct) => database!.GetContainer(id).DeleteContainerAsync(cancellationToken: ct);

    internal CosmosStateStore GetStore(CosmosClient observer, string id) =>
        new(observer.GetContainer(databaseId, id));

    internal CosmosClient CreateClient()
    {
        var port = Environment.GetEnvironmentVariable("USERMANAGER_COSMOS_PORT") ?? "18081";
        if (!ushort.TryParse(port, out var localPort) || localPort == 0)
            throw new InvalidOperationException("Emulator のポートが不正です。");
        var options = UserManagerCosmosClient.CreateOptions();
        options.HttpClientFactory = () => new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions =
            {
                // 取得した Emulator の自己署名リーフに限定し、ホスト名と有効期間も検証する。
                RemoteCertificateValidationCallback = (_, remote, _, errors) =>
                    remote is not null && (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0 &&
                    remote.Equals(certificate) && DateTime.UtcNow >= certificate!.NotBefore.ToUniversalTime() &&
                    DateTime.UtcNow <= certificate.NotAfter.ToUniversalTime()
            }
        });

        // vNext のローカルテスト用の固定値。SDK が要求するキー形式だけを満たす。
        var emulatorKey = Convert.ToBase64String(new byte[64]);
        return new CosmosClient($"https://localhost:{localPort}/", emulatorKey, options);
    }

    /// <summary>Emulator の証明書だけを信頼して試験データベースを作成する。</summary>
    public async ValueTask InitializeAsync()
    {
        var path = Environment.GetEnvironmentVariable("USERMANAGER_COSMOS_TEST_CERT")
            ?? throw new InvalidOperationException("tools/test-usermanager-cosmos.sh を使用してテストを起動してください。");
        certificate = X509Certificate2.CreateFromPem(File.ReadAllText(path));
        Client = CreateClient();
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        database = (await Client.CreateDatabaseAsync(databaseId, cancellationToken: budget.Token)).Database;
    }

    /// <summary>試験データベースとクライアントを破棄する。</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (database is not null)
                await database.DeleteAsync(cancellationToken: budget.Token);
        }
        finally
        {
            Client?.Dispose();
            certificate?.Dispose();
        }
    }
}
