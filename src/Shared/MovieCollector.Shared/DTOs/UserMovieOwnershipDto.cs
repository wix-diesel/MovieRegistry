namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// ユーザーの映画所有情報を表す DTO。
    /// </summary>
    public class UserMovieOwnershipDto
    {
        public Guid UserId { get; set; }

        public long MovieId { get; set; }

        /// <summary>
        /// 所有メモ（任意入力、最大500文字）
        /// </summary>
        public string? Memo { get; set; }
    }

    /// <summary>
    /// ユーザーの映画所有情報の作成・更新リクエストを表す DTO。
    /// </summary>
    public class UpsertUserMovieOwnershipDto
    {
        /// <summary>
        /// 所有メモ（任意入力、最大500文字）
        /// </summary>
        public string? Memo { get; set; }
    }

    /// <summary>
    /// 一括登録における MovieCollector 映画 ID ごとの登録アイテム。
    /// </summary>
    public class BulkMovieOwnershipItem
    {
        /// <summary>
        /// MovieCollector の映画 ID。
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// 所有メモ（任意入力、最大500文字）
        /// </summary>
        public string? Memo { get; set; }
    }

    /// <summary>
    /// 一括登録における TMDB 映画 ID ごとの登録アイテム。
    /// </summary>
    public class BulkTmdbOwnershipItem
    {
        /// <summary>
        /// TMDB の映画 ID。
        /// </summary>
        public string TmdbId { get; set; } = string.Empty;

        /// <summary>
        /// 所有メモ（任意入力、最大500文字）
        /// </summary>
        public string? Memo { get; set; }
    }

    /// <summary>
    /// MovieCollector 内部 ID による映画所有情報の一括登録リクエストを表す DTO。
    /// </summary>
    public class BulkUpsertMovieOwnershipByMovieIdDto
    {
        /// <summary>
        /// 登録対象の映画 ID とメモのリスト。
        /// </summary>
        public List<BulkMovieOwnershipItem> Items { get; set; } = new();
    }

    /// <summary>
    /// TMDB ID による映画所有情報の一括登録リクエストを表す DTO。
    /// </summary>
    public class BulkUpsertMovieOwnershipByTmdbIdDto
    {
        /// <summary>
        /// 登録対象の TMDB 映画 ID とメモのリスト。
        /// </summary>
        public List<BulkTmdbOwnershipItem> Items { get; set; } = new();
    }

    /// <summary>
    /// 映画所有情報の一括登録結果を表す DTO。
    /// </summary>
    public class BulkUpsertMovieOwnershipResultDto
    {
        /// <summary>
        /// 正常に登録または更新された所有情報のリスト。
        /// </summary>
        public List<UserMovieOwnershipDto> Succeeded { get; set; } = new();

        /// <summary>
        /// 映画が見つからなかったため処理できなかった ID のリスト（文字列形式）。
        /// </summary>
        public List<string> NotFound { get; set; } = new();
    }
}
