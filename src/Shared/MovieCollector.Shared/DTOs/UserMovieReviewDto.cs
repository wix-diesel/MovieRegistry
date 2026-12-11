namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// ユーザーの映画レビュー（評価）情報を表す DTO。
    /// </summary>
    public class UserMovieReviewDto
    {
        public Guid UserId { get; set; }

        public long MovieId { get; set; }

        /// <summary>
        /// 評価点数（1〜10）
        /// </summary>
        public int Rating { get; set; }
    }

    /// <summary>
    /// ユーザーの映画レビュー（評価）の作成・更新リクエストを表す DTO。
    /// </summary>
    public class UpsertUserMovieReviewDto
    {
        /// <summary>
        /// 評価点数（1〜10）
        /// </summary>
        public int Rating { get; set; }
    }
}
