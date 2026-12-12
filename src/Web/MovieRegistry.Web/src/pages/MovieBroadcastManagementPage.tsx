import { useState } from 'react'
import { Link } from 'react-router-dom'
import { MoviePoster } from '../components/main/MoviePoster'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { BroadcastEditorDialog } from '../components/movie-detail/BroadcastEditorDialog'
import type { MovieBroadcast, MovieBroadcastImportItem, MovieBroadcastInput } from '../models/movieBroadcast'
import { createMovieBroadcast, deleteMovieBroadcast, getManagedMovieBroadcasts, importMovieBroadcasts, updateMovieBroadcast } from '../services/movieBroadcastService'
import { getMovieCoreDetail } from '../services/movieService'
import { broadcastDate, broadcastTime } from '../utils/broadcast'
import { BROADCAST_IMPORT_EXAMPLE, parseBroadcastImport } from '../utils/parseBroadcastImport'
import '../styles/movie-viewing-options.css'
import '../styles/broadcast-management-page.css'

const message = (error: unknown) => error instanceof Error ? error.message : '放送予定を処理できませんでした。'
const sortRows = (rows: MovieBroadcast[]) => [...rows].sort((a, b) => Date.parse(a.startsAt) - Date.parse(b.startsAt) || a.id - b.id)
const audioLabels = { Unknown: '未確認', Subtitled: '字幕', Dubbed: '吹替', Original: '原語' }

export const MovieBroadcastManagementPage = () => {
  const [mode, setMode] = useState<'manual' | 'json'>('manual')
  const [movieId, setMovieId] = useState('')
  const [movie, setMovie] = useState<{ id: number; title: string; imageUrl: string | null } | null>(null)
  const [rows, setRows] = useState<MovieBroadcast[]>([])
  const [editor, setEditor] = useState<{ value: MovieBroadcast | null } | null>(null)
  const [deleteTarget, setDeleteTarget] = useState<number | null>(null)
  const [json, setJson] = useState('')
  const [preview, setPreview] = useState<MovieBroadcastImportItem[] | null>(null)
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

  const changeJson = (value: string) => { setJson(value); setPreview(null); setFeedback(null) }
  const readFile = async (file: File | undefined) => {
    if (!file) return
    setPreview(null)
    setFeedback(null)
    setPending(true)
    try {
      if (file.size > 1024 * 1024) throw new Error('JSONファイルは1MB以下にしてください。')
      setJson(await file.text())
    } catch (error) { setFeedback({ error: true, text: message(error) }) }
    finally { setPending(false) }
  }
  const validateJson = () => {
    setFeedback(null)
    try { setPreview(parseBroadcastImport(json)) }
    catch (error) { setPreview(null); setFeedback({ error: true, text: message(error) }) }
  }
  const importJson = async () => {
    if (!preview || pending) return
    setPending(true)
    setFeedback(null)
    try {
      const result = await importMovieBroadcasts(preview)
      setFeedback({ error: false, text: `${result.importedCount}件を登録しました。重複${result.skippedCount}件はスキップしました。` })
      setPreview(null)
      setMovie(null)
      setRows([])
    } catch (error) { setFeedback({ error: true, text: message(error) }) }
    finally { setPending(false) }
  }

  return (
    <SettingsLayout title="BS・CS放送管理" description="映画IDを指定して、放送予定を個別またはJSONで登録できます。" breadcrumbs={[]} narrow>
      <fieldset>
        <legend>登録方法</legend>
        <div className="settings-actions">
          <button type="button" className="theater-button" aria-pressed={mode === 'manual'} disabled={pending}
            onClick={() => { setMode('manual'); setFeedback(null) }}>手動登録</button>
          <button type="button" className="theater-button" aria-pressed={mode === 'json'} disabled={pending}
            onClick={() => { setMode('json'); setFeedback(null) }}>JSON一括登録</button>
        </div>
      </fieldset>
      {feedback ? (
        <p className={`settings-notice ${feedback.error ? 'settings-error' : 'settings-success'}`}
          role={feedback.error ? 'alert' : 'status'}>{feedback.text}</p>
      ) : null}

      {mode === 'manual' ? (
        <>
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
              <p className="settings-help">過去・30日後以降を含むすべての予定を表示しています。日時は日本時間です。</p>
              {rows.length ? (
                <div className="settings-table-scroll" role="region" aria-labelledby="broadcast-list-heading" tabIndex={0}>
                  <table className="settings-table">
                    <thead>
                      <tr>
                        <th scope="col">開始 / 終了（JST）</th>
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
        </>
      ) : (
        <>
          <section className="theater-panel settings-stack" aria-labelledby="broadcast-json-heading">
            <h2 id="broadcast-json-heading">JSONでまとめて登録</h2>
            <p>映画ごとの <code>movieId</code> と放送予定を <code>items</code> に指定します。1回500件まで登録できます。</p>
            <p className="settings-help">日時には +09:00 または Z などのタイムゾーンを付けてください。入力不備や存在しない映画IDがある場合は全件登録しません。登録済みの放送はスキップします。</p>
            <label className="settings-field">
              JSONを貼り付け
              <textarea rows={7} value={json} disabled={pending} onChange={event => changeJson(event.target.value)}
                spellCheck={false} placeholder={'{ "items": [...] }'} />
            </label>
            <label className="settings-field">
              JSONファイル（1MB以下）
              <input type="file" accept=".json,application/json" disabled={pending}
                onChange={event => {
                  const file = event.target.files?.[0]
                  event.target.value = ''
                  void readFile(file)
                }} />
            </label>
            <details className="broadcast-json-example">
              <summary>JSONの書式とサンプル</summary>
              <p>必須：movieId、band、channelName、startsAt、endsAt。movieIdはMovieRegistryの映画IDです。</p>
              <p>audio：Unknown（未確認・省略時）、Subtitled（字幕）、Dubbed（吹替）、Original（原語）。isFree：true（無料）、false（有料）、null（未確認）。その他の項目は省略できます。</p>
              <pre tabIndex={0} role="region" aria-label="JSONのサンプル">{BROADCAST_IMPORT_EXAMPLE}</pre>
              <p>同じ映画ID・放送種別・チャンネル名・開始日時は重複として扱い、最初の予定を保持します。修正は手動登録の一覧から行えます。</p>
            </details>
            <div className="settings-actions">
              <button type="button" disabled={pending || !json.trim()} className="theater-button theater-button-primary"
                onClick={validateJson}>取り込み内容を確認</button>
            </div>
            {pending && !preview ? <p className="settings-notice" role="status">JSONファイルを読み込み中...</p> : null}
          </section>
          {preview ? (
            <section className="theater-panel settings-stack" aria-labelledby="broadcast-preview-heading">
              <h2 id="broadcast-preview-heading">取り込み内容：{preview.length}件</h2>
              <p className="settings-help">映画IDの存在確認は登録時に行います。表示時刻は日本時間です。</p>
              <div className="settings-table-scroll" role="region" aria-labelledby="broadcast-preview-heading" tabIndex={0}>
                <table className="settings-table">
                  <thead>
                    <tr>
                      <th scope="col">映画ID</th>
                      <th scope="col">放送局</th>
                      <th scope="col">開始（JST）</th>
                      <th scope="col">終了（JST）</th>
                    </tr>
                  </thead>
                  <tbody>{preview.map((row, index) => (
                    <tr key={index}>
                      <td>{row.movieId}</td>
                      <td>{row.band} / {row.channelName}</td>
                      <td>{broadcastDate(row.startsAt)} {broadcastTime(row.startsAt)}</td>
                      <td>{broadcastDate(row.endsAt)} {broadcastTime(row.endsAt)}</td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
              <div className="settings-actions">
                <button type="button" className="theater-button theater-button-primary" disabled={pending} onClick={() => void importJson()}>
                  {pending ? '登録中...' : `${preview.length}件を登録`}
                </button>
              </div>
            </section>
          ) : null}
        </>
      )}
      {editor ? <BroadcastEditorDialog key={editor.value?.id ?? 'new'} value={editor.value} onClose={() => setEditor(null)} onSave={save} /> : null}
    </SettingsLayout>
  )
}
