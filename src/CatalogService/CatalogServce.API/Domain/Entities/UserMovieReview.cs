namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// ユーザーの映画レビュー（評価）情報を表すエンティティ。
    /// </summary>
    public class UserMovieReview
    {
        /// <summary>
        /// ユーザーの識別子（Entra OID）
        /// </summary>
        public Guid UserId { get; set; }

        /// <summary>
        /// 映画の識別子
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// 評価点数（1〜10）
        /// </summary>
        public int Rating { get; set; }

        /// <summary>
        /// 関連する映画エンティティ
        /// </summary>
        public Movie? Movie { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
