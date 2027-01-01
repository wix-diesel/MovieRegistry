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
