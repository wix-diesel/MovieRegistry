using MovieCollector.Shared.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>入力本文や検索条件を含めず内部書込みの結果を記録する。</summary>
/// <param name="logger">監査先。</param>
public sealed class CatalogWriteAuditFilter(ILogger<CatalogWriteAuditFilter> logger) : IAsyncResourceFilter
{
    /// <summary>許可済みサービスの書込みと入力拒否・障害を記録する。</summary>
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (!HttpMethods.IsPost(context.HttpContext.Request.Method) && !HttpMethods.IsPut(context.HttpContext.Request.Method)) { await next(); return; }
        ResourceExecutedContext? result = null;
        try { result = await next(); }
        finally
        {
            var http = context.HttpContext;
            var status = result?.Exception is not null && !result.ExceptionHandled ? 500
                : (result?.Result as StatusCodeResult)?.StatusCode ?? http.Response.StatusCode;
            var actor = http.Items.ContainsKey(typeof(ImportTaskContext)) ? "Human"
                : http.Request.Headers.ContainsKey(ImportTaskContext.HeaderName) || status == StatusCodes.Status403Forbidden
                    ? "Unverified" : "Service";
            logger.LogInformation("内部カタログ監査 Client={Client} Subject={Subject} Operation={Operation} Resource={Resource} ResourceId={ResourceId} Actor={Actor} Status={Status}",
                http.User.Identity?.Name, http.User.FindFirst("sub")?.Value, http.Request.Method,
                context.ActionDescriptor.AttributeRouteInfo?.Template, http.Request.RouteValues["id"], actor, status);
        }
    }
}
