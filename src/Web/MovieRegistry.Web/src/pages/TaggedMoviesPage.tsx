import { useEffect, useMemo, useState } from 'react'
import { useParams } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { CatalogListPage } from '../components/main/CatalogListPage'
import { MovieListCard } from '../components/main/MovieListCard'
import { TagFilterHeader } from '../components/main/TagFilterHeader'
import { buildPageTitle } from '../config/appConfig'
import { MOVIE_SORT_OPTIONS } from '../constants/movieListSort'
import { useListCondition } from '../hooks/useListCondition'
import type { MovieListPageResult } from '../models/movie'
import { getMoviesPage } from '../services/movieService'
import { fetchTag } from '../services/tagService'
import '../styles/movies-page.css'

const EMPTY_PAGE: MovieListPageResult = {
  page: 1,
  totalPage: 0,
  totalResults: 0,
  results: [],
}

const DEFAULT_SORT_BY = 'default'
const SEARCH_DEBOUNCE_MS = 400

const buildMovieDetailPath = (movieId: number): string => `/movies/${movieId}`

/** 指定したタグが付与された映画の一覧ページ */
export const TaggedMoviesPage = () => {
  const { id } = useParams()
  const { logout, accountName } = useAuth()
  const [pageData, setPageData] = useState<MovieListPageResult>(EMPTY_PAGE)
  const [tagName, setTagName] = useState('')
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

  const tagId = useMemo(() => {
    const parsed = Number(id)
    return Number.isInteger(parsed) && parsed > 0 ? parsed : null
  }, [id])

  useEffect(() => {
    if (tagId === null) {
      return
    }

    let cancelled = false

    void (async () => {
      setLoading(true)
      setErrorMessage(null)

      try {
        const [tag, response] = await Promise.all([
          fetchTag(tagId),
          getMoviesPage({
            page: currentPage,
            take: 50,
            queryText: appliedQueryText,
            sortSelection: sortBy,
            sortDirection,
            tagId,
          }),
        ])

        if (cancelled) {
          return
        }

        // 人物タグで映画一覧を開いた場合は結果が常に空になるため、その旨を明示する
        if (tag.kind !== 'Movie') {
          setTagName(tag.name)
          setErrorMessage('このタグは映画タグではありません。')
          return
        }

        // 総ページ数を超えるページが指定された場合は検索・ソート条件を保ったまま 1 ページ目へ戻す
        if (response.totalPage > 0 && response.page > response.totalPage) {
          applyCondition({ page: 1 })
          return
        }

        setTagName(tag.name)
        setPageData(response)
        setErrorMessage(null)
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
  }, [
    applyCondition,
    appliedQueryText,
    currentPage,
    reloadToken,
    sortBy,
    sortDirection,
    tagId,
  ])

  useEffect(() => {
    document.title = buildPageTitle(tagName ? `「${tagName}」の映画` : 'タグ付き映画')
  }, [tagName])

  // ID 不正時はフェッチを行わず、その場でエラー表示する
  const displayError = tagId === null ? 'タグ ID が不正です。' : errorMessage
  const displayLoading = tagId === null ? false : loading

  return (
    <CatalogListPage
      activeMenuKey="movies"
      accountName={accountName}
      onLogout={logout}
      headerSlot={
        <TagFilterHeader
          tagName={tagName}
          heading="の映画"
          fallbackHeading="タグで絞り込んだ映画"
          catalogLink={{ to: '/movies', label: '映画一覧' }}
        />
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
      searchInputId="tagged-movies-search-input"
      loading={displayLoading}
      errorMessage={displayError}
      statusMessage="映画一覧を読み込み中..."
      emptyMessage="このタグが付いた映画はありません。"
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
      listAriaLabel="tagged movies list"
      paginationAriaLabel="tagged movies pagination"
    />
  )
}
