import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { MoviePoster } from '../components/main/MoviePoster'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { BroadcastEditorDialog } from '../components/movie-detail/BroadcastEditorDialog'
import type { MovieBroadcast, MovieBroadcastInput } from '../models/movieBroadcast'
import { createMovieBroadcast, deleteMovieBroadcast, getManagedMovieBroadcasts, updateMovieBroadcast } from '../services/movieBroadcastService'
import { getMovieCoreDetail } from '../services/movieService'
import { broadcastDate, broadcastTime } from '../utils/broadcast'
import { BroadcastImportForm } from '../components/settings/BroadcastImportForm'
import { BroadcastImportHistory } from '../components/settings/BroadcastImportHistory'
import '../styles/movie-viewing-options.css'
import '../styles/broadcast-management-page.css'

const message = (error: unknown) => error instanceof Error ? error.message : '放送予定を処理できませんでした。'
const sortRows = (rows: MovieBroadcast[]) => [...rows].sort((a, b) => Date.parse(a.startsAt) - Date.parse(b.startsAt) || a.id - b.id)
const audioLabels = { Unknown: '未確認', Subtitled: '字幕', Dubbed: '吹替', Original: '原語' }

export const MovieBroadcastManagementPage = () => {
  const [params, setParams] = useSearchParams()
  const view = params.get('view')
  const mode = view === 'history' || view === 'json' ? view : 'manual'
  const [accepted, setAccepted] = useState(false)
  const [movieId, setMovieId] = useState('')
  const [movie, setMovie] = useState<{ id: number; title: string; imageUrl: string | null } | null>(null)
  const [rows, setRows] = useState<MovieBroadcast[]>([])
  const [editor, setEditor] = useState<{ value: MovieBroadcast | null } | null>(null)
  const [deleteTarget, setDeleteTarget] = useState<number | null>(null)
  const [pending, setPending] = useState(false)
  const [feedback, setFeedback] = useState<{ error: boolean; text: string } | null>(null)

  const loadMovie = async () => {
    if (pending) return
    setFeedback(null)
    setMovie(null)
    setRows([])
    setDeleteTarget(null)
    const id = Number(movieId)
    if (!/^\d+$/.test(movieId) || !Number.isSafeInteger(id) || id <= 0) {
      setFeedback({ error: true, text: 'MovieRegistryの映画IDを正の整数で入力してください。' })
      return
    }
    setPending(true)
    try {
      const [detail, items] = await Promise.all([getMovieCoreDetail(id), getManagedMovieBroadcasts(id)])
      setMovie({ id, title: detail.title, imageUrl: detail.mainImageUrl })
      setRows(sortRows(items))
    } catch (error) { setFeedback({ error: true, text: message(error) }) }
    finally { setPending(false) }
  }

  const save = async (input: MovieBroadcastInput) => {
    if (!movie || !editor) return
    const saved = editor.value
      ? await updateMovieBroadcast(movie.id, editor.value.id, input)
      : await createMovieBroadcast(movie.id, input)
    setRows(current => sortRows([...current.filter(row => row.id !== saved.id), saved]))
    setEditor(null)
    setFeedback({ error: false, text: '放送予定を保存しました。' })
  }

  const remove = async (id: number) => {
    if (!movie || pending) return
    setPending(true)
    setFeedback(null)
    try {
      await deleteMovieBroadcast(movie.id, id)
      setRows(current => current.filter(row => row.id !== id))
      setDeleteTarget(null)
      setFeedback({ error: false, text: '放送予定を削除しました。' })
    } catch (error) { setFeedback({ error: true, text: message(error) }) }
    finally { setPending(false) }
  }

  const selectMode = (next: 'manual' | 'json' | 'history') => {
    setFeedback(null)
    setAccepted(false)
    setParams(next === 'manual' ? {} : { view: next })
  }

  return (
    <SettingsLayout title="BS・CS放送管理" description="映画IDを指定して、放送予定を個別またはJSON・CSVで登録できます。" breadcrumbs={[]} narrow>
      <fieldset>
        <legend>放送予定の管理</legend>
        <div className="settings-actions">
          <button type="button" className="theater-button" aria-pressed={mode === 'manual'} disabled={pending}
            aria-controls="broadcast-manual" onClick={() => selectMode('manual')}>手動登録</button>
          <button type="button" className="theater-button" aria-pressed={mode === 'json'} disabled={pending}
            aria-controls="broadcast-json" onClick={() => selectMode('json')}>JSON・CSV一括登録</button>
          <button type="button" className="theater-button" aria-pressed={mode === 'history'} disabled={pending}
            aria-controls="broadcast-history" onClick={() => selectMode('history')}>一括登録履歴</button>
        </div>
      </fieldset>
      {feedback ? (
        <p className={`settings-notice ${feedback.error ? 'settings-error' : 'settings-success'}`}
          role={feedback.error ? 'alert' : 'status'}>{feedback.text}</p>
      ) : null}

      <div id="broadcast-manual" className="settings-stack broadcast-management-view" hidden={mode !== 'manual'}>
        <section className="theater-panel settings-stack" aria-labelledby="broadcast-movie-heading">
          <h2 id="broadcast-movie-heading">対象の映画</h2>
          <form className="settings-actions broadcast-movie-lookup" onSubmit={event => { event.preventDefault(); void loadMovie() }}>
            <label className="settings-field">
              MovieRegistryの映画ID
              <input inputMode="numeric" required value={movieId} disabled={pending} placeholder="例：123"
                onChange={event => {
                  setMovieId(event.target.value)
                  setMovie(null)
                  setRows([])
                  setFeedback(null)
                  setDeleteTarget(null)
                }} />
            </label>
            <button type="submit" className="theater-button theater-button-primary" disabled={pending}>映画を確認</button>
          </form>
          <p className="settings-help">映画詳細ページのURL「/movies/123」の数字を指定します。</p>
          {pending && !movie ? <p className="settings-notice" role="status">映画と放送予定を読み込み中...</p> : null}
        </section>
        {movie ? (
          <section className="theater-panel settings-stack" aria-labelledby="broadcast-list-heading">
            <div className="settings-panel-heading">
              <h2 id="broadcast-list-heading">登録済み放送予定</h2>
              <span className="settings-chip">{rows.length}件</span>
            </div>
            <div className="settings-film">
              <MoviePoster imageUrl={movie.imageUrl} className="settings-film-poster" />
              <div>
                <Link className="theater-section-link text-clamp-2" title={movie.title} to={`/movies/${movie.id}`}>{movie.title}</Link>
                <p className="settings-help">映画ID {movie.id}</p>
              </div>
            </div>
            <p className="settings-help">過去・30日後以降を含むすべての予定を表示しています。日時は端末の現地時間です。</p>
            {rows.length ? (
              <div className="settings-table-scroll" role="region" aria-labelledby="broadcast-list-heading" tabIndex={0}>
                <table className="settings-table">
                  <thead>
                    <tr>
                      <th scope="col">開始 / 終了</th>
                      <th scope="col">放送局</th>
                      <th scope="col">音声・料金・画質</th>
                      <th scope="col">操作</th>
                    </tr>
                  </thead>
                  <tbody>{rows.map(row => (
                    <tr key={row.id}>
                      <td>{broadcastDate(row.startsAt)} {broadcastTime(row.startsAt)}<br />
                        <span className="settings-help">〜 {broadcastDate(row.endsAt)} {broadcastTime(row.endsAt)}</span>
                      </td>
                      <td>
                        <span className="settings-chip">{row.band}</span> {row.channelName}
                        {row.channelNumber ? <small> {row.channelNumber}</small> : null}
                      </td>
                      <td>
                        {audioLabels[row.audio]} / {row.isFree == null ? '料金未確認' : row.isFree ? '無料' : '有料'}
                        {row.quality ? ` / ${row.quality}` : ''}
                      </td>
                      <td>
                        {deleteTarget === row.id ? (
                          <div className="settings-actions">
                            <span>削除しますか？</span>
                            <button type="button" className="theater-button settings-error" disabled={pending} onClick={() => void remove(row.id)}>削除する</button>
                            <button type="button" className="theater-button" disabled={pending} onClick={() => setDeleteTarget(null)}>キャンセル</button>
                          </div>
                        ) : (
                          <div className="settings-actions">
                            <button type="button" className="theater-button" disabled={pending}
                              onClick={() => { setFeedback(null); setEditor({ value: row }) }}>編集</button>
                            <button type="button" className="theater-button settings-error" disabled={pending} onClick={() => setDeleteTarget(row.id)}>削除</button>
                          </div>
                        )}
                      </td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
            ) : <p className="settings-notice">放送予定はまだ登録されていません。</p>}
            <div className="settings-actions">
              <button type="button" className="theater-button theater-button-primary" disabled={pending}
                onClick={() => { setFeedback(null); setEditor({ value: null }) }}>放送予定を追加</button>
            </div>
          </section>
        ) : null}
      </div>
      <div id="broadcast-json" className="settings-stack broadcast-management-view" hidden={mode !== 'json'}>
        <BroadcastImportForm onAccepted={() => {
          selectMode('history')
          setAccepted(true)
          setMovie(null)
          setRows([])
        }} />
      </div>
      <div id="broadcast-history" className="settings-stack broadcast-management-view" hidden={mode !== 'history'}>
        {mode === 'history' && <>
          {accepted && <p className="settings-notice settings-success" role="status">登録ジョブを受け付けました。この履歴で結果を確認できます。</p>}
          <BroadcastImportHistory />
        </>}
      </div>
      {editor ? <BroadcastEditorDialog key={editor.value?.id ?? 'new'} value={editor.value} onClose={() => setEditor(null)} onSave={save} /> : null}
    </SettingsLayout>
  )
}
