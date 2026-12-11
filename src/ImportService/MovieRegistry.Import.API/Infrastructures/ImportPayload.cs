namespace MovieRegistry.Import.API.Infrastructures;

internal sealed class ImportPayload
{
    /// <summary>入力を所有するインポートタスクの ID。</summary>
    public Guid TaskId { get; init; }

    /// <summary>シリアライズ済みの UTF-8 JSON。</summary>
    public required byte[] Json { get; init; }
}
