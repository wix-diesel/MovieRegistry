import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { WRITER_ROLES, hasAnyRole } from '../auth/roles'
import { CatalogListPage } from '../components/main/CatalogListPage'
import { SeriesCard } from '../components/series/SeriesCard'
import { buildPageTitle } from '../config/appConfig'
import type { SeriesListItem } from '../models/series'
import { fetchSeries } from '../services/seriesService'

const PAGE_SIZE = 50

const SERIES_SORT_OPTIONS = [
  { value: 'createdAt', label: '登録順' },
  { value: 'name', label: 'シリーズ名' },
]

type SeriesSortBy = 'createdAt' | 'name'

type PageSlice = {
  pageItems: SeriesListItem[]
  totalPages: number
  totalResults: number
  safePage: number
}

const compareSeriesName = (left: SeriesListItem, right: SeriesListItem): number => {
  if (left.name === right.name) {
    return 0
  }

  return left.name < right.name ? -1 : 1
}

const sortSeriesItems = (
  items: SeriesListItem[],
  sortBy: SeriesSortBy,
  sortOrder: 'asc' | 'desc',
): SeriesListItem[] => {
  const sortedItems =
    sortBy === 'name' ? [...items].sort(compareSeriesName) : [...items]

  if (sortOrder === 'desc') {
    return sortBy === 'name' ? [...sortedItems].reverse() : sortedItems
  }

  return sortBy === 'createdAt' ? [...sortedItems].reverse() : sortedItems
}

// シリーズ名の部分一致（大文字小文字を区別しない）で絞り込む
const filterSeriesItems = (
  items: SeriesListItem[],
  queryText: string,
): SeriesListItem[] => {
  const keyword = queryText.trim().toLowerCase()
  if (keyword.length === 0) {
    return items
  }

  return items.filter((item) => item.name.toLowerCase().includes(keyword))
}

// 絞り込みと並び替えを適用した表示対象一覧を作る
const buildVisibleItems = (
  items: SeriesListItem[],
  queryText: string,
  sortBy: SeriesSortBy,
  sortOrder: 'asc' | 'desc',
): SeriesListItem[] =>
  sortSeriesItems(filterSeriesItems(items, queryText), sortBy, sortOrder)

const buildPageSlice = (items: SeriesListItem[], page: number): PageSlice => {
  const totalResults = items.length
  const totalPages = totalResults > 0 ? Math.ceil(totalResults / PAGE_SIZE) : 1
  const safePage = Math.min(Math.max(page, 1), totalPages)
  const startIndex = (safePage - 1) * PAGE_SIZE
  const pageItems = items.slice(startIndex, startIndex + PAGE_SIZE)

  return {
    pageItems,
    totalPages,
    totalResults,
    safePage,
  }
}

const resolveSortBy = (value: string): SeriesSortBy =>
  value === 'name' ? 'name' : 'createdAt'

export const SeriesPage = () => {
  const { logout, accountName, roles } = useAuth()
  const [queryText, setQueryText] = useState('')
  const [allItems, setAllItems] = useState<SeriesListItem[]>([])
  const [currentPage, setCurrentPage] = useState(1)
  const [sortBy, setSortBy] = useState<SeriesSortBy>('createdAt')
  const [sortOrder, setSortOrder] = useState<'asc' | 'desc'>('desc')
  const [loading, setLoading] = useState(true)
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const [reloadToken, setReloadToken] = useState(0)

  useEffect(() => {
    document.title = buildPageTitle('シリーズ一覧')

    let cancelled = false

    void (async () => {
      setLoading(true)
      setErrorMessage(null)

      try {
        const response = await fetchSeries()
        if (!cancelled) {
          setAllItems(response)
        }
      } catch (error) {
        if (!cancelled) {
          setErrorMessage(error instanceof Error
            ? error.message
            : 'シリーズ一覧の取得に失敗しました。再試行してください。')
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
  }, [reloadToken])

  const { pageItems, totalPages, totalResults, safePage } = buildPageSlice(
    buildVisibleItems(allItems, queryText, sortBy, sortOrder),
    currentPage,
  )

  const handleQueryTextChange = (value: string) => {
    setQueryText(value)
    setCurrentPage(1)
  }

  return (
    <CatalogListPage
      activeMenuKey="series"
      accountName={accountName}
      onLogout={logout}
      headerSlot={
        <header className="collection-heading">
          <h1 className="theater-title">シリーズ一覧</h1>
          {hasAnyRole(roles, WRITER_ROLES) && (
            <Link className="theater-button theater-button-primary" to="/series/new">シリーズを登録</Link>
          )}
        </header>
      }
      queryText={queryText}
      onQueryTextChange={handleQueryTextChange}
      onSearchSubmit={() => handleQueryTextChange(queryText)}
      sortBy={sortBy}
      onSortByChange={(value) => {
        setSortBy(resolveSortBy(value))
        setCurrentPage(1)
      }}
      sortDirection={sortOrder}
      onSortDirectionChange={(value) => {
        setSortOrder(value)
        setCurrentPage(1)
      }}
      sortOptions={SERIES_SORT_OPTIONS}
      showSortDirection
      searchLabel="シリーズを検索"
      searchPlaceholder="シリーズ名で検索"
      searchInputId="series-search-input"
      loading={loading}
      errorMessage={errorMessage}
      statusMessage="シリーズ一覧を読み込み中..."
      emptyMessage={
        queryText.trim().length > 0
          ? '検索条件に一致するシリーズがありません。'
          : '表示できるシリーズがありません。'
      }
      onRetry={() => setReloadToken((prev) => prev + 1)}
      items={pageItems}
      getItemKey={(series) => series.id}
      renderItem={(series) => <SeriesCard item={series} />}
      gridVariant="series"
      totalResults={totalResults}
      currentPage={safePage}
      totalPage={totalPages}
      onPageChange={setCurrentPage}
      listAriaLabel="series list"
      paginationAriaLabel="series pagination"
    />
  )
}
