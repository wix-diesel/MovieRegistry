namespace MovieRegistry.Import.API.Infrastructures;

internal sealed class ImportTaskItem
{
    internal static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>入力を所有するインポートタスク。</summary>
    public Guid TaskId { get; set; }
    /// <summary>入力内での処理順。</summary>
    public int ItemIndex { get; set; }
    /// <summary>確定した作品別結果の JSON。</summary>
    public required string Result { get; set; }
}
