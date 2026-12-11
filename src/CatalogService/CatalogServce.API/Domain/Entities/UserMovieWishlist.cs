namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// ユーザーのほしい映画（Wishlist）登録を表すエンティティ。
    /// </summary>
    public class UserMovieWishlist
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
        /// Wishlist への登録日時
        /// </summary>
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// 関連する映画エンティティ
        /// </summary>
        public Movie? Movie { get; set; }
    }
}
