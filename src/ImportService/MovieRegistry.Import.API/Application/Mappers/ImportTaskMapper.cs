using System.Text.Json;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Domain.Entities;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Import.API.Application.Mappers;

/// <summary>
/// <see cref="ImportTask"/> と <see cref="ImportTaskStatusResponseDto"/> の変換を行うマッパー。
/// </summary>
[Mapper]
public partial class ImportTaskMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // 基本フィールド（TaskId / Status / CreatedAt / UpdatedAt）を Mapperly で自動マッピングする。
    // SuccessCount / FailureCount / SkipCount / Results はビジネスロジックが伴うため、
    // ToResponse / ToDetailResponse メソッドで明示的に設定する。
    [MapperIgnoreTarget(nameof(ImportTaskStatusResponseDto.SuccessCount))]
    [MapperIgnoreTarget(nameof(ImportTaskStatusResponseDto.FailureCount))]
    [MapperIgnoreTarget(nameof(ImportTaskStatusResponseDto.SkipCount))]
    [MapperIgnoreTarget(nameof(ImportTaskStatusResponseDto.Results))]
    [MapperIgnoreSource(nameof(ImportTask.ActorKind))]
    [MapperIgnoreSource(nameof(ImportTask.RequestedByAppUserId))]
    [MapperIgnoreSource(nameof(ImportTask.RequestedByClientId))]
    [MapperIgnoreSource(nameof(ImportTask.RequestedClaimsVersion))]
    [MapperIgnoreSource(nameof(ImportTask.BroadcastReceipt))]
    [MapperIgnoreTarget(nameof(ImportTaskStatusResponseDto.Broadcast))]
    [MapperIgnoreTarget(nameof(ImportTaskStatusResponseDto.BroadcastRows))]
    private partial ImportTaskStatusResponseDto MapBase(ImportTask task);

    /// <summary>
    /// <see cref="ImportTask"/> を一覧表示用の <see cref="ImportTaskStatusResponseDto"/> に変換する。
    /// Results は常に null。SuccessCount / FailureCount / SkipCount は Completed 状態のときのみ設定する。
    /// </summary>
    public ImportTaskStatusResponseDto ToResponse(ImportTask task)
    {
        var response = MapBase(task);
        if (task.BroadcastReceipt is not null)
            response.Broadcast = JsonSerializer.Deserialize<BroadcastImportReceipt>(task.BroadcastReceipt, JsonOptions);
        if (task.Status == ImportTaskStatus.Completed)
        {
            response.SuccessCount = task.SuccessCount;
            response.FailureCount = task.FailureCount;
            response.SkipCount = task.SkipCount ?? 0;
        }
        return response;
    }

    /// <summary>
    /// <see cref="ImportTask"/> を詳細表示用の <see cref="ImportTaskStatusResponseDto"/> に変換する。
    /// Results には呼び出し元で事前にデシリアライズ済みのデータを渡す。
    /// SuccessCount / FailureCount / SkipCount は Completed 状態のときのみ設定する。
    /// </summary>
    public ImportTaskStatusResponseDto ToDetailResponse(ImportTask task, IReadOnlyList<ImportItemResultDto>? results)
    {
        var response = ToResponse(task);
        response.Results = task.Status == ImportTaskStatus.Completed ? results : null;
        return response;
    }
}
