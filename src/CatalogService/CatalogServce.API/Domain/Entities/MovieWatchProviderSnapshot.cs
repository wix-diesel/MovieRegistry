namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 映画に紐づく配信情報と取得状態だけをまとめた読み取り用スナップショット。
    /// </summary>
    public class MovieWatchProviderSnapshot
    {
        /// <summary>
        /// 日本で視聴できる配信サービス一覧。
        /// </summary>
        public IReadOnlyList<MovieWatchProvider> WatchProviders { get; init; } = new List<MovieWatchProvider>();

        /// <summary>
        /// 配信情報の取得状態。未取得の場合は null。
        /// </summary>
        public MovieWatchProviderState? WatchProviderState { get; init; }
    }
}