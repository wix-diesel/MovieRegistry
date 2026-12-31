import { useEffect, useReducer, useRef, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { MoviePoster } from '../components/main/MoviePoster'
import { ImportTaskProgress } from '../components/settings/ImportTaskProgress'
import { ImportTaskStatus } from '../components/settings/ImportTaskStatus'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import {
  externalProviderKeyToLabel,
  normalizeExternalProviderKey,
} from '../constants/movieEditOptions'
import type { ImportTaskDetail, RegisterStatus, RegisterStatusValue } from '../models/importTask'
import { ApiError } from '../services/httpClient'
import { fetchTaskDetail } from '../services/importTaskService'
import { getMovieCoreDetail } from '../services/movieService'
import { buildPageNumberWindow } from '../services/paginationService'
import { formatLocalDateTime, parseApiDateTime } from '../utils/apiDateTime'
import '../styles/movie-batch-register-result-page.css'

const PAGE_SIZE = 20

/** RegisterStatus を正規化する（バックエンド値 Failure/Skip → UI表示 Failed/Skipped） */
const normalizeRegisterStatus = (status: RegisterStatusValue): RegisterStatus => {
  if (typeof status === 'number') {
    if (status === 0) return 'Success'
    if (status === 2) return 'Skipped'
    return 'Failed'
  }
  if (typeof status === 'string') {
    const numericStatus = Number(status)
    if (Number.isFinite(numericStatus) && status.trim() !== '') {
      if (numericStatus === 0) return 'Success'
      if (numericStatus === 2) return 'Skipped'
      return 'Failed'
    }
    const lower = status.toLowerCase()
    if (lower === 'success') return 'Success'
    if (lower === 'skip' || lower === 'skipped') return 'Skipped'
  }
  return 'Failed'
}

/** ExternalProvider enum値（数値 / 文字列）を表示ラベルに変換する */
const normalizeProviderLabel = (provider: string | number): string =>
  externalProviderKeyToLabel(normalizeExternalProviderKey(provider))

/** 開始・終了日時から処理時間を 00m 00s 形式で返す */
const formatDuration = (startedAt: string | null, completedAt: string | null): string => {
  if (!startedAt || !completedAt) return '—'
  const ms = parseApiDateTime(completedAt).getTime() - parseApiDateTime(startedAt).getTime()
  const totalSeconds = Math.floor(ms / 1000)
  const minutes = Math.floor(totalSeconds / 60)
  const seconds = totalSeconds % 60
  return `${String(minutes).padStart(2, '0')}m ${String(seconds).padStart(2, '0')}s`
}

const formatDate = (value: string | null) =>
  formatLocalDateTime(value, { dateStyle: 'short', timeStyle: 'medium' })

/** taskId（GUID）を B-XXXXXXXX 形式に変換する */
const formatBatchId = (taskId: string): string =>
  `B-${taskId.slice(0, 8).toUpperCase()}`

/** ジョブが処理中（Ready/InProgress）か判定する */
const isProcessing = (status: unknown): boolean => {
  if (typeof status === 'number') return status === 0 || status === 1
  if (typeof status === 'string') {
    const lower = status.toLowerCase()
    if (lower === 'ready' || lower === 'inprogress') return true
    const numericStatus = Number(status)
    if (Number.isFinite(numericStatus) && status.trim() !== '') {
      return numericStatus === 0 || numericStatus === 1
    }
  }
  return false
}

const RESULT_META: Record<RegisterStatus, { label: string; className: string }> = {
  Success: { label: '登録済み', className: 'settings-success' },
  Failed: { label: '失敗', className: 'settings-error' },
  Skipped: { label: 'スキップ', className: 'settings-help' },
}

type ResultMovie = { title: string; mainImageUrl: string | null }

type FetchState = {
  data: ImportTaskDetail | null
  loading: boolean
  error: string | null
  notFound: boolean
  currentPage: number
  failedOnly: boolean
}

type FetchAction =
  | { type: 'FETCH_START' }
  | { type: 'FETCH_SUCCESS'; payload: ImportTaskDetail }
  | { type: 'FETCH_ERROR'; message: string }
  | { type: 'FETCH_NOT_FOUND' }
  | { type: 'PAGE_CHANGE'; page: number }
  | { type: 'FILTER_CHANGE'; failedOnly: boolean }

const initialFetchState: FetchState = {
  data: null,
  loading: true,
  error: null,
  notFound: false,
  currentPage: 0,
  failedOnly: false,
}

const fetchReducer = (state: FetchState, action: FetchAction): FetchState => {
  switch (action.type) {
    case 'FETCH_START':
      return initialFetchState
    case 'FETCH_SUCCESS':
      return { ...state, loading: false, data: action.payload }
    case 'FETCH_ERROR':
      return { ...state, loading: false, error: action.message }
    case 'FETCH_NOT_FOUND':
      return { ...state, loading: false, notFound: true }
    case 'FILTER_CHANGE':
      return { ...state, failedOnly: action.failedOnly, currentPage: 0 }
    case 'PAGE_CHANGE':
      return { ...state, currentPage: action.page }
  }
}

export function MovieBatchRegisterResultPage() {
  const { taskId } = useParams<{ taskId: string }>()
  const [fetchTrigger, setFetchTrigger] = useState(0)

  const [fetchState, dispatch] = useReducer(fetchReducer, initialFetchState)
  const { data, loading, error, notFound, currentPage, failedOnly } = fetchState

  const [movieCache, setMovieCache] = useState<Record<number, ResultMovie>>({})
  const fetchedMovieIds = useRef<Set<number>>(new Set())

  useEffect(() => {
    if (!taskId) return
    let active = true
    dispatch({ type: 'FETCH_START' })

    fetchTaskDetail(taskId)
      .then(detail => {
        if (!active) return
        dispatch({ type: 'FETCH_SUCCESS', payload: detail })
      })
      .catch((err: unknown) => {
        if (!active) return
        if (err instanceof ApiError && err.status === 404) {
          dispatch({ type: 'FETCH_NOT_FOUND' })
        } else if (err instanceof Error) {
          dispatch({ type: 'FETCH_ERROR', message: err.message })
        } else {
          dispatch({ type: 'FETCH_ERROR', message: 'データの取得に失敗しました。' })
        }
      })

    return () => {
      active = false
    }
  }, [taskId, fetchTrigger])

  useEffect(() => {
    if (!data?.results) return

    const items = failedOnly
      ? data.results.filter(item => normalizeRegisterStatus(item.status) === 'Failed')
      : data.results
    const pageStart = currentPage * PAGE_SIZE
    const movieIds = new Set(items.slice(pageStart, pageStart + PAGE_SIZE).flatMap(
      item => item.movieId != null && !fetchedMovieIds.current.has(item.movieId) ? [item.movieId] : [],
    ))

    for (const id of movieIds) {
      fetchedMovieIds.current.add(id)
      void getMovieCoreDetail(id).then(({ title, mainImageUrl }) => {
        setMovieCache(previous => ({ ...previous, [id]: { title, mainImageUrl } }))
      }).catch(() => {
        fetchedMovieIds.current.delete(id)
      })
    }
  }, [currentPage, data, failedOnly])

  const results = data?.results ?? []
  const displayedResults = failedOnly
    ? results.filter(item => normalizeRegisterStatus(item.status) === 'Failed')
    : results
  const totalPages = Math.ceil(displayedResults.length / PAGE_SIZE)
  const pageItems = displayedResults.slice(currentPage * PAGE_SIZE, (currentPage + 1) * PAGE_SIZE)
  const batchId = taskId ? formatBatchId(taskId) : '—'
  const processing = data ? isProcessing(data.status) : false
  const broadcast = data?.broadcast

  return (
    <SettingsLayout
      title={broadcast ? '映画一括登録結果' : '処理結果'}
      description={broadcast?.source ?? `ジョブID ${batchId}`}
      breadcrumbs={[{ to: '/settings/movie-registration', label: '映画一括登録' }]}
      actions={<Link className="theater-button" to="/settings/movie-registration">ジョブ一覧へ</Link>}
      narrow
    >
      {loading ? <p className="theater-panel settings-notice" role="status">処理結果を読み込み中...</p> : null}
      {notFound ? <p className="theater-panel settings-notice" role="status">ジョブが見つかりません（ID: {taskId}）</p> : null}
      {error ? (
        <div className="theater-panel settings-stack">
          <p className="settings-error" role="alert">{error}</p>
          <div className="settings-actions">
            <button type="button" className="theater-button" onClick={() => setFetchTrigger(t => t + 1)}>再試行</button>
          </div>
        </div>
      ) : null}

      {data ? (
        <>
          <section className="theater-panel settings-stack" aria-labelledby="import-summary-heading">
            <h2 id="import-summary-heading">実行概要</h2>
            <dl className="import-result-metadata">
              <div><dt>ステータス</dt><dd><ImportTaskStatus status={data.status} /></dd></div>
              {broadcast ? <>
                <div><dt>登録元</dt><dd>放送予定の一括登録</dd></div>
                <div><dt>放送予定の入力</dt><dd>{broadcast.inputCount}件</dd></div>
                <div><dt>新規登録した映画</dt><dd>{data.broadcastMovieCount ?? 0}件</dd></div>
              </> : <div><dt>プロバイダー</dt><dd>{results.length > 0 ? normalizeProviderLabel(results[0].provider) : '—'}</dd></div>}
              <div><dt>開始</dt><dd>{formatDate(data.startedAt)}</dd></div>
              <div><dt>終了</dt><dd>{formatDate(data.completedAt)}</dd></div>
              <div><dt>所要時間</dt><dd>{formatDuration(data.startedAt, data.completedAt)}</dd></div>
            </dl>
            <ImportTaskProgress key={data.taskId} task={data} refresh={() => setFetchTrigger(value => value + 1)} />
            {broadcast ? (
              <div className="settings-actions">
                <Link className="theater-button" to={`/settings/movie-broadcasts/${data.taskId}`}>放送予定の一括登録結果を見る</Link>
              </div>
            ) : processing ? (
              <div className="settings-actions">
                {!data.executionState && <p className="settings-help" role="status">処理中です。</p>}
                <button type="button" className="theater-button" onClick={() => setFetchTrigger(t => t + 1)}>最新の状態に更新</button>
              </div>
            ) : (
              <dl className="import-result-counts">
                <div><dt>登録</dt><dd className="settings-success">{data.successCount ?? '—'}</dd></div>
                <div><dt>スキップ</dt><dd>{data.skipCount ?? '—'}</dd></div>
                <div><dt>失敗</dt><dd className="settings-error">{data.failureCount ?? '—'}</dd></div>
              </dl>
            )}
          </section>

          <section className="theater-panel settings-stack" aria-labelledby="import-results-heading">
            <h2 id="import-results-heading">{broadcast ? 'このジョブで登録した映画' : '登録結果'}</h2>
            {!broadcast && results.length > 0 ? (
              <fieldset>
                <legend>表示対象</legend>
                <div className="settings-actions">
                  <button type="button" className="theater-button" aria-pressed={!failedOnly}
                    onClick={() => dispatch({ type: 'FILTER_CHANGE', failedOnly: false })}>すべて</button>
                  <button type="button" className="theater-button" aria-pressed={failedOnly}
                    onClick={() => dispatch({ type: 'FILTER_CHANGE', failedOnly: true })}>失敗</button>
                </div>
              </fieldset>
            ) : null}

            {displayedResults.length === 0 ? (
              <p className="settings-notice">{failedOnly ? '失敗した結果はありません。' : '結果がありません'}</p>
            ) : (
              <>
                <div className="settings-table-scroll" role="region" aria-label="取込結果" tabIndex={0}>
                  <table className="settings-table import-result-table">
                    <thead>
                      <tr>
                        <th scope="col">{broadcast ? 'TMDB ID' : '入力ID'}</th>
                        <th scope="col">作品</th>
                        <th scope="col">状態</th>
                        <th scope="col">{broadcast ? '作品情報の取得元' : '内訳'}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {pageItems.map((item, index) => {
                        const status = normalizeRegisterStatus(item.status)
                        const meta = RESULT_META[status]
                        const movie = item.movieId != null ? movieCache[item.movieId] : undefined
                        const title = item.title ?? movie?.title
                        return (
                          <tr key={currentPage * PAGE_SIZE + index}>
                            <td>
                              {item.providerId ?? '—'}
                              {!broadcast && <p className="settings-help">{normalizeProviderLabel(item.provider)}</p>}
                            </td>
                            <td>
                              {item.movieId != null && status !== 'Failed' ? (
                                <div className="settings-film">
                                  <MoviePoster imageUrl={movie?.mainImageUrl ?? null} className="settings-film-poster" />
                                  <Link to={`/movies/${item.movieId}`} className="theater-section-link">{title || '作品を表示'}</Link>
                                </div>
                              ) : title ?? '—'}
                            </td>
                            <td><span className={`settings-chip ${meta.className}`}>{meta.label}</span></td>
                            <td className={status === 'Failed' ? 'settings-error' : 'settings-help'}>{(broadcast ? item.source : item.errorMessage) ?? '—'}</td>
                          </tr>
                        )
                      })}
                    </tbody>
                  </table>
                </div>

                {totalPages > 1 ? (
                  <div className="settings-pagination">
                    <p className="settings-help">
                      {displayedResults.length}件中 {currentPage * PAGE_SIZE + 1}〜{Math.min((currentPage + 1) * PAGE_SIZE, displayedResults.length)}件を表示
                    </p>
                    <nav className="settings-actions" aria-label="登録結果のページ">
                      <button type="button" className="theater-icon-button" aria-label="最初のページ"
                        onClick={() => dispatch({ type: 'PAGE_CHANGE', page: 0 })} disabled={currentPage === 0}>
                        <span className="material-symbols-outlined" aria-hidden="true">first_page</span>
                      </button>
                      <button type="button" className="theater-icon-button" aria-label="前のページ"
                        onClick={() => dispatch({ type: 'PAGE_CHANGE', page: currentPage - 1 })} disabled={currentPage === 0}>
                        <span className="material-symbols-outlined" aria-hidden="true">chevron_left</span>
                      </button>
                      {buildPageNumberWindow(currentPage + 1, totalPages, 5).map(page => (
                        <button type="button" key={page} className="theater-button" aria-current={page === currentPage + 1 ? 'page' : undefined}
                          onClick={() => dispatch({ type: 'PAGE_CHANGE', page: page - 1 })}>{page}</button>
                      ))}
                      <button type="button" className="theater-icon-button" aria-label="次のページ"
                        onClick={() => dispatch({ type: 'PAGE_CHANGE', page: currentPage + 1 })} disabled={currentPage >= totalPages - 1}>
                        <span className="material-symbols-outlined" aria-hidden="true">chevron_right</span>
                      </button>
                      <button type="button" className="theater-icon-button" aria-label="最後のページ"
                        onClick={() => dispatch({ type: 'PAGE_CHANGE', page: totalPages - 1 })} disabled={currentPage >= totalPages - 1}>
                        <span className="material-symbols-outlined" aria-hidden="true">last_page</span>
                      </button>
                    </nav>
                  </div>
                ) : null}
              </>
            )}
          </section>
        </>
      ) : null}
    </SettingsLayout>
  )
}
