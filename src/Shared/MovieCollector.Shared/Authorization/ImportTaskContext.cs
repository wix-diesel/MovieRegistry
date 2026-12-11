namespace MovieCollector.Shared.Authorization;

/// <summary>Register に保存された処理中タスクを参照するためのコンテキスト。</summary>
/// <param name="TaskId">保存済みタスクの ID。</param>
/// <param name="LeaseId">現在の実行権 ID。</param>
public readonly record struct ImportTaskContext(Guid TaskId, Guid LeaseId)
{
    /// <summary>内部カタログ書込みで使用するヘッダー名。</summary>
    public const string HeaderName = "X-MovieRegistry-Task-Context";

    /// <summary>Register の内部照会経路。</summary>
    public const string Route = "/internal/v1/import-authorization";

    /// <summary>固定長形式で、空・追加属性を含む参照を拒否する。</summary>
    public static bool TryParse(string? value, out ImportTaskContext context)
    {
        context = default;
        if (value is not { Length: 73 } || value[36] != '.' ||
            !Guid.TryParseExact(value.AsSpan(0, 36), "D", out var taskId) || taskId == Guid.Empty ||
            !Guid.TryParseExact(value.AsSpan(37), "D", out var leaseId) || leaseId == Guid.Empty)
            return false;

        context = new(taskId, leaseId);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => $"{TaskId:D}.{LeaseId:D}";
}

/// <summary>最新権限の拒否・確認不能により、インポート全体を停止する。</summary>
public sealed class ImportAuthorizationException()
    : Exception("インポートの実行権限を確認できませんでした。");
