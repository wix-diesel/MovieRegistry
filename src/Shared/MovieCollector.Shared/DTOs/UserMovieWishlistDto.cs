namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// ユーザーのほしい映画（Wishlist）登録を表す DTO。
    /// </summary>
    public class UserMovieWishlistDto
    {
        public Guid UserId { get; set; }

        public long MovieId { get; set; }

        /// <summary>
        /// Wishlist への登録日時
        /// </summary>
        public DateTime CreatedAt { get; set; }
    }
}
