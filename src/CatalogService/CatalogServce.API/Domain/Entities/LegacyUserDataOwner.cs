namespace MovieRegistry.Catalog.API.Domain.Entities;

/// <summary>UserManager内部IDと不変な旧個人データ所有者IDの対応。</summary>
public sealed class LegacyUserDataOwner
{
    private LegacyUserDataOwner() { }

    /// <summary>確認済みの旧所有者対応を作成する。</summary>
    public LegacyUserDataOwner(Guid appUserId, Guid dataOwnerId)
    {
        if (appUserId == Guid.Empty) throw new ArgumentException("内部IDは必須です。", nameof(appUserId));
        if (dataOwnerId == Guid.Empty) throw new ArgumentException("所有者IDは必須です。", nameof(dataOwnerId));
        AppUserId = appUserId;
        DataOwnerId = dataOwnerId;
        CreatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>UserManagerの不変な内部ID。</summary>
    public Guid AppUserId { get; private set; }

    /// <summary>既存個人データで使用する旧Entra OID。</summary>
    public Guid DataOwnerId { get; private set; }

    /// <summary>対応を投入したUTC日時。</summary>
    public DateTimeOffset CreatedAt { get; private set; }
}
