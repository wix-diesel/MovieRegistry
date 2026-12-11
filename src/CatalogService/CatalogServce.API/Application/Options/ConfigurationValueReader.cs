namespace MovieRegistry.Catalog.API.Application.Options
{
    /// <summary>
    /// 設定セクションから値を読み取るヘルパー。
    /// 標準の Bind は変換に失敗すると例外をスローし、取り込みが動かなくなるため、
    /// 解釈できない値は例外にせず呼び出し元の既定値へフォールバックさせる。
    /// </summary>
    public static class ConfigurationValueReader
    {
        /// <summary>
        /// bool として読み取ります。解釈できない場合は <paramref name="fallback"/> を返します。
        /// </summary>
        public static bool ReadBool(IConfiguration section, string key, bool fallback)
            => bool.TryParse(section[key], out var value) ? value : fallback;

        /// <summary>
        /// int として読み取ります。解釈できない場合は <paramref name="fallback"/> を返します。
        /// </summary>
        public static int ReadInt(IConfiguration section, string key, int fallback)
            => int.TryParse(section[key], out var value) ? value : fallback;

        /// <summary>
        /// TimeSpan として読み取ります。解釈できない場合は <paramref name="fallback"/> を返します。
        /// </summary>
        public static TimeSpan ReadTimeSpan(IConfiguration section, string key, TimeSpan fallback)
            => TimeSpan.TryParse(section[key], out var value) ? value : fallback;

        /// <summary>
        /// 空白でない文字列として読み取ります。未設定または空白の場合は <paramref name="fallback"/> を返します。
        /// </summary>
        public static string ReadString(IConfiguration section, string key, string fallback)
        {
            var value = section[key];
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }
    }
}
