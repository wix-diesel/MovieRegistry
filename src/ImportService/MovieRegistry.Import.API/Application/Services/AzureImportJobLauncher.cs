using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Azure.Core;
using Azure.Identity;
using DotNext;

namespace MovieRegistry.Import.API.Application.Services;

internal sealed class AzureImportJobLauncher(HttpClient client, TokenCredential identity, ImportJobAzureSettings settings)
    : IImportJobLauncher, IDisposable
{
    internal const string ApiVersion = "2025-07-01";
    private static readonly TokenRequestContext ArmScope = new(["https://management.azure.com/.default"]);

    /// <inheritdoc />
    public async Task<Result<bool>> LaunchAsync(Guid taskId, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var sent = false;
        try
        {
            var token = await identity.GetTokenAsync(ArmScope, timeout.Token);
            using var read = Request(HttpMethod.Get, "", token.Token);
            using var definition = await client.SendAsync(read, timeout.Token);
            definition.EnsureSuccessStatusCode();
            var template = (await definition.Content.ReadFromJsonAsync<JsonNode>(timeout.Token))?["properties"]?["template"];
            if (template?["containers"] is not JsonArray containers ||
                containers.SingleOrDefault(container => (string?)container?["name"] == "import") is not JsonObject worker ||
                worker["args"] is not JsonArray arguments ||
                arguments.Count != 3 || (string?)arguments[0] != "import" ||
                (string?)arguments[1] != "--task-id" || (string?)arguments[2] != Guid.Empty.ToString("D"))
                return Result.FromException<bool>(new ImportJobLaunchException(false));

            arguments[2] = taskId.ToString("D");
            var executionTemplate = new JsonObject { ["containers"] = containers.DeepClone() };
            if (template["initContainers"] is { } initContainers)
                executionTemplate["initContainers"] = initContainers.DeepClone();

            using var start = Request(HttpMethod.Post, "/start", token.Token);
            start.Content = JsonContent.Create(executionTemplate);
            sent = true;
            using var response = await client.SendAsync(start, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.OK)
                return Result.FromValue(true);
            return Result.FromException<bool>(new ImportJobLaunchException(
                (int)response.StatusCode >= 500 || response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.Conflict));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or AuthenticationFailedException or
                                   InvalidOperationException or System.Text.Json.JsonException or OperationCanceledException)
        {
            return Result.FromException<bool>(new ImportJobLaunchException(sent));
        }
    }

    /// <inheritdoc />
    public void Dispose() => client.Dispose();

    private HttpRequestMessage Request(HttpMethod method, string suffix, string token)
    {
        var request = new HttpRequestMessage(method, settings.JobPath + suffix + "?api-version=" + ApiVersion);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
}

internal sealed class ImportJobLaunchException(bool outcomeUnknown) : Exception("Azure ジョブの起動を確認できませんでした。")
{
    internal bool OutcomeUnknown { get; } = outcomeUnknown;
}

internal sealed record ImportJobAzureSettings(string JobPath)
{
    internal static ImportJobAzureSettings FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection("ImportJob:Azure");
        if (!Guid.TryParse(section["SubscriptionId"], out var subscription) || subscription == Guid.Empty ||
            section["ResourceGroupName"] is not { } group || !Regex.IsMatch(group, @"\A[a-zA-Z0-9_.()-]{1,90}\z") || group.EndsWith('.') ||
            section["JobName"] is not { } job || !Regex.IsMatch(job, @"\A[a-z][a-z0-9-]{0,31}\z"))
            throw new InvalidOperationException("ImportJob:Azure の SubscriptionId、ResourceGroupName、JobName を設定してください。");

        return new($"/subscriptions/{subscription:D}/resourceGroups/{group}/providers/Microsoft.App/jobs/{job}");
    }
}
