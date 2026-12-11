using System.Text.Json.Serialization;

namespace MovieCollector.Shared.Enums
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum CreditRole
    {
        /// <summary>
        /// 役者
        /// </summary>
        Cast,
        /// <summary>
        /// 監督
        /// </summary>
        Director,
        /// <summary>
        /// プロデューサー
        /// </summary>
        Producer,
        /// <summary>
        /// 脚本
        /// </summary>
        Writer,
        /// <summary>
        /// 撮影
        /// </summary>
        Cinematographer,
        /// <summary>
        /// 編集
        /// </summary>
        Editor,
        /// <summary>
        /// 作曲
        /// </summary>
        Composer,
        /// <summary>
        /// 衣装デザイナー
        /// </summary>
        CostumeDesigner
    }
}
