import { Fragment } from 'react'
import type { ReactNode } from 'react'
import { MainMenuBar } from './MainMenuBar'
import { buildPageNumberWindow } from '../../services/paginationService'
import { ListPageControls } from './ListPageControls'
import { Footer } from './Footer'
import '../../styles/collection.css'

interface SortOption {
  value: string
  label: string
}

interface CatalogListPageProps<TItem> {
  activeMenuKey: string
  accountName: string | null
  onLogout: () => Promise<void>
  headerSlot?: ReactNode
  queryText: string
  onQueryTextChange: (value: string) => void
  onSearchSubmit: () => void
  searchLabel: string
  searchPlaceholder: string
  searchInputId: string
  sortBy: string
  onSortByChange: (value: string) => void
  sortDirection: 'asc' | 'desc'
  onSortDirectionChange: (value: 'asc' | 'desc') => void
  sortOptions: SortOption[]
  showSortDirection?: boolean
  loading: boolean
  errorMessage: string | null
  statusMessage: string
  emptyMessage: string
  onRetry: (page: number) => void
  items: TItem[]
  renderItem: (item: TItem) => ReactNode
  getItemKey: (item: TItem) => string | number
  currentPage: number
  totalPage: number
  onPageChange: (page: number) => void
  listAriaLabel: string
  paginationAriaLabel: string
  totalResults: number
  gridVariant?: 'series'
}

const FILTER_LABELS: Partial<Record<string, string>> = {
  people: '人物・作品の絞り込み',
  series: 'シリーズの絞り込み',
}

export const CatalogListPage = <TItem,>({
  activeMenuKey,
  accountName,
  onLogout,
  headerSlot,
  queryText,
  onQueryTextChange,
  onSearchSubmit,
  searchLabel,
  searchPlaceholder,
  searchInputId,
  sortBy,
  onSortByChange,
  sortDirection,
  onSortDirectionChange,
  sortOptions,
  showSortDirection,
  loading,
  errorMessage,
  statusMessage,
  emptyMessage,
  onRetry,
  items,
  renderItem,
  getItemKey,
  currentPage,
  totalPage,
  onPageChange,
  listAriaLabel,
  paginationAriaLabel,
  totalResults,
  gridVariant,
}: CatalogListPageProps<TItem>) => {
  const pageNumbers = buildPageNumberWindow(currentPage, totalPage, 5)
  const canGoPrev = currentPage > 1
  const canGoNext = currentPage < totalPage
  const isEmpty = !loading && !errorMessage && items.length === 0
  const paginationDisabled = loading || !!errorMessage || isEmpty

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar
        activeKey={activeMenuKey}
        accountName={accountName}
        onLogout={onLogout}
      />

      <main
        id="main-content"
        tabIndex={-1}
        className="theater-width collection-main"
      >
        {headerSlot}

        <ListPageControls
          queryText={queryText}
          onQueryTextChange={onQueryTextChange}
          onSearchSubmit={onSearchSubmit}
          sortBy={sortBy}
          onSortByChange={onSortByChange}
          sortDirection={sortDirection}
          onSortDirectionChange={onSortDirectionChange}
          sortOptions={sortOptions}
          showSortDirection={showSortDirection}
          searchLabel={searchLabel}
          searchPlaceholder={searchPlaceholder}
          searchInputId={searchInputId}
          controlsAriaLabel={FILTER_LABELS[activeMenuKey] ?? '映画の絞り込み'}
        />

        {loading ? <p className="theater-panel collection-list-message" role="status">{statusMessage}</p> : null}
        {!loading && !errorMessage ? (
          <p className="collection-count" role="status">{totalResults.toLocaleString('ja-JP')}件</p>
        ) : null}

        {errorMessage ? (
          <section
            className="theater-panel collection-list-error"
            role="alert"
            aria-live="polite"
          >
            <p>{errorMessage}</p>
            <button type="button" className="theater-button" onClick={() => onRetry(currentPage || 1)}>
              再試行
            </button>
          </section>
        ) : null}

        {isEmpty ? (
          <section className="theater-panel collection-list-message" aria-live="polite">
            <p>{emptyMessage}</p>
          </section>
        ) : null}

        {!loading && !errorMessage && items.length > 0 ? (
          <section className={gridVariant === 'series' ? 'collection-grid series-grid' : 'collection-grid'} aria-label={listAriaLabel}>
            {items.map((item) => (
              <Fragment key={getItemKey(item)}>{renderItem(item)}</Fragment>
            ))}
          </section>
        ) : null}

        {!errorMessage ? (
          <nav className="collection-pagination" aria-label={paginationAriaLabel}>
            <button
              type="button"
              className="theater-button"
              onClick={() => onPageChange(1)}
              disabled={!canGoPrev || paginationDisabled}
              aria-label="最初のページ"
            >
              «
            </button>

            <button
              type="button"
              className="theater-button"
              onClick={() => onPageChange(currentPage - 1)}
              disabled={!canGoPrev || paginationDisabled}
            >
              前
            </button>

            {pageNumbers.map((pageNumber) => (
              <button
                key={pageNumber}
                type="button"
                className="theater-button"
                onClick={() => onPageChange(pageNumber)}
                disabled={paginationDisabled}
                aria-current={pageNumber === currentPage ? 'page' : undefined}
              >
                {pageNumber}
              </button>
            ))}

            <button
              type="button"
              className="theater-button"
              onClick={() => onPageChange(currentPage + 1)}
              disabled={!canGoNext || paginationDisabled}
            >
              次
            </button>

            <button
              type="button"
              className="theater-button"
              onClick={() => onPageChange(totalPage)}
              disabled={!canGoNext || paginationDisabled}
              aria-label="最後のページ"
            >
              »
            </button>
          </nav>
        ) : null}
      </main>

      <Footer />
    </div>
  )
}
