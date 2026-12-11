import { useEffect, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { WRITER_ROLES, hasAnyRole } from '../auth/roles'
import { Footer } from '../components/main/Footer'
import { MovieListCard } from '../components/main/MovieListCard'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { SeriesDetailHero } from '../components/main/SeriesDetailHero'
import { buildPageTitle } from '../config/appConfig'
import type { MovieCardItem, MovieListItem } from '../models/movie'
import { buildPageNumberWindow } from '../services/paginationService'
import { getSeriesDetail } from '../services/seriesService'
import '../styles/collection.css'
import '../styles/series-detail-page.css'

const PAGE_SIZE = 30

const toMovieListItem = (movie: MovieCardItem): MovieListItem => ({
  id: movie.id,
  title: movie.title,
  releasedYearDisplay: movie.releasedYear ? String(movie.releasedYear) : '-',
  runtimeDisplay: movie.runtime ? `${movie.runtime} min` : '-',
  thumbnailUrl: movie.posterUrl,
  reviewScoreDisplay: '-',
  tmdbScoreDisplay: null,
  owned: movie.isOwned,
})

export const SeriesDetailPage = () => {
  const { id } = useParams()
  const { accountName, logout, roles } = useAuth()
  const seriesId = Number(id)
  const isValidId = Number.isInteger(seriesId) && seriesId > 0
  const [result, setResult] = useState<Awaited<ReturnType<typeof getSeriesDetail>> | null>(null)
  const [loading, setLoading] = useState(true)
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const [retriedId, setRetriedId] = useState<number | null>(null)
  const [currentPage, setCurrentPage] = useState(1)
  const [sortBy, setSortBy] = useState<'series' | 'year' | 'title'>('series')
  const movieListRef = useRef<HTMLElement>(null)

  const hasRetried = retriedId === seriesId
  useEffect(() => {
    if (!isValidId) return

    let cancelled = false
    const timerId = window.setTimeout(() => {
      setLoading(true)
      setErrorMessage(null)
      setCurrentPage(1)

      void getSeriesDetail(seriesId).then((response) => {
        if (!cancelled) setResult(response)
      }).catch(() => {
        if (cancelled) return
        setResult(null)
        setErrorMessage(hasRetried
          ? 'シリーズ詳細の取得に失敗しました。ページを更新してください。'
          : 'シリーズ詳細の取得に失敗しました。再試行してください。')
      }).finally(() => {
        if (!cancelled) setLoading(false)
      })
    }, 0)

    return () => {
      cancelled = true
      window.clearTimeout(timerId)
    }
  }, [hasRetried, isValidId, seriesId])

  const detail = result?.series.id === seriesId ? result : null
  const error = isValidId ? errorMessage : 'シリーズIDが不正です。'
  const movies = detail?.movies ?? []
  const sortedMovies = sortBy === 'series' ? movies : [...movies].sort((left, right) => {
    if (sortBy === 'year') {
      const leftYear = left.releasedYear ?? Number.MAX_SAFE_INTEGER
      const rightYear = right.releasedYear ?? Number.MAX_SAFE_INTEGER
      if (leftYear !== rightYear) return leftYear - rightYear
    }
    return left.title.localeCompare(right.title, 'ja')
  })
  const totalPages = Math.ceil(sortedMovies.length / PAGE_SIZE)
  const start = (currentPage - 1) * PAGE_SIZE
  const pageMovies = sortedMovies.slice(start, start + PAGE_SIZE)

  useEffect(() => {
    document.title = buildPageTitle(detail ? `${detail.series.name} - シリーズ詳細` : 'シリーズ詳細')
  }, [detail])

  const handlePageChange = (page: number) => {
    setCurrentPage(page)
    movieListRef.current?.scrollIntoView({ block: 'start' })
  }

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar activeKey="series" accountName={accountName} onLogout={logout} />

      <main id="main-content" className="theater-width collection-main series-detail-main" tabIndex={-1}>
        <nav className="collection-breadcrumbs" aria-label="パンくずリスト">
          <Link to="/series">シリーズ</Link>
          <span aria-current="page">{detail?.series.name ?? 'シリーズ詳細'}</span>
        </nav>

        {error ? (
          <section className="theater-panel collection-list-error" role="alert">
            <p>{error}</p>
            {isValidId && !hasRetried && (
              <button type="button" className="theater-button" onClick={() => setRetriedId(seriesId)}>
                再試行
              </button>
            )}
          </section>
        ) : loading || !detail ? (
          <p className="theater-panel collection-list-message" role="status">シリーズ詳細を読み込み中...</p>
        ) : (
          <>
            <SeriesDetailHero series={detail.series} canEdit={hasAnyRole(roles, WRITER_ROLES)} />

            <section className="theater-panel series-detail-movies" ref={movieListRef} aria-labelledby="series-movies-title">
              <header className="series-movies-heading">
                <h2 id="series-movies-title">映画一覧</h2>
                {sortedMovies.length > 0 && (
                  <label className="collection-field">
                    並び順
                    <select value={sortBy} aria-controls="series-movies" onChange={(event) => {
                      setSortBy(event.target.value === 'title' ? 'title' : event.target.value === 'year' ? 'year' : 'series')
                      setCurrentPage(1)
                    }}>
                      <option value="series">シリーズ順</option>
                      <option value="year">公開年</option>
                      <option value="title">作品名</option>
                    </select>
                  </label>
                )}
              </header>

              {sortedMovies.length === 0 ? (
                <p className="theater-panel collection-list-message">このシリーズにはまだ映画が登録されていません</p>
              ) : (
                <div id="series-movies" className="collection-grid">
                  {pageMovies.map((movie) => (
                    <MovieListCard
                      key={movie.id}
                      item={toMovieListItem(movie)}
                      detailPath={`/movies/${movie.id}`}
                      showOwnershipStatus
                      showReviewScore={false}
                    />
                  ))}
                </div>
              )}

              {totalPages > 1 && (
                <>
                  <nav className="collection-pagination" aria-label="収録映画のページ移動">
                    <button
                      type="button"
                      className="theater-button"
                      onClick={() => handlePageChange(currentPage - 1)}
                      disabled={currentPage <= 1}
                      aria-label="前のページ"
                    >
                      前
                    </button>
                    {buildPageNumberWindow(currentPage, totalPages, 5).map((pageNumber) => (
                      <button
                        key={pageNumber}
                        type="button"
                        className="theater-button"
                        onClick={() => handlePageChange(pageNumber)}
                        aria-current={pageNumber === currentPage ? 'page' : undefined}
                      >
                        {pageNumber}
                      </button>
                    ))}
                    <button
                      type="button"
                      className="theater-button"
                      onClick={() => handlePageChange(currentPage + 1)}
                      disabled={currentPage >= totalPages}
                      aria-label="次のページ"
                    >
                      次
                    </button>
                  </nav>
                  <p className="collection-count" role="status">
                    {sortedMovies.length}作品中 {start + 1}–{start + pageMovies.length}作品を表示
                  </p>
                </>
              )}
            </section>
          </>
        )}
      </main>

      <Footer />
    </div>
  )
}
