using System.Data.Common;
using System.Net;
using DotNext;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Services;

internal sealed class ImportExecutionContext
{
    internal ImportTaskContext? Task { get; set; }
    internal int? ItemIndex { get; set; }
    internal bool IsResuming { get; set; }
}

/// <summary>処理中のタスクの実行権と依頼者の最新権限を照合する。</summary>
public sealed class ImportExecutionAuthorization(IImportTaskRepository repository, UserAuthorizationClient authorization)
{
    internal async Task<Result<bool>> CheckAsync(ImportTaskContext context, CancellationToken ct)
    {
        try
        {
            var task = await repository.GetAsync(context.TaskId, ct);
            if (task is not
                {
                    ActorKind: ImportTaskActorKind.Human, Status: ImportTaskStatus.InProgress,
                    RequestedByAppUserId: { } actor, RequestedByClientId: null,
                    RequestedClaimsVersion: > 0 and <= AuthorizationCheckContract.MaximumVersion and { } version
                } ||
                actor == Guid.Empty || task.ProcessingLeaseId != context.LeaseId ||
                task.ProcessingLeaseExpiresAt is not { } expiry || expiry <= DateTime.UtcNow)
                return Result.FromValue(false);

            var status = (await authorization.CheckTaskAsync(context.TaskId, actor, version, ct)).Status;
            return status switch
            {
                AuthorizationCheckStatus.Allowed => Result.FromValue(true),
                AuthorizationCheckStatus.Forbidden or AuthorizationCheckStatus.InvalidUserToken => Result.FromValue(false),
                _ => Result.FromException<bool>(new ImportRetryableException())
            };
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException)
        {
            return Result.FromException<bool>(new ImportRetryableException());
        }
    }
}

internal sealed class ImportCatalogWriteHandler(ImportExecutionAuthorization authorization) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Method == HttpMethod.Get)
        {
            request.Headers.Remove(ImportTaskContext.HeaderName);
        }
        else if (!request.Headers.TryGetValues(ImportTaskContext.HeaderName, out var values) ||
            values.ToArray() is not [var value] || !ImportTaskContext.TryParse(value, out var context) ||
            !(await authorization.CheckAsync(context, ct)).Value)
            throw new ImportAuthorizationException();

        try
        {
            var response = await base.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            {
                response.Dispose();
                throw new ImportAuthorizationException();
            }
            if ((int)response.StatusCode >= 500 || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
            {
                using (response)
                    throw new ImportRetryableException(ImportRetryableException.GetRetryAfter(response));
            }
            return response;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or Microsoft.Identity.Client.MsalException or InvalidOperationException)
        {
            // サービス間の確認不能を、後続のアイテムが処理を続ける入力エラーと区別する。
            ct.ThrowIfCancellationRequested();
        }
        throw new ImportRetryableException();
    }
}
