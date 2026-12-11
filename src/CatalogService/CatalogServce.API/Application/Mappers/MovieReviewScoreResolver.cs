using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    /// <summary>
    /// 映画エンティティから公開用の外部レビュースコアを決定するヘルパー。
    /// 一覧・詳細の双方から利用し、提供元の選択ロジックをここ 1 箇所に閉じ込める。
    /// </summary>
    public static class MovieReviewScoreResolver
    {
        /// <summary>
        /// 映画に紐づく指定提供元のレビュースコアと投票数を返す。
        /// スコア行が存在しない場合、および投票数が 0 の場合はいずれも null を返す。
        /// </summary>
        /// <param name="movie">対象の映画（<see cref="Movie.ExternalReviewScores"/> が読み込まれていること）</param>
        /// <param name="provider">スコアの提供元</param>
        public static (decimal? Score, int? VoteCount) Resolve(Movie movie, ExternalProvider provider)
        {
            var score = movie.ExternalReviewScores?.FirstOrDefault(s => s.Provider == provider);
            if (score is null || score.VoteCount == 0)
            {
                return (null, null);
            }

            return (score.Score, score.VoteCount);
        }
    }
}
