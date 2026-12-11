import { OWNED_SORT_OPTIONS } from '../constants/movieListSort'
import { UserMovieListPage } from '../components/main/UserMovieListPage'
import '../styles/movies-page.css'

export const OwnedMoviesPage = () => (
  <UserMovieListPage
    filter="owned"
    activeMenuKey="owned"
    pageTitle="所有映画"
    sortOptions={OWNED_SORT_OPTIONS}
    // 既定は登録日時の新しい順
    defaultSortBy="registration"
    searchInputId="owned-search-input"
    statusMessage="所有映画を読み込み中..."
    emptyMessage="所有登録された映画はありません。"
    errorFallbackMessage="所有映画の取得に失敗しました。再試行してください。"
    listAriaLabel="owned movies list"
    paginationAriaLabel="owned movies pagination"
  />
)
