using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 外部サービスからレビュースコアを取り込むサービスの共通インターフェース。
    /// 提供元ごとの派生インターフェースを実装クラスの DI 登録に使用する。
    /// </summary>
    public interface IReviewScoreSyncService
    {
        /// <summary>
        /// 取り込み対象の映画についてスコアを取得し、保存します。
        /// 個々の映画の失敗では全体を中断せず、実行結果の件数を返します。
        /// </summary>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<Result<ReviewScoreSyncResultDto>> SyncAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// 外部サービスから取得したレビュースコア 1 件分の値。
    /// </summary>
    /// <param name="Score">平均評価（0.0〜10.0）</param>
    /// <param name="VoteCount">投票数</param>
    public record ReviewScoreFetchResult(decimal Score, int VoteCount);

    /// <summary>
    /// 外部サービスの認証に失敗したことを示す例外。API キーが不正な場合は継続しても全件失敗するため、
    /// 呼び出し元は当該周期の取り込みを中止する。
    /// </summary>
    public class ReviewScoreAuthenticationException : Exception
    {
        public ReviewScoreAuthenticationException(string message) : base(message)
        {
        }
    }
}
