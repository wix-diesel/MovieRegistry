namespace MovieRegistry.Catalog.API.Application.Common
{
    /// <summary>
    /// ページング済みクエリ結果を保持する汎用クラス。
    /// </summary>
    /// <typeparam name="T">要素の型。</typeparam>
    public sealed class PagedResult<T>
    {
        /// <summary>現在ページの要素一覧。</summary>
        public required IReadOnlyList<T> Items { get; init; }

        /// <summary>フィルタ条件に一致する総件数。</summary>
        public required int TotalCount { get; init; }

        /// <summary>現在ページの件数。</summary>
        public int PageSize => Items.Count;
    }
}
