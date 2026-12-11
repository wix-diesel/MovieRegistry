namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 新規登録された映画の配信情報を取得するためのプロセス内キュー。
    /// 登録処理の応答を待たせないため、渡すのは映画 ID のみとする。
    /// </summary>
    public interface IMovieWatchProviderQueue
    {
        /// <summary>
        /// 映画 ID をキューへ投入します。キューが満杯の場合は投入せず false を返します。
        /// 投入の失敗は登録処理の失敗にしてはならないため、例外はスローしません。
        /// </summary>
        /// <param name="movieId">対象映画の内部 Id</param>
        bool TryEnqueue(long movieId);

        /// <summary>
        /// キューから映画 ID を 1 件取り出します。キューが空の場合は投入されるまで待機します。
        /// </summary>
        /// <param name="cancellationToken">キャンセルトークン</param>
        ValueTask<long> DequeueAsync(CancellationToken cancellationToken);
    }
}
