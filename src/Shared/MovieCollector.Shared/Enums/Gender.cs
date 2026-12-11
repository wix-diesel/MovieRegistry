using System.Text.Json.Serialization;

namespace MovieCollector.Shared.Enums
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum Gender
    {
        /// <summary>男性</summary>
        Man,

        /// <summary>女性</summary>
        Woman,

        /// <summary>不明または未設定</summary>
        Unknown
    }
}
