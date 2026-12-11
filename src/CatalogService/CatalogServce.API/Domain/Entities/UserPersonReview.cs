namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// ユーザーの人物レビュー（評価）情報を表すエンティティ。
    /// </summary>
    public class UserPersonReview
    {
        /// <summary>
        /// ユーザーの識別子（Entra OID）
        /// </summary>
        public Guid UserId { get; set; }

        /// <summary>
        /// 人物の識別子
        /// </summary>
        public long PersonId { get; set; }

        /// <summary>
        /// 評価点数（1〜10）
        /// </summary>
        public int Rating { get; set; }

        /// <summary>
        /// 内部メモ（任意）
        /// </summary>
        public string? InternalNote { get; set; }

        /// <summary>
        /// 関連する人物エンティティ
        /// </summary>
        public Person? Person { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
