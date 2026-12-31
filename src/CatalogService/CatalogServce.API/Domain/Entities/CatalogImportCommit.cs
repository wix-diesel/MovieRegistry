namespace MovieRegistry.Catalog.API.Domain.Entities;

internal sealed class CatalogImportCommit
{
    /// <summary>依頼時に確定したタスク ID。</summary>
    public Guid TaskId { get; set; }
    /// <summary>タスク内での作品の処理順。</summary>
    public int ItemIndex { get; set; }
    /// <summary>登録を要求した作品の原題。</summary>
    public string? OriginalTitle { get; set; }
    /// <summary>書込みと同時に確定した作品詳細の JSON。</summary>
    public required string Result { get; set; }
}
