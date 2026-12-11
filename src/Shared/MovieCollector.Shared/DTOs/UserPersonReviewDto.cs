namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// ユーザーの人物レビュー（評価）情報を表す DTO。
    /// </summary>
    public class UserPersonReviewDto
    {
        public Guid UserId { get; set; }

        public long PersonId { get; set; }

        /// <summary>
        /// 評価点数（1〜10）
        /// </summary>
        public int Rating { get; set; }

        /// <summary>
        /// 内部メモ（任意）
        /// </summary>
        public string? InternalNote { get; set; }
    }

    /// <summary>
    /// ユーザーの人物レビュー（評価）の作成・更新リクエストを表す DTO。
    /// </summary>
    public class UpsertUserPersonReviewDto
    {
        /// <summary>
        /// 評価点数（1〜10）
        /// </summary>
        public int Rating { get; set; }

        /// <summary>
        /// 内部メモ（任意）
        /// </summary>
        public string? InternalNote { get; set; }
    }
}
