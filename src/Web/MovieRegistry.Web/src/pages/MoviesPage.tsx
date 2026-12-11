import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { hasAnyRole, WRITER_ROLES } from '../auth/roles'
import { CatalogListPage } from '../components/main/CatalogListPage'
import { MovieListCard } from '../components/main/MovieListCard'
import { buildPageTitle } from '../config/appConfig'
import { MOVIE_SORT_OPTIONS } from '../constants/movieListSort'
import { useListCondition } from '../hooks/useListCondition'
import type { MovieListPageResult } from '../models/movie'
import { getMoviesPage } from '../services/movieService'
import '../styles/movies-page.css'

const EMPTY_PAGE: MovieListPageResult = {
  page: 1,
  totalPage: 0,
  totalResults: 0,
  results: [],
}

// 詳細遷移契約:
// - 遷移先URL形式は /movies/:id
// - movieId は MovieListItem.id をそのまま引き渡す
// - クリック対象は MovieListCard 全体（ポスター/タイトル含む）
const buildMovieDetailPath = (movieId: number): string => `/movies/${movieId}`

const DEFAULT_SORT_BY = 'default'
const SEARCH_DEBOUNCE_MS = 400

export const MoviesPage = () => {
  const { logout, accountName, roles } = useAuth()
  const [pageData, setPageData] = useState<MovieListPageResult>(EMPTY_PAGE)
  const [loading, setLoading] = useState(true)
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const [reloadToken, setReloadToken] = useState(0)
  // 詳細ページから戻った際に検索・ソート条件を維持するため、表示条件は URL クエリで保持する
  const { condition, inputText, setInputText, applyCondition, submitQueryText } =
    useListCondition({
      sortOptions: MOVIE_SORT_OPTIONS,
      defaultSortBy: DEFAULT_SORT_BY,
      debounceMs: SEARCH_DEBOUNCE_MS,
    })
  const { queryText: appliedQueryText, sortBy, sortDirection, page: currentPage } = condition

  useEffect(() => {
    document.title = buildPageTitle('映画一覧')

    let cancelled = false

    void (async () => {
      setLoading(true)
      setErrorMessage(null)

      try {
        const response = await getMoviesPage({
          page: currentPage,
          take: 50,
          queryText: appliedQueryText,
          sortSelection: sortBy,
          sortDirection,
        })

        if (!cancelled) {
          // 総ページ数を超えるページが指定された場合は検索・ソート条件を保ったまま 1 ページ目へ戻す
          if (response.totalPage > 0 && response.page > response.totalPage) {
            applyCondition({ page: 1 })
            return
          }

          setPageData(response)
          setErrorMessage(null)
        }
      } catch (error) {
        if (!cancelled) {
          const message =
            error instanceof Error
              ? error.message
              : '映画一覧の取得に失敗しました。再試行してください。'
          setErrorMessage(message)
        }
      } finally {
        if (!cancelled) {
          setLoading(false)
        }
      }
    })()

    return () => {
      cancelled = true
    }
  }, [applyCondition, appliedQueryText, currentPage, reloadToken, sortBy, sortDirection])

  return (
    <CatalogListPage
      activeMenuKey="movies"
      accountName={accountName}
      onLogout={logout}
      headerSlot={
        <header className="collection-heading">
          <h1 className="theater-title">映画一覧</h1>
          {hasAnyRole(roles ?? [], WRITER_ROLES) && (
            <Link className="theater-button theater-button-primary" to="/movies/new">映画を登録</Link>
          )}
        </header>
      }
      queryText={inputText}
      onQueryTextChange={setInputText}
      onSearchSubmit={submitQueryText}
      sortBy={sortBy}
      onSortByChange={(value) => applyCondition({ sortBy: value, queryText: inputText.trim(), page: 1 })}
      sortDirection={sortDirection}
      onSortDirectionChange={(value) => applyCondition({ sortDirection: value, queryText: inputText.trim(), page: 1 })}
      sortOptions={MOVIE_SORT_OPTIONS}
      searchLabel="検索"
      searchPlaceholder="作品名・原題で検索"
      searchInputId="movies-search-input"
      loading={loading}
      errorMessage={errorMessage}
      statusMessage="映画一覧を読み込み中..."
      emptyMessage="表示できる映画がありません。"
      onRetry={() => setReloadToken((prev) => prev + 1)}
      totalResults={pageData.totalResults}
      items={pageData.results}
      getItemKey={(movie) => movie.id}
      renderItem={(movie) => (
        <MovieListCard item={movie} detailPath={buildMovieDetailPath(movie.id)} />
      )}
      currentPage={pageData.page}
      totalPage={pageData.totalPage}
      onPageChange={(page) => applyCondition({ page })}
      listAriaLabel="movies list"
      paginationAriaLabel="movies pagination"
    />
  )
}
