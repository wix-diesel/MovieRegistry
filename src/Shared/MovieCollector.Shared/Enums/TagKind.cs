using System.Text.Json.Serialization;

namespace MovieCollector.Shared.Enums
{
    /// <summary>
    /// タグの種別を表す列挙型。
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum TagKind
    {
        /// <summary>映画に付与する共有タグ。既定値</summary>
        Movie,

        /// <summary>人物に付与する共有タグ</summary>
        Person,

        /// <summary>利用者本人にのみ見える個人タグ。将来の拡張枠として定義のみ行い、本フィーチャーでは使用しない</summary>
        User
    }
}
