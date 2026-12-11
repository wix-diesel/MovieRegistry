namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// ユーザーの映画所有情報を表すエンティティ。
    /// </summary>
    public class UserMovieOwnership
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
        /// 所有メモ（任意入力、最大500文字）
        /// </summary>
        public string? Memo { get; set; }

        /// <summary>
        /// 関連する映画エンティティ
        /// </summary>
        public Movie? Movie { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
