using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MovieCollector.Shared.Authorization;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

internal sealed record CatalogTaskCallers(IReadOnlySet<Guid> Human, IReadOnlySet<Guid> Service);

internal sealed class CatalogTaskContextFilter(CatalogTaskCallers callers, IHttpClientFactory httpClients) : IAsyncResourceFilter
{
    /// <summary>書込み前に caller を分類し、人間の実行権限を Register へ照会する。</summary>
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var hasContext = http.Request.Headers.TryGetValue(ImportTaskContext.HeaderName, out var header);
        if (HttpMethods.IsGet(http.Request.Method))
        {
            if (hasContext) context.Result = new BadRequestResult();
            else await next();
            return;
        }

        if (!Guid.TryParse(http.User.Identity?.Name, out var clientId))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        if (callers.Service.Contains(clientId))
        {
            if (hasContext) context.Result = new BadRequestResult();
            else await next();
            return;
        }

        if (!callers.Human.Contains(clientId) || !hasContext)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
            return;
        }

        if (header.Count != 1 || !ImportTaskContext.TryParse(header[0], out var task))
        {
            context.Result = new BadRequestResult();
            return;
        }

        var status = await CheckAsync(task, http.RequestAborted);
        if (status == HttpStatusCode.NoContent)
        {
            http.Items[typeof(ImportTaskContext)] = true;
            await next();
            return;
        }

        context.Result = new StatusCodeResult((int)status);
    }

    private async Task<HttpStatusCode> CheckAsync(ImportTaskContext task, CancellationToken ct)
    {
        try
        {
            using var client = httpClients.CreateClient("ImportTaskAuthorization");
            using var request = new HttpRequestMessage(HttpMethod.Post, "check");
            request.Headers.Add(ImportTaskContext.HeaderName, task.ToString());
            using var response = await client.SendAsync(request, ct);
            ct.ThrowIfCancellationRequested();
            if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Forbidden)
                return response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or Microsoft.Identity.Client.MsalException or
                                   InvalidOperationException or OperationCanceledException)
        {
            // 外部応答の例外とコンテキストをログへ出力しない。
            ct.ThrowIfCancellationRequested();
        }
        return HttpStatusCode.ServiceUnavailable;
    }
}
