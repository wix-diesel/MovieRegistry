using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace MovieRegistry.Catalog.API.Controllers;

/// <summary>コントローラーが返した例外を、JSON に変換できる汎用エラー応答に置き換える。</summary>
internal sealed class CatalogExceptionResponseFilter(ProblemDetailsFactory problemDetailsFactory) : IResultFilter
{
    /// <inheritdoc />
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not ObjectResult { Value: Exception exception } result)
            return;

        var statusCode = IsDatabaseException(exception) || result.StatusCode is not (>= 400 and <= 599)
            ? StatusCodes.Status500InternalServerError
            : result.StatusCode.Value;
        var problem = problemDetailsFactory.CreateProblemDetails(context.HttpContext, statusCode);
        context.Result = new ObjectResult(problem)
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }

    /// <inheritdoc />
    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private static bool IsDatabaseException(Exception exception)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbException or DbUpdateException)
                return true;
        }

        return false;
    }
}
