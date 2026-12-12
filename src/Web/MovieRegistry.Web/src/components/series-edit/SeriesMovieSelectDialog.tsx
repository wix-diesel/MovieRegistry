import { CatalogEditorDialog } from '../catalog-edit/CatalogEditorDialog'
import { useEffect, useState } from 'react'
import type { MovieListItem } from '../../models/movie'
import { getMoviesPage } from '../../services/movieService'
import { MoviePoster } from '../main/MoviePoster'

interface SeriesMovieSelectDialogProps {
  /** すでにシリーズへ登録済みの映画 ID。候補では追加済みとして扱う */
  registeredMovieIds: number[]
  onCancel: () => void
  onSubmit: (movies: MovieListItem[]) => Promise<void>
}

const SEARCH_DEBOUNCE_MS = 300
const SEARCH_TAKE = 20

/**
 * シリーズへ追加する映画を検索・選択するダイアログ。
 */
export const SeriesMovieSelectDialog = ({
  registeredMovieIds,
  onCancel,
  onSubmit,
}: SeriesMovieSelectDialogProps) => {
  const [searchText, setSearchText] = useState('')
  const [candidates, setCandidates] = useState<MovieListItem[]>([])
  const [isSearching, setIsSearching] = useState(false)
  const [hasSearched, setHasSearched] = useState(false)
  const [searchError, setSearchError] = useState(false)
  const [selectedMovies, setSelectedMovies] = useState<MovieListItem[]>([])
  const [submitError, setSubmitError] = useState<string | null>(null)
  const [isSubmitting, setIsSubmitting] = useState(false)

  const handleSearchTextChange = (value: string) => {
    setSearchText(value)
    setCandidates([])
    setHasSearched(false)
    setSearchError(false)
    setIsSearching(Boolean(value.trim()))
  }

  useEffect(() => {
    const query = searchText.trim()
    if (!query) return

    let active = true
    const timerId = window.setTimeout(async () => {
      try {
        const results = (await getMoviesPage({ page: 1, take: SEARCH_TAKE, queryText: query })).results
        if (active) {
          setCandidates(results)
          setHasSearched(true)
        }
      } catch {
        if (active) setSearchError(true)
      } finally {
        if (active) setIsSearching(false)
      }
    }, SEARCH_DEBOUNCE_MS)

    return () => {
      active = false
      window.clearTimeout(timerId)
    }
  }, [searchText])

  const toggleSelection = (movie: MovieListItem) => {
    setSelectedMovies((prev) => prev.some(({ id }) => id === movie.id)
      ? prev.filter(({ id }) => id !== movie.id)
      : [...prev, movie])
  }

  const handleSubmit = async () => {
    const selection = selectedMovies.filter(({ id }) => !registeredMovieIds.includes(id))
    if (selection.length === 0) return

    setSubmitError(null)
    setIsSubmitting(true)

    try {
      await onSubmit(selection)
    } catch (error) {
      setSubmitError(
        error instanceof Error ? error.message : '映画の追加に失敗しました。',
      )
    } finally {
      setIsSubmitting(false)
    }
  }

  const selectedCount = selectedMovies.filter(({ id }) => !registeredMovieIds.includes(id)).length

  return (
    <CatalogEditorDialog titleId="series-movie-select-title" pending={isSubmitting} onCancel={onCancel}>
      <div className="catalog-editor-stack">
        <h2 id="series-movie-select-title">映画を追加</h2>
        <div className="catalog-editor-field">
          <label htmlFor="series-movie-search">作品名</label>
          <input
            id="series-movie-search"
            type="search"
            placeholder="作品名で検索"
            value={searchText}
            onChange={(event) => handleSearchTextChange(event.target.value)}
            autoComplete="off"
            disabled={isSubmitting}
          />
        </div>

        {isSearching ? <p className="catalog-editor-help" role="status">検索中...</p> : null}
        {searchError ? <p className="catalog-editor-field-error" role="alert">映画を検索できませんでした。</p> : null}
        {hasSearched && candidates.length === 0 ? <p className="catalog-editor-empty" role="status">該当する映画が見つかりません。</p> : null}
        {candidates.length > 0 ? (
          <ul className="catalog-editor-search-results" aria-label="映画の検索結果">
            {candidates.map((candidate) => {
              const isRegistered = registeredMovieIds.includes(candidate.id)
              const isSelected = selectedMovies.some(({ id }) => id === candidate.id)

              return (
                <li key={candidate.id}>
                  <button
                    type="button"
                    className="theater-button catalog-editor-result"
                    aria-pressed={isRegistered || isSelected}
                    onClick={() => toggleSelection(candidate)}
                    disabled={isRegistered || isSubmitting}
                  >
                    <MoviePoster imageUrl={candidate.thumbnailUrl} className="catalog-editor-result-poster" />
                    <span className="text-clamp-2" title={candidate.title}>{candidate.title}</span>
                    {isRegistered ? <span className="catalog-editor-help">追加済み</span> : null}
                  </button>
                </li>
              )
            })}
          </ul>
        ) : null}
        <p className="catalog-editor-help" role="status">{selectedCount} 作品を選択中</p>
        {submitError ? <p className="catalog-editor-field-error" role="alert">{submitError}</p> : null}

        <div className="catalog-editor-actions">
          <button type="button" className="theater-button" onClick={onCancel} disabled={isSubmitting}>キャンセル</button>
          <button
            type="button"
            className="theater-button theater-button-primary"
            onClick={() => void handleSubmit()}
            disabled={isSubmitting || selectedCount === 0}
          >
            {isSubmitting ? '追加中...' : '選択した映画を追加'}
          </button>
        </div>
      </div>
    </CatalogEditorDialog>
  )
}
