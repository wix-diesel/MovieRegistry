using MovieCollector.Shared.Enums;

namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// 1 件分のインポート結果を表す DTO。
    /// </summary>
    public sealed class ImportItemResultDto
    {
        /// <summary>CSV インポートの場合の行番号（2 始まり、ヘッダー行は 1）。JSON インポートの場合は null。</summary>
        public int? LineNumber { get; set; }

        /// <summary>映画タイトル（JSON インポートの場合に設定）。CSV インポートの場合は null。</summary>
        public string? Title { get; set; }

        /// <summary>
        /// 外部プロバイダーを取得または設定します。
        /// </summary>
        public ExternalProvider Provider { get; set; } = ExternalProvider.Unknown;

        /// <summary>
        /// 外部プロバイダーの識別子を取得または設定します。
        /// </summary>
        public string? ProviderId { get; set; }

        /// <summary>
        /// 登録処理の現在の状態を取得または設定します。
        /// </summary>
        public RegisterStatus Status { get; set;  }

        /// <summary>失敗した場合のエラーメッセージ。成功またはスキップの場合は null。</summary>
        public string? ErrorMessage { get; set; }

        /// <summary>登録が成功した場合の映画 ID。スキップまたは失敗の場合は null。</summary>
        public long? MovieId { get; set; }

        /// <summary>放送予定と同時に新規登録した映画の情報源。</summary>
        public string? Source { get; set; }
    }
}
