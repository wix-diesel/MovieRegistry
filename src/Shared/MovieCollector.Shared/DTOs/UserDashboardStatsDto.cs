namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// ユーザーダッシュボードの統計情報を表す DTO。
    /// </summary>
    public class UserDashboardStatsDto
    {
        /// <summary>
        /// 所有している映画の数
        /// </summary>
        public int OwnedMovieCount { get; set; }

        /// <summary>
        /// ほしい映画（Wishlist）の数
        /// </summary>
        public int WishlistCount { get; set; }

        /// <summary>
        /// 投稿したレビューの数
        /// </summary>
        public int ReviewCount { get; set; }
    }
}
