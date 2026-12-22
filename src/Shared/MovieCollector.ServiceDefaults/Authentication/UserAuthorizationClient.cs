using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Identity.Client;
using MovieRegister.MovieRegisterApi;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace MovieCollector.Shared.Authorization;

/// <summary>呼出し側で区別するユーザー向け結果。</summary>
public enum AuthorizationCheckStatus
{
    /// <summary>検証不能。重要操作を 503 で拒否する。</summary>
    Unavailable = 0,
    /// <summary>最新権限の判定で今回の操作が許可された。</summary>
    Allowed,
    /// <summary>必要な権限がない。403 で拒否する。</summary>
    Forbidden,
    /// <summary>ユーザートークンが無効または失効済み。401 で拒否する。</summary>
    InvalidUserToken
}

/// <summary>呼出し側へ返す分類と、判定が確定した場合の詳細。</summary>
/// <param name="Status">認可判定または検証不能の分類。</param>
/// <param name="Decision">監査用の判定。確定しなかった場合は null。</param>
public sealed record AuthorizationCheckResult(AuthorizationCheckStatus Status, AuthorizationCheckDecision? Decision = null)
{
    /// <summary>文書判定が不能だった場合の問題コード。</summary>
    public string? ProblemCode { get; init; }
}

/// <summary>UserManager 向け CCF でのみ送信する最新権限照会クライアント。</summary>
public sealed class UserAuthorizationClient : IFirebaseHumanDocumentChecker
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        MaxDepth = 8
    };

    private readonly HttpClient _http;

    internal UserAuthorizationClient(HttpClient http) => _http = http;

    /// <summary>元の Firebase ID トークンで対話中の操作を照会する。</summary>
    public Task<AuthorizationCheckResult> CheckAsync(string userToken, string action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(userToken);
        if (action is not (CatalogWrite or PersonalBulk or ImportSubmit))
            throw new ArgumentException("最新権限照会の操作が無効です。", nameof(action));
        if (userToken.Length > MaximumBodyBytes)
            return Task.FromResult(new AuthorizationCheckResult(AuthorizationCheckStatus.InvalidUserToken));

        return SendAsync("check", new AuthorizationCheckRequest { UserToken = userToken, Action = action }, ct);
    }

    /// <summary>Register が読み出した保存済みの人間タスクに対し、実行直前に照会する。</summary>
    public Task<AuthorizationCheckResult> CheckTaskAsync(Guid taskId, Guid actorId, long version, CancellationToken ct = default)
    {
        if (taskId == Guid.Empty || actorId == Guid.Empty || version is < 1 or > MaximumVersion)
            throw new ArgumentException("保存済みタスクの認可情報が無効です。");

        return SendAsync("check-task", new TaskAuthorizationCheckRequest(taskId, actorId, version, ImportExecute), ct);
    }

    /// <summary>元の Firebase ID トークンだけを転送し、本人の文書対応状況を確認する。</summary>
    public async Task<DocumentAuthorizationStatus> CheckDocumentsAsync(string userToken, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(userToken) || userToken.Length > MaximumBodyBytes)
            return DocumentAuthorizationStatus.InvalidUserToken;

        var body = JsonSerializer.SerializeToUtf8Bytes(new DocumentAuthorizationCheckRequest { UserToken = userToken }, Json);
        if (body.Length > MaximumBodyBytes)
            return DocumentAuthorizationStatus.InvalidUserToken;

        try
        {
            using var response = await PostAsync(CheckDocumentsPath, body, ct);
            if (response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var decision = await response.Content.ReadFromJsonAsync<DocumentAuthorizationCheckDecision>(Json, ct);
                return decision switch
                {
                    { Allowed: true, Reason: Allowed } => DocumentAuthorizationStatus.Allowed,
                    { Allowed: false, Reason: DocumentActionRequired } => DocumentAuthorizationStatus.ActionRequired,
                    _ => DocumentAuthorizationStatus.Unavailable
                };
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && await HasProblemCodeAsync(response, InvalidUserToken, ct))
                return DocumentAuthorizationStatus.InvalidUserToken;
            if (response.StatusCode == HttpStatusCode.Forbidden && await HasProblemCodeAsync(response, Denied, ct))
                return DocumentAuthorizationStatus.Forbidden;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or MsalException or
                                   InvalidOperationException or FormatException or OperationCanceledException)
        {
            // トークンや応答本文を含む例外を伝播・記録しない。
            ct.ThrowIfCancellationRequested();
        }

        return DocumentAuthorizationStatus.Unavailable;
    }

    /// <summary>認証済み本人の相互フレンドを再照会する。確認不能の場合は空リストと区別して null を返す。</summary>
    public async Task<FriendIdentity[]?> GetFriendsAsync(string userToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userToken) || userToken.Length > MaximumBodyBytes)
            return null;

        var body = JsonSerializer.SerializeToUtf8Bytes(new AuthorizationCheckRequest
        {
            UserToken = userToken, Action = "friends.read"
        }, Json);
        if (body.Length > MaximumBodyBytes) return null;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "friends")
            {
                Content = new ByteArrayContent(body) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } }
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_http.Timeout);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK ||
                response.Content.Headers.ContentType?.MediaType != "application/json")
                return null;

            // 権限照会の単一結果より大きい一覧にも上限を設ける。
            await response.Content.LoadIntoBufferAsync(1024 * 1024, timeout.Token);
            var friends = await response.Content.ReadFromJsonAsync<FriendIdentity[]>(Json, timeout.Token);
            return friends?.All(f => f is not null && f.UserId != Guid.Empty && !string.IsNullOrWhiteSpace(f.DisplayName)) == true
                ? friends : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or MsalException or
                                   InvalidOperationException or FormatException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    private async Task<AuthorizationCheckResult> SendAsync<T>(string path, T request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var body = JsonSerializer.SerializeToUtf8Bytes(request, Json);
        if (body.Length > MaximumBodyBytes)
            return new(AuthorizationCheckStatus.InvalidUserToken);

        try
        {
            using var response = await PostAsync(path, body, ct);
            if (response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var decision = await response.Content.ReadFromJsonAsync<AuthorizationCheckDecision>(Json, ct);
                if (decision is { DecisionId: var id } && id != Guid.Empty)
                {
                    if (decision is { Allowed: true, Reason: Allowed, CurrentVersion: > 0 and <= MaximumVersion } &&
                        (request is not TaskAuthorizationCheckRequest task || task.Version == decision.CurrentVersion))
                        return new(AuthorizationCheckStatus.Allowed, decision);
                    if (decision is { Allowed: false, Reason: Denied, CurrentVersion: null })
                        return new(AuthorizationCheckStatus.Forbidden, decision);
                    if (request is AuthorizationCheckRequest &&
                        decision is { Allowed: false, Reason: DocumentActionRequired, CurrentVersion: null })
                        return new(AuthorizationCheckStatus.Forbidden, decision);
                }
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && await HasProblemCodeAsync(response, InvalidUserToken, ct))
                return new(AuthorizationCheckStatus.InvalidUserToken);
            if (request is AuthorizationCheckRequest && response.StatusCode == HttpStatusCode.ServiceUnavailable &&
                await HasProblemCodeAsync(response, DocumentsUnavailable, ct))
                return new(AuthorizationCheckStatus.Unavailable) { ProblemCode = DocumentsUnavailable };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or MsalException or
                                   InvalidOperationException or FormatException or OperationCanceledException)
        {
            // 外部応答や生トークンを含む可能性がある例外を伝播・記録しない。
            ct.ThrowIfCancellationRequested();
        }

        return new(AuthorizationCheckStatus.Unavailable);
    }

    private async Task<HttpResponseMessage> PostAsync(string path, byte[] body, CancellationToken ct)
    {
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return await _http.PostAsync(path, content, ct);
    }

    private static async Task<bool> HasProblemCodeAsync(HttpResponseMessage response, string expected, CancellationToken ct)
    {
        if (response.Content.Headers.ContentType?.MediaType != "application/problem+json")
            return false;

        using var problem = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct),
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 });
        return problem.RootElement.ValueKind == JsonValueKind.Object &&
            problem.RootElement.TryGetProperty("code", out var code) &&
            code.ValueKind == JsonValueKind.String && code.ValueEquals(expected);
    }
}

/// <summary>最新権限専用の接続設定と短い照会予算を登録する。</summary>
public static class UserAuthorizationClientRegistration
{
    private const string Target = "UserAuthorization";

    /// <summary>UserManager 専用クライアントを明示登録する。</summary>
    public static IServiceCollection AddUserAuthorizationClient(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        var clientBuilder = services.AddEntraM2MHttpClient(Target, configuration, environment);
        // 各照会には専用の時間上限を使い、共通の自動再試行を適用しない。
#pragma warning disable EXTEXP0001
        clientBuilder.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        clientBuilder.RemoveAllLoggers()
            .ConfigureHttpClient(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(8);
                client.MaxResponseContentBufferSize = MaximumBodyBytes;
            });
        services.AddTransient(sp => new UserAuthorizationClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient(Target)));
        services.AddTransient<IFirebaseHumanDocumentChecker>(sp => sp.GetRequiredService<UserAuthorizationClient>());
        return services;
    }
}
