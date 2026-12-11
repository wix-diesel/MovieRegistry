using System.Collections.Generic;
using System.Linq;

namespace MovieRegistry.Catalog.API.Domain
{
    /// <summary>
    /// ISO 3166-1 Alpha-2 国コードと日本語国名の静的マッピングを提供するサービス。
    /// UI サイドの CountryHelper は CountryCode 列挙体の全値を扱いますが、
    /// こちらは API で利用する代表的な国コードのサブセットを提供します。
    /// </summary>
    public class CountryInfoProvider
    {
        private static readonly Dictionary<string, string> _nameByIso = new(System.StringComparer.OrdinalIgnoreCase)
        {
            { "US", "アメリカ合衆国" },
            { "JP", "日本" },
            { "GB", "イギリス" },
            { "FR", "フランス" },
            { "DE", "ドイツ" },
            { "IT", "イタリア" },
            { "CA", "カナダ" },
            { "AU", "オーストラリア" },
            { "IN", "インド" },
            { "CN", "中華人民共和国" },
            { "RU", "ロシア" },
            { "BR", "ブラジル" },
            { "KR", "韓国" },
            { "ES", "スペイン" },
            { "MX", "メキシコ" },
            { "NL", "オランダ" },
            { "SE", "スウェーデン" },
            { "NO", "ノルウェー" },
            { "DK", "デンマーク" },
            { "BE", "ベルギー" },
            { "CH", "スイス" },
            { "AT", "オーストリア" },
            { "NZ", "ニュージーランド" },
            { "ZA", "南アフリカ" },
            { "PL", "ポーランド" },
            { "TR", "トルコ" },
            { "PT", "ポルトガル" },
            { "AR", "アルゼンチン" },
            { "CL", "チリ" },
            { "IE", "アイルランド" },
            { "GR", "ギリシャ" },
            { "TW", "台湾" },
            { "TH", "タイ" },
            { "IL", "イスラエル" },
            { "PH", "フィリピン" },
            { "VN", "ベトナム" },
        };

        /// <summary>
        /// 指定した ISO コードに対応する日本語国名を返します。
        /// 見つからない場合は null を返します。
        /// </summary>
        public string? GetName(string isoCode) =>
            _nameByIso.TryGetValue(isoCode, out var name) ? name : null;

        /// <summary>
        /// サポートするすべての国を (IsoCode, Name) のコレクションとして返します。
        /// </summary>
        public IReadOnlyList<(string IsoCode, string Name)> GetAll() =>
            _nameByIso.Select(kvp => (kvp.Key, kvp.Value)).ToList();

        /// <summary>
        /// 指定した ISO コードの (IsoCode, Name) を返します。
        /// 見つからない場合は null を返します。
        /// </summary>
        public (string IsoCode, string Name)? GetByIso(string isoCode) =>
            _nameByIso.TryGetValue(isoCode, out var name)
                ? (isoCode.ToUpperInvariant(), name)
                : null;
    }
}
