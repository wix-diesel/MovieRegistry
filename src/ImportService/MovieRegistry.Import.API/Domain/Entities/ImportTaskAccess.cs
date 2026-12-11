namespace MovieRegistry.Import.API.Domain.Entities;

/// <summary>タスク一覧、詳細、取消に共通の参照範囲。</summary>
public sealed class ImportTaskAccess
{
    private ImportTaskAccess(Guid? appUserId, bool unresolvedOnly)
    {
        AppUserId = appUserId;
        UnresolvedOnly = unresolvedOnly;
    }

    internal Guid? AppUserId { get; }
    internal bool UnresolvedOnly { get; }

    /// <summary>指定された人間の依頼者が所有するタスクを参照する。</summary>
    public static ImportTaskAccess ForOwner(ImportTaskRequester requester)
    {
        if (requester.Kind != ImportTaskActorKind.Human ||
            requester.AppUserId.GetValueOrDefault() == Guid.Empty)
        {
            throw new ArgumentException("人間の依頼者 ID が必要です。", nameof(requester));
        }

        return new(requester.AppUserId, unresolvedOnly: false);
    }

    /// <summary>管理者が所有者不明の旧タスクを参照する。</summary>
    public static ImportTaskAccess Unresolved { get; } = new(null, unresolvedOnly: true);
}
