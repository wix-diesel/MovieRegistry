namespace MovieRegistry.Catalog.API.Application.DTOs
{
    /// <summary>
    /// レビュースコアの取り込み対象となる映画 1 件分の情報。
    /// </summary>
    /// <param name="MovieId">対象映画の内部 Id</param>
    /// <param name="ExternalId">対象提供元における作品 ID</param>
    public record ReviewScoreTarget(long MovieId, string ExternalId);

    /// <summary>
    /// レビュースコア取り込み 1 回分の実行結果。ログ出力に使用し、API では公開しない。
    /// </summary>
    public class ReviewScoreSyncResultDto
    {
        /// <summary>
        /// 取り込んだ提供元
        /// </summary>
        public ExternalProvider Provider { get; set; } = ExternalProvider.Unknown;

        /// <summary>
        /// 対象件数
        /// </summary>
        public int TargetCount { get; set; }

        /// <summary>
        /// 取得・保存に成功した件数
        /// </summary>
        public int SuccessCount { get; set; }

        /// <summary>
        /// 失敗（スキップ）した件数
        /// </summary>
        public int FailureCount { get; set; }

        /// <summary>
        /// 値が変化して更新された件数
        /// </summary>
        public int UpdatedCount { get; set; }

        /// <summary>
        /// 実行時間
        /// </summary>
        public TimeSpan Elapsed { get; set; }
    }
}
