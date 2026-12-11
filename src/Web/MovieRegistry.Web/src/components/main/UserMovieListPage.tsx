import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../../auth/AuthProvider'
import { buildPageTitle } from '../../config/appConfig'
import type { MovieListPageResult } from '../../models/movie'
import { getMoviesPage } from '../../services/movieService'
import { CatalogListPage } from './CatalogListPage'
import { MovieListCard } from './MovieListCard'

const EMPTY_PAGE: MovieListPageResult = {
  page: 1,
  totalPage: 0,
  totalResults: 0,
  results: [],
}

const PAGE_SIZE = 50
const SEARCH_DEBOUNCE_MS = 400

// 詳細遷移契約は映画一覧ページと同一（/movies/:id）
const buildMovieDetailPath = (movieId: number): string => `/movies/${movieId}`

interface SortOption {
  value: string
  label: string
}

interface UserMovieListPageProps {
  /** 絞り込み対象。所有済み一覧か Wishlist かを指定する */
  filter: 'owned' | 'wishlist'
  activeMenuKey: string
  /** document.title に使うページ名 */
  pageTitle: string
  sortOptions: SortOption[]
  defaultSortBy: string
  searchInputId: string
  statusMessage: string
  emptyMessage: string
  /** 取得失敗時にエラー内容を取れなかった場合の代替文言 */
  errorFallbackMessage: string
  listAriaLabel: string
  paginationAriaLabel: string
}

/**
 * ログインユーザーに紐づく映画一覧（所有済み / Wishlist）を表示する共通ページ。
 * 絞り込み条件と文言のみが異なるため、両ページで本コンポーネントを再利用する。
 */
export const UserMovieListPage = ({
  filter,
  activeMenuKey,
  pageTitle,
  sortOptions,
  defaultSortBy,
  searchInputId,
  statusMessage,
  emptyMessage,
  errorFallbackMessage,
  listAriaLabel,
  paginationAriaLabel,
}: UserMovieListPageProps) => {
  const { logout, accountName } = useAuth()
  const [pageData, setPageData] = useState<MovieListPageResult>(EMPTY_PAGE)
  const [loading, setLoading] = useState(true)
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const [inputText, setInputText] = useState('')
  const [queryText, setQueryText] = useState('')
  const [sortBy, setSortBy] = useState(defaultSortBy)
  const [sortDirection, setSortDirection] = useState<'asc' | 'desc'>('desc')
  // 直近のリクエストの結果だけを反映する（アンマウント後の setState も抑止する）
  const requestIdRef = useRef(0)

  useEffect(() => {
    return () => {
      // アンマウント後に到着した応答を無視する
      requestIdRef.current += 1
    }
  }, [])

  const loadPage = useCallback(
    async (targetPage: number) => {
      const requestId = ++requestIdRef.current
      const isLatest = () => requestIdRef.current === requestId

      setLoading(true)
      setErrorMessage(null)

      try {
        const response = await getMoviesPage({
          page: targetPage,
          take: PAGE_SIZE,
          queryText,
          sortSelection: sortBy,
          sortDirection,
          // 対象外の絞り込みはプロパティ自体を付けない
          ...(filter === 'owned' ? { ownedOnly: true } : { wishlistOnly: true }),
        })

        if (isLatest()) {
          setPageData(response)
        }
      } catch (error) {
        if (isLatest()) {
          setErrorMessage(error instanceof Error ? error.message : errorFallbackMessage)
        }
      } finally {
        if (isLatest()) {
          setLoading(false)
        }
      }
    },
    [errorFallbackMessage, filter, queryText, sortBy, sortDirection],
  )

  // 入力から一定時間待ってから検索条件へ反映する
  useEffect(() => {
    const timer = setTimeout(() => setQueryText(inputText), SEARCH_DEBOUNCE_MS)
    return () => clearTimeout(timer)
  }, [inputText])

  // 検索語・ソート条件が変わったら 1 ページ目から読み直す。
  // loadPage は同期的に setState するため、エフェクト内で直接呼ばず
  // setTimeout でレンダー後に遅延させる（react-hooks/set-state-in-effect 対応）。
  useEffect(() => {
    document.title = buildPageTitle(pageTitle)

    const timerId = window.setTimeout(() => {
      void loadPage(1)
    }, 0)
    return () => window.clearTimeout(timerId)
  }, [loadPage, pageTitle])

  return (
    <CatalogListPage
      activeMenuKey={activeMenuKey}
      accountName={accountName}
      onLogout={logout}
      headerSlot={
        <header className="collection-heading">
          <h1 className="theater-title">{pageTitle}</h1>
          {filter === 'owned' && (
            <Link className="theater-button theater-button-primary" to="/owned/import">
              所有映画を一括登録
            </Link>
          )}
        </header>
      }
      queryText={inputText}
      onQueryTextChange={setInputText}
      onSearchSubmit={() => setQueryText(inputText)}
      sortBy={sortBy}
      onSortByChange={setSortBy}
      sortDirection={sortDirection}
      onSortDirectionChange={setSortDirection}
      sortOptions={sortOptions}
      searchLabel="検索"
      searchPlaceholder="作品名・原題で検索"
      searchInputId={searchInputId}
      loading={loading}
      errorMessage={errorMessage}
      statusMessage={statusMessage}
      emptyMessage={emptyMessage}
      onRetry={(page) => void loadPage(page)}
      totalResults={pageData.totalResults}
      items={pageData.results}
      getItemKey={(movie) => movie.id}
      renderItem={(movie) => (
        <MovieListCard item={movie} detailPath={buildMovieDetailPath(movie.id)} collectionStatus={filter} />
      )}
      currentPage={pageData.page}
      totalPage={pageData.totalPage}
      onPageChange={(page) => void loadPage(page)}
      listAriaLabel={listAriaLabel}
      paginationAriaLabel={paginationAriaLabel}
    />
  )
}
