import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { hasAnyRole, WRITER_ROLES } from '../auth/roles'
import { Footer } from '../components/main/Footer'
import { MainMenuBar } from '../components/main/MainMenuBar'
import { buildPageTitle } from '../config/appConfig'
import type { OwnershipIdSource, OwnershipImportResult, OwnershipImportStatus } from '../models/ownershipImport'
import { addOwnershipImport, previewOwnershipImport } from '../services/ownershipImportService'
import { parseOwnershipIds } from '../utils/parseOwnershipIds'
import '../styles/collection.css'
import '../styles/owned-movies-import-page.css'

const STATUS_LABELS: Record<OwnershipImportStatus, string> = {
  Ready: '登録可能', Added: '登録しました', AlreadyOwned: '所有済み', Duplicate: '重複',
  NotFound: '映画情報が未登録', Invalid: '入力エラー', Ambiguous: '映画を特定できません',
}

export function OwnedMoviesImportPage() {
  const { accountName, logout, roles } = useAuth()
  const [source, setSource] = useState<OwnershipIdSource>('Registry')
  const [text, setText] = useState('')
  const [results, setResults] = useState<OwnershipImportResult[] | null>(null)
  const [selected, setSelected] = useState<Set<number>>(new Set())
  const [phase, setPhase] = useState<'idle' | 'preview' | 'add'>('idle')
  const [completed, setCompleted] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const busy = useRef(false)
  const requestId = useRef(0)
  const items = parseOwnershipIds(text, source)
  const isBusy = phase !== 'idle'
  const canWrite = hasAnyRole(roles, WRITER_ROLES)
  const ready = results?.filter(row => row.status === 'Ready') ?? []
  const placeholders: Record<OwnershipIdSource, string> = {
    Registry: '例: 123, 456, 789', Tmdb: '例: 550, 157336, 120',
    Imdb: '例: tt0137523, tt0133093', Mixed: 'registry:123\ntmdb:550\nimdb:tt0133093',
  }

  useEffect(() => {
    document.title = buildPageTitle('所有映画を一括登録')
    return () => { requestId.current += 1 }
  }, [])

  const invalidate = () => {
    setResults(null)
    setSelected(new Set())
    setCompleted(false)
    setError(null)
  }

  const submit = async (mode: 'preview' | 'add') => {
    if (busy.current || items.length === 0 || items.length > 500) return
    const submittedItems = mode === 'preview' ? items : items.filter(item => selected.has(item.inputIndex))
    if (submittedItems.length === 0) return
    busy.current = true
    const currentRequest = ++requestId.current
    setPhase(mode)
    setError(null)
    try {
      const response = await (mode === 'preview'
        ? previewOwnershipImport(submittedItems) : addOwnershipImport(submittedItems))
      if (requestId.current !== currentRequest) return
      if (mode === 'preview') {
        setResults(response)
        setSelected(new Set(response.filter(row => row.status === 'Ready').map(row => row.inputIndex)))
        setCompleted(false)
      } else {
        const updated = new Map(response.map(row => [row.inputIndex, row]))
        setResults(previous => previous?.map(row => updated.get(row.inputIndex) ?? row) ?? response)
        setSelected(new Set())
        setCompleted(true)
      }
    } catch (err) {
      if (requestId.current === currentRequest) {
        setError(err instanceof Error ? err.message : '処理に失敗しました。再度お試しください。')
      }
    } finally {
      busy.current = false
      if (requestId.current === currentRequest) setPhase('idle')
    }
  }

  const toggleSelection = (inputIndex: number) => {
    setSelected(previous => {
      const next = new Set(previous)
      if (next.has(inputIndex)) next.delete(inputIndex)
      else next.add(inputIndex)
      return next
    })
  }

  return (
    <div className="theater-page">
      <a href="#main-content" className="theater-skip-link theater-button">メインコンテンツへ</a>
      <MainMenuBar activeKey="owned" accountName={accountName} onLogout={logout} />
      <main id="main-content" tabIndex={-1} className="theater-width collection-main collection-main-narrow ownership-import">
        <nav className="collection-breadcrumbs" aria-label="パンくずリスト">
          <Link to="/owned">所有映画</Link>
          <span aria-hidden="true">›</span>
          <span aria-current="page">所有映画を一括登録</span>
        </nav>
        <header className="collection-heading">
          <div>
            <h1 className="theater-title">所有映画を一括登録</h1>
            <p>登録済みの映画をIDで所有映画に追加できます。所有済みのメモと登録日時は保持されます。</p>
          </div>
        </header>

        <section className="theater-panel ownership-import-section" aria-labelledby="ownership-input-heading">
          <h2 id="ownership-input-heading">映画IDの入力</h2>
          <form className="ownership-import-form" onSubmit={(event) => {
            event.preventDefault()
            void submit('preview')
          }}>
            <div className="collection-field">
              <label htmlFor="ownership-source">IDの種類</label>
              <select id="ownership-source" value={source} disabled={isBusy}
                onChange={event => { setSource(event.target.value as OwnershipIdSource); invalidate() }}>
                <option value="Registry">Movie Registry</option>
                <option value="Tmdb">TMDb</option>
                <option value="Imdb">IMDb</option>
                <option value="Mixed">混在</option>
              </select>
            </div>
            <div className="collection-field">
              <label htmlFor="ownership-ids">映画ID</label>
              <textarea id="ownership-ids" rows={5} value={text} disabled={isBusy}
                placeholder={placeholders[source]} aria-describedby="ownership-input-help ownership-input-count"
                aria-invalid={items.length > 500}
                onChange={event => { setText(event.target.value); invalidate() }} />
            </div>
            <div>
              <p id="ownership-input-help" className="collection-muted">
                IDは改行またはカンマで区切り、最大500件まで入力できます。
                {source === 'Mixed' && ' 混在の場合は registry:、tmdb:、imdb: を付けてください。'}
              </p>
              <p id="ownership-input-count" className={items.length > 500 ? 'collection-error' : 'collection-muted'}>
                {items.length} / 500件{items.length > 500 && '。500件以内で入力してください。'}
              </p>
            </div>
            <div className="ownership-import-actions">
              <button type="submit" className="theater-button theater-button-primary"
                disabled={isBusy || items.length === 0 || items.length > 500}>
                {phase === 'preview' ? '確認中…' : '登録内容を確認'}
              </button>
              {canWrite && (
                <Link className="theater-button" to="/settings/movie-registration">
                  未登録作品の映画情報を登録する
                </Link>
              )}
            </div>
          </form>
          {error && !results && <p className="collection-error" role="alert">{error}</p>}
        </section>

        {results && (
          <section className="theater-panel ownership-import-section" aria-labelledby="ownership-result-heading">
            <h2 id="ownership-result-heading">{completed ? '登録結果' : '登録内容の確認'}</h2>
            {!completed && (
              <p className="collection-muted">登録する作品を選択できます。未登録のIDは登録対象に含まれません。</p>
            )}
            <p className="ownership-import-summary" role="status">
              {completed
                ? `追加 ${results.filter(row => row.status === 'Added').length}作品`
                : `入力 ${results.length}件／登録可能 ${ready.length}作品`}
              {' ／所有済み '}{results.filter(row => row.status === 'AlreadyOwned').length}作品
              {' ／重複 '}{results.filter(row => row.status === 'Duplicate').length}件
              {' ／エラー '}{results.filter(row => ['Invalid', 'NotFound', 'Ambiguous'].includes(row.status)).length}件
            </p>
            <div className="ownership-import-table-wrap" tabIndex={0} role="region" aria-label="所有映画の確認結果">
              <table className="ownership-import-table">
                <thead><tr><th scope="col">選択</th><th scope="col">映画・入力ID</th><th scope="col">状態</th></tr></thead>
                <tbody>
                  {results.map(row => (
                    <tr key={row.inputIndex}>
                      <td>{row.status === 'Ready' && !completed
                        ? <input type="checkbox" aria-label={`${row.title ?? row.id}を登録`} checked={selected.has(row.inputIndex)}
                          disabled={isBusy} onChange={() => toggleSelection(row.inputIndex)} /> : '—'}</td>
                      <td>
                        {row.movieId && <Link className="text-clamp-2" title={row.title ?? undefined} to={`/movies/${row.movieId}`}>{row.title}</Link>}
                        {row.releaseYear && `（${row.releaseYear}）`}
                        <small>入力 {row.inputIndex + 1}：{row.source}:{row.id}</small>
                      </td>
                      <td>
                        <span className={`collection-chip ownership-status-${row.status}`}>
                          {completed && row.status === 'Ready' ? '未選択' : STATUS_LABELS[row.status]}
                        </span>
                        {row.message && <small>{row.message}</small>}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {error && <p className="collection-error" role="alert">{error}</p>}
            <div className="ownership-import-actions">
              {completed ? (
                <>
                  <p>未選択の作品を追加する場合は、もう一度確認してください。</p>
                  <Link className="theater-button" to="/owned">所有映画を見る</Link>
                </>
              ) : (
                <button type="button" className="theater-button theater-button-primary"
                  disabled={isBusy || selected.size === 0} onClick={() => void submit('add')}>
                  {phase === 'add' ? '登録中…' : `${selected.size}作品を所有映画に登録`}
                </button>
              )}
            </div>
          </section>
        )}
      </main>
      <Footer />
    </div>
  )
}
