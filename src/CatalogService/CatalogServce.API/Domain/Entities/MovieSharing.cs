namespace MovieRegistry.Catalog.API.Domain.Entities;

/// <summary>所有映画をフレンドに公開することに同意した利用者。</summary>
public sealed class MovieSharingConsent
{
    /// <summary>個人データの保存先。</summary>
    public Guid UserId { get; set; }

    /// <summary>本人が公開に同意した日時。</summary>
    public DateTime EnabledAtUtc { get; set; }
}

/// <summary>所有状態や一括公開の設定が変わっても維持する作品別の共有除外。</summary>
public sealed class MovieSharingExclusion
{
    /// <summary>個人データの保存先。</summary>
    public Guid UserId { get; set; }

    /// <summary>共有しない映画。</summary>
    public long MovieId { get; set; }
}
