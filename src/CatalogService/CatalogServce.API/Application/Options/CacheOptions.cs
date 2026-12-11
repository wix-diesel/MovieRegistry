using System.ComponentModel.DataAnnotations;

namespace MovieRegistry.Catalog.API.Application.Options
{
    /// <summary>
    /// キャッシュ設定値。設定ファイルの <c>Cache</c> セクションにバインドされる。
    /// </summary>
    public class CacheOptions
    {
        /// <summary>
        /// キャッシュの絶対有効期限（分）。最小 1 分、最大 90 日（129600 分）。デフォルトは 30 分。
        /// </summary>
        [Range(1, 129600, ErrorMessage = "Cache:AbsoluteExpirationMinutes には 1 以上 129600（90日）以下の値を指定してください。")]
        public int AbsoluteExpirationMinutes { get; set; } = 30;

        /// <summary>
        /// キャッシュキーの接頭辞。複数サービスで単一の Redis を共有する場合にサービス名を指定する。
        /// 空文字列または空白のみの場合はデフォルト値 <c>movie-collector</c> が使用される。
        /// 前後の空白文字と末尾の <c>:</c> は正規化時に除去されるが、内部に空白文字や <c>:</c> を含めることはできない。
        /// </summary>
        [MaxLength(100, ErrorMessage = "Cache:KeyPrefix は 100 文字以内で指定してください。")]
        [RegularExpression(@"^\s*$|^\s*[^\s:]+:?\s*$", ErrorMessage = "Cache:KeyPrefix は前後の空白文字と末尾の ':' のみ許可され、内部に空白文字や ':' を含めることはできません。")]
        public string KeyPrefix { get; set; } = string.Empty;

        /// <summary>
        /// 前後の空白文字と末尾の <c>:</c> を除去した正規化済みキャッシュキー接頭辞。
        /// 空文字列または空白のみの場合は <c>movie-collector</c> を返す。
        /// キャッシュキー生成にはこのプロパティを使用してください。
        /// </summary>
        public string NormalizedKeyPrefix
        {
            get
            {
                var normalized = KeyPrefix.Trim().TrimEnd(':');
                // 空文字列の場合はデフォルト値を返す
                return string.IsNullOrEmpty(normalized) ? "movie-collector" : normalized;
            }
        }
    }
}
