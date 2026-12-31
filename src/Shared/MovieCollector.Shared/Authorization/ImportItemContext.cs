namespace MovieCollector.Shared.Authorization;

/// <summary>実行中のインポートタスク内の作品を識別する。</summary>
public static class ImportItemContext
{
    /// <summary>作品の入力順を渡す内部ヘッダー。</summary>
    public const string HeaderName = "X-MovieRegistry-Import-Item";

    /// <summary>確定済みの作品の登録結果を照会する経路。</summary>
    public const string ReceiptPath = "/internal/v1/catalog/movies/import-receipts/";
}

/// <summary>Catalog DB に確定した作品登録の結果。</summary>
/// <param name="MovieId">登録または更新した作品の ID。</param>
/// <param name="OriginalTitle">登録時の作品名。</param>
public sealed record ImportMovieReceipt(long MovieId, string? OriginalTitle);
