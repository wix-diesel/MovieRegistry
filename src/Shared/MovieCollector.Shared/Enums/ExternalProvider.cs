using System.Text.Json.Serialization;

namespace MovieCollector.Shared.Enums
{
    /// <summary>
    /// 外部プロバイダーの識別子。
    /// 新しいプロバイダーを追加する場合はここに列挙子を追加してください。
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ExternalProvider
    {
        /// <summary>不明 / 未設定</summary>
        Unknown = 0,

        /// <summary>TMDB</summary>
        Tmdb = 1,

        /// <summary>IMDB</summary>
        Imdb = 2,

        /// <summary>Netflix</summary>
        Netflix = 3,

        /// <summary>Amazon Prime Video</summary>
        Amazon = 4,

        /// <summary>U-NEXT</summary>
        UNext = 5,

        /// <summary>Apple TV+</summary>
        Apple = 6,

        /// <summary>Disney+</summary>
        Disney = 7,

        /// <summary>DMM</summary>
        Dmm = 8,

        /// <summary>Letterboxd</summary>
        Letterboxd = 9,

        /// <summary>Wikidata（他の外部 ID を解決するための基点となる ID）</summary>
        Wikidata = 10,

        /// <summary>Wikipedia（ExternalId は記事タイトル、Url は言語版を含む記事 URL）</summary>
        Wikipedia = 11,

        /// <summary>allcinema</summary>
        Allcinema = 12,

        /// <summary>オールムービー（AllMovie）</summary>
        AllMovie = 13,

        /// <summary>Rotten Tomatoes</summary>
        RottenTomatoes = 14,

        /// <summary>Metacritic</summary>
        Metacritic = 15
    }
}
