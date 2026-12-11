using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.Hosting;

internal sealed class FirebaseSigningKeysUnavailableException : SecurityTokenException
{
    internal FirebaseSigningKeysUnavailableException() : base("Firebase 公開鍵を取得できません。") { }
}

internal sealed class FirebaseSigningKeyCache(IHttpClientFactory clients, TimeProvider clock) : IDisposable
{
    internal const string ClientName = "FirebaseSigningKeys";
    internal const int MaximumResponseBytes = 128 * 1024;
    internal const string PublicKeysUrl = "https://www.googleapis.com/robot/v1/metadata/x509/securetoken@system.gserviceaccount.com";
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private KeySnapshot _snapshot = new(FrozenDictionary<string, SecurityKey>.Empty, DateTimeOffset.MinValue);
    private DateTimeOffset _retryAfter = DateTimeOffset.MinValue;
    private bool _lastRefreshFailed;

    internal async Task<SecurityKey?> GetKeyAsync(string kid)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (clock.GetUtcNow() < snapshot.ExpiresAt && snapshot.Keys.TryGetValue(kid, out var cached)) return cached;
        await _refresh.WaitAsync();
        try
        {
            var now = clock.GetUtcNow();
            snapshot = Volatile.Read(ref _snapshot);
            if (now < snapshot.ExpiresAt && snapshot.Keys.TryGetValue(kid, out cached)) return cached;
            if (now < _retryAfter && (now < snapshot.ExpiresAt || _lastRefreshFailed))
            {
                if (now >= snapshot.ExpiresAt || _lastRefreshFailed) throw new FirebaseSigningKeysUnavailableException();
                return null;
            }
            // 未知 kid と取得障害は全体の最短間隔で抑制し、kid ごとの状態は保持しない。
            _retryAfter = now.AddMinutes(1);
            try
            {
                using var client = clients.CreateClient(ClientName);
                using var response = await client.GetAsync(PublicKeysUrl);
                response.EnsureSuccessStatusCode();
                var control = response.Headers.CacheControl;
                if (control?.MaxAge is not { } maxAge || control.NoCache || control.NoStore) throw new InvalidDataException();
                var receivedAt = clock.GetUtcNow();
                var apparentAge = response.Headers.Date is { } date && receivedAt > date ? receivedAt - date : TimeSpan.Zero;
                var age = response.Headers.Age ?? TimeSpan.Zero;
                var remaining = maxAge - (age > apparentAge ? age : apparentAge);
                if (remaining <= TimeSpan.Zero) throw new InvalidDataException();
                var bytes = await response.Content.ReadAsByteArrayAsync();
                if (bytes.Length > MaximumResponseBytes) throw new InvalidDataException();
                using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
                if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
                var keys = new Dictionary<string, SecurityKey>(StringComparer.Ordinal);
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (keys.Count >= 16 || string.IsNullOrWhiteSpace(property.Name) || property.Name.Length > 256 ||
                        property.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException();
                    using var certificate = X509Certificate2.CreateFromPem(property.Value.GetString()!);
                    using var rsa = certificate.GetRSAPublicKey();
                    if (rsa is null || rsa.KeySize < 2048 || !keys.TryAdd(property.Name,
                        new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = property.Name })) throw new InvalidDataException();
                }
                if (keys.Count == 0) throw new InvalidDataException();
                snapshot = new KeySnapshot(keys.ToFrozenDictionary(StringComparer.Ordinal), receivedAt.Add(remaining));
                // 鍵集合と期限を同時に公開し、読み手は更新中も既存の状態を参照できる。
                Volatile.Write(ref _snapshot, snapshot);
                _lastRefreshFailed = false;
                return snapshot.Keys.GetValueOrDefault(kid);
            }
            catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or
                JsonException or CryptographicException or InvalidDataException or IOException or ArgumentException)
            {
                _lastRefreshFailed = true;
                throw new FirebaseSigningKeysUnavailableException();
            }
        }
        finally { _refresh.Release(); }
    }

    private sealed record KeySnapshot(FrozenDictionary<string, SecurityKey> Keys, DateTimeOffset ExpiresAt);

    /// <summary>公開鍵更新の同期用リソースを解放する。</summary>
    public void Dispose() => _refresh.Dispose();
}
