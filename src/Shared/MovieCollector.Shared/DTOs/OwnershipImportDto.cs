namespace MovieCollector.Shared.DTOs;

/// <summary>所有映画の一括登録に使う入力です。</summary>
public class OwnershipImportItemDto
{
    /// <summary>元の入力位置を識別する番号です。</summary>
    public int InputIndex { get; set; }

    /// <summary>ID の種類（Registry、Tmdb、Imdb）です。</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>指定種別の映画 ID です。</summary>
    public string Id { get; set; } = string.Empty;
}

/// <summary>最大500件の所有映画登録リクエストです。</summary>
public class OwnershipImportRequestDto
{
    /// <summary>確認または登録する入力一覧です。</summary>
    public List<OwnershipImportItemDto> Items { get; set; } = new();
}

/// <summary>入力ごとの確認・登録結果です。</summary>
public class OwnershipImportResultDto
{
    /// <summary>元の入力位置です。</summary>
    public int InputIndex { get; set; }

    /// <summary>指定された ID の種類です。</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>指定された映画 ID です。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>解決した内部 ID です。数値精度を保つため文字列で返します。</summary>
    public string? MovieId { get; set; }

    /// <summary>映画タイトルです。</summary>
    public string? Title { get; set; }

    /// <summary>公開年です。</summary>
    public int? ReleaseYear { get; set; }

    /// <summary>Ready、Added、AlreadyOwned、Duplicate、NotFound、Invalid、Ambiguous のいずれかです。</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>重複元の入力番号です。</summary>
    public int? DuplicateOf { get; set; }

    /// <summary>判定結果の説明です。</summary>
    public string? Message { get; set; }
}
