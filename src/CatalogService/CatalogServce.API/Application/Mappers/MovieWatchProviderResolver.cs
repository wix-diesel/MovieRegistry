using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    /// <summary>
    /// 映画エンティティから公開用の配信情報を組み立てるヘルパー。
    /// グループ化・並び順・ロゴ URL の組み立てをここ 1 箇所に閉じ込め、UI 側に規則を持ち出さない。
    /// </summary>
    public class MovieWatchProviderResolver
    {
        /// <summary>ロゴ画像のベース URL の既定値</summary>
        public const string DefaultImageBaseUrl = "https://image.tmdb.org/t/p/original";

        /// <summary>
        /// 提供形態の既定の並び順。追加費用の小さい順に並べる。ここにないキーは末尾へ回す
        /// </summary>
        private static readonly string[] OfferTypeOrder = ["flatrate", "free", "ads", "rent", "buy"];

        /// <summary>
        /// 提供形態の日本語ラベル。未知のキーは TMDB のキーをそのまま表示する
        /// </summary>
        private static readonly Dictionary<string, string> OfferTypeLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["flatrate"] = "定額見放題",
            ["free"] = "無料",
            ["ads"] = "広告付き無料",
            ["rent"] = "レンタル",
            ["buy"] = "購入",
        };

        private readonly string _imageBaseUrl;

        public MovieWatchProviderResolver(IConfiguration configuration)
        {
            var configured = configuration["Tmdb:ImageBaseUrl"];
            _imageBaseUrl = string.IsNullOrWhiteSpace(configured) ? DefaultImageBaseUrl : configured.Trim();
        }

        /// <summary>
        /// 映画に紐づく配信情報を、提供形態ごとにグループ化・整列した DTO へ変換します。
        /// 未取得の場合は空リストと null を返します。
        /// </summary>
        /// <param name="movie">対象の映画（<see cref="Movie.WatchProviders"/> と
        /// <see cref="Movie.WatchProviderState"/> が読み込まれていること）</param>
        public (List<MovieWatchProviderGroupDto> Groups, string? WatchPageUrl) Resolve(Movie movie)
        {
            var watchPageUrl = movie.WatchProviderState?.WatchPageUrl;
            var providers = movie.WatchProviders;
            if (providers is null || providers.Count == 0)
            {
                return (new List<MovieWatchProviderGroupDto>(), watchPageUrl);
            }

            var groups = providers
                .GroupBy(p => p.OfferType, StringComparer.Ordinal)
                // 既定順のキーを先に、未知のキーはキー名の昇順で末尾に並べる
                .OrderBy(g => OfferTypeRank(g.Key))
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new MovieWatchProviderGroupDto
                {
                    OfferType = g.Key,
                    Label = ResolveLabel(g.Key),
                    Providers = g
                        .OrderBy(p => p.DisplayPriority)
                        .ThenBy(p => p.TmdbProviderId)
                        .Select(p => new MovieWatchProviderDto
                        {
                            ProviderId = p.TmdbProviderId,
                            Name = p.ProviderName,
                            LogoUrl = BuildLogoUrl(p.LogoPath),
                        })
                        .ToList(),
                })
                // 配信サービスが 0 件のグループは返さない（通常は全置換で行ごと消える）
                .Where(g => g.Providers.Count > 0)
                .ToList();

            return (groups, watchPageUrl);
        }

        /// <summary>
        /// 提供形態の並び順を返します。既定順にないキーは末尾（既定順の件数）を返します。
        /// </summary>
        private static int OfferTypeRank(string offerType)
        {
            var index = Array.FindIndex(OfferTypeOrder, key => string.Equals(key, offerType, StringComparison.OrdinalIgnoreCase));
            return index >= 0 ? index : OfferTypeOrder.Length;
        }

        /// <summary>
        /// 提供形態の日本語ラベルを返します。未知のキーはキー名をそのまま返します。
        /// </summary>
        private static string ResolveLabel(string offerType)
            => OfferTypeLabels.TryGetValue(offerType, out var label) ? label : offerType;

        /// <summary>
        /// ロゴの相対パスから絶対 URL を組み立てます。パスが空の場合は null を返します。
        /// </summary>
        private string? BuildLogoUrl(string? logoPath)
        {
            if (string.IsNullOrWhiteSpace(logoPath))
            {
                return null;
            }

            // ベース URL の末尾と相対パスの先頭でスラッシュが重複しないよう正規化する
            return $"{_imageBaseUrl.TrimEnd('/')}/{logoPath.Trim().TrimStart('/')}";
        }
    }
}
