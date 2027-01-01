using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Azure.Identity;
using Microsoft.Azure.Cosmos;

namespace UserManager.Cosmos;

/// <summary>Azure Cosmos DB 用の共有クライアントを生成する。</summary>
public static class UserManagerCosmosClient
{
    /// <summary>マネージド ID で接続する。呼び出し元がプロセス内でクライアントを再利用し、終了時に破棄する。</summary>
    public static CosmosClient Create(Uri endpoint, string? managedIdentityClientId = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || endpoint.IsLoopback ||
            endpoint.AbsolutePath != "/" || endpoint.Query.Length != 0 ||
            endpoint.Fragment.Length != 0 || endpoint.UserInfo.Length != 0)
        {
            throw new ArgumentException("Cosmos DB アカウントの HTTPS エンドポイントを指定してください。", nameof(endpoint));
        }

        var identity = string.IsNullOrWhiteSpace(managedIdentityClientId)
            ? ManagedIdentityId.SystemAssigned
            : ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId);
        return new CosmosClient(endpoint.AbsoluteUri, new ManagedIdentityCredential(identity), CreateOptions());
    }

    /// <summary>開発用 Emulator の自己署名証明書を明示的に信頼する。</summary>
    public static CosmosClient CreateEmulator(Uri endpoint, string certificatePath)
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps ||
            (!endpoint.IsLoopback && endpoint.Host != "usermanager-cosmos") ||
            endpoint.AbsolutePath != "/" || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
            endpoint.UserInfo.Length != 0)
            throw new ArgumentException("ローカルの Emulator エンドポイントを指定してください。", nameof(endpoint));

        using var certificate = X509Certificate2.CreateFromPem(File.ReadAllText(certificatePath));
        var expected = certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var options = CreateOptions();
        options.HttpClientFactory = () => new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, remote, _, errors) =>
                    remote is not null && (errors & ~(SslPolicyErrors.RemoteCertificateChainErrors |
                        (endpoint.Host == "usermanager-cosmos" ? SslPolicyErrors.RemoteCertificateNameMismatch : SslPolicyErrors.None))) == 0 &&
                    remote.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256) == expected &&
                    remote is X509Certificate2 leaf &&
                    DateTime.UtcNow >= leaf.NotBefore.ToUniversalTime() && DateTime.UtcNow <= leaf.NotAfter.ToUniversalTime()
            }
        });
        return new CosmosClient(endpoint.AbsoluteUri, Convert.ToBase64String(new byte[64]), options);
    }

    internal static CosmosClientOptions CreateOptions() => new()
    {
        ConnectionMode = ConnectionMode.Gateway,
        ConsistencyLevel = ConsistencyLevel.Strong,
        RequestTimeout = TimeSpan.FromSeconds(3),
        MaxRetryAttemptsOnRateLimitedRequests = 2,
        MaxRetryWaitTimeOnRateLimitedRequests = TimeSpan.FromSeconds(2),
        SerializerOptions = new CosmosSerializationOptions
        {
            PropertyNamingPolicy = CosmosPropertyNamingPolicy.CamelCase
        }
    };
}
