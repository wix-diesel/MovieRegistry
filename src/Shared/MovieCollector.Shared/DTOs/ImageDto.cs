namespace MovieCollector.Shared.DTOs
{
    public class ImageDto
    {
        public long Id { get; set; }

        /// <summary>画像変換の状態（Ready / Pending / Failed）。既存画像は Ready として扱います。</summary>
        public string ProcessingStatus { get; set; } = "Ready";
        /// <summary>変換失敗時に表示するメッセージ。</summary>
        public string? ProcessingError { get; set; }


        /// <summary>
        /// 画像のURLまたはパス
        /// </summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// 画像の説明（任意）
        /// </summary>
        public string? Description { get; set; }

        /// <summary>
        /// 画像の保存元（"LocalStorage" または "External"）。
        /// </summary>
        public string Source { get; set; } = "LocalStorage";
    }
}
