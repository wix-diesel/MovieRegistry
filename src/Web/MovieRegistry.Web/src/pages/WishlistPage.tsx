import { WISHLIST_SORT_OPTIONS } from '../constants/movieListSort'
import { UserMovieListPage } from '../components/main/UserMovieListPage'
import '../styles/movies-page.css'

export const WishlistPage = () => (
  <UserMovieListPage
    filter="wishlist"
    activeMenuKey="wishlist"
    pageTitle="ほしい映画"
    sortOptions={WISHLIST_SORT_OPTIONS}
    // 既定は Wishlist 登録日時の新しい順
    defaultSortBy="wishlistedAt"
    searchInputId="wishlist-search-input"
    statusMessage="ほしい映画を読み込み中..."
    emptyMessage="ほしい映画はまだ登録されていません。"
    errorFallbackMessage="ほしい映画の取得に失敗しました。再試行してください。"
    listAriaLabel="wishlist movies list"
    paginationAriaLabel="wishlist pagination"
  />
)
