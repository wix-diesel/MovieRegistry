using Microsoft.AspNetCore.HttpLogging;
using DotNext;
using MovieRegistry.Catalog.API.Application.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>内部カタログの入力境界と安全なエラー応答を共通化する。</summary>
[ApiController]
[HttpLogging(HttpLoggingFields.None)]
[RequestSizeLimit(1024 * 1024)]
[TypeFilter(typeof(CatalogWriteAuditFilter))]
[TypeFilter(typeof(CatalogTaskContextFilter))]
public abstract class InternalCatalogControllerBase : Controller
{
    /// <summary>一括登録の最大件数。</summary>
    public const int MaxBulkCount = 100;

    /// <summary>契約にない query を拒否し、個人データ指定の黙殺を防ぐ。</summary>
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var allowed = context.ActionDescriptor.Parameters
            .Where(parameter => parameter.BindingInfo?.BindingSource == BindingSource.Query)
            .Select(parameter => parameter.BindingInfo?.BinderModelName ?? parameter.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Request.Query.Any(pair => !allowed.Contains(pair.Key) || pair.Value.Count != 1))
            context.Result = BadRequest("未対応または重複した検索パラメータです。");
    }

    /// <summary>名前を受け取る登録操作の入力を検査する。</summary>
    protected static bool ValidName(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256;

    /// <summary>空・過大・不正な名前を含む一括登録を拒否する。</summary>
    protected static bool ValidNames(List<string>? values) => values is { Count: > 0 and <= MaxBulkCount } && values.All(ValidName);

    /// <summary>サービスの結果を専用 DTO へ投影し、例外や個人データを出力しない。</summary>
    protected IActionResult Respond<T, TResponse>(Result<T> result, Func<T, TResponse> project, bool created = false)
    {
        if (!result.IsSuccessful)
            return result.Error is KeyNotFoundException ? NotFound("カタログ項目が見つかりません。")
                : result.Error is ConflictException ? Conflict("カタログ項目が競合しています。")
                : result.Error is ArgumentException ? BadRequest("カタログ入力が無効です。")
                : StatusCode(StatusCodes.Status503ServiceUnavailable, "カタログ操作に失敗しました。");
        return created ? StatusCode(StatusCodes.Status201Created, project(result.Value)) : Ok(project(result.Value));
    }
}
