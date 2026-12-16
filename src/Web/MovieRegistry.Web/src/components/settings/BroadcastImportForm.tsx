import { useState } from 'react'
import type { BroadcastImportPreview, BroadcastImportRequest } from '../../models/movieBroadcast'
import { createBroadcastImport, previewBroadcastImport } from '../../services/importTaskService'
import { BROADCAST_IMPORT_EXAMPLE, parseBroadcastImport } from '../../utils/parseBroadcastImport'
import { BROADCAST_CSV_EXAMPLE, parseBroadcastCsv } from '../../utils/parseBroadcastCsv'
import { BroadcastImportCounts, BroadcastImportTable } from './BroadcastImportTable'

export function BroadcastImportForm({ onAccepted }: { onAccepted: () => void }) {
  const [input, setInput] = useState('')
  const [source, setSource] = useState<string>()
  const [registerMissingMovies, setRegisterMissingMovies] = useState(false)
  const [registerWithoutTmdb, setRegisterWithoutTmdb] = useState(false)
  const [preview, setPreview] = useState<{ request: BroadcastImportRequest; outcome: BroadcastImportPreview } | null>(null)
  const [pending, setPending] = useState<'file' | 'preview' | 'submit' | null>(null)
  const [error, setError] = useState<string>()

  function invalidate() {
    setError(undefined)
    setPreview(null)
  }

  async function readFile(file: File) {
    invalidate()
    setInput('')
    setSource(undefined)
    setPending('file')
    try {
      if (file.size > 1024 * 1024) throw new Error('ファイルは1MB以下にしてください。')
      setInput(await file.text())
      setSource(file.name)
    } catch (issue) {
      setError(issue instanceof Error ? issue.message : 'ファイルを読み込めませんでした。')
    } finally {
      setPending(null)
    }
  }

  async function confirm() {
    invalidate()
    setPending('preview')
    try {
      const data = input.trimStart()
      if (data.includes('�')) throw new Error('ファイルの文字コードをUTF-8にしてください。')
      const items = data.startsWith('{') || data.startsWith('[') ? parseBroadcastImport(data) : parseBroadcastCsv(data)
      const request = {
        items, source, registerMissingMovies,
        registerWithoutTmdb: registerMissingMovies && registerWithoutTmdb,
      }
      const outcome = await previewBroadcastImport(request)
      setPreview({ request, outcome })
    } catch (issue) {
      setError(issue instanceof Error ? issue.message : '取り込み内容を確認できませんでした。')
    } finally {
      setPending(null)
    }
  }

  async function submit() {
    if (!preview || pending) return
    setError(undefined)
    setPending('submit')
    try {
      await createBroadcastImport(preview.request)
      invalidate()
      setInput('')
      setSource(undefined)
      onAccepted()
    } catch (issue) {
      setError(issue instanceof Error ? issue.message : '登録ジョブを受け付けられませんでした。')
    } finally {
      setPending(null)
    }
  }

  return (
    <>
      <form className="theater-panel settings-stack" aria-labelledby="broadcast-json-heading"
        onSubmit={event => { event.preventDefault(); if (!pending) void confirm() }}>
        <h2 id="broadcast-json-heading">JSON・CSVでまとめて登録</h2>
        <div className="broadcast-import-grid">
          <label className="settings-field">JSON・CSVを貼り付け
            <textarea rows={7} value={input} disabled={pending != null} spellCheck={false} placeholder={'{ "items": [...] }'}
              onChange={event => { setInput(event.target.value); setSource(undefined); invalidate() }} />
          </label>
          <div className="settings-stack">
            <label className="settings-field">JSON・CSVファイル（1MB以下）
              <input type="file" accept=".json,application/json,.csv,text/csv" disabled={pending != null} onChange={event => {
                const file = event.target.files?.[0]
                event.target.value = ''
                if (file) void readFile(file)
              }} />
            </label>
            {source && <p className="settings-help">読み込んだファイル {source}</p>}
            <p className="settings-help">1回500件まで。CSVはUTF-8で保存してください。映画は <code>movieId</code>、<code>tmdbId</code>、作品名のいずれかで指定します。</p>
          </div>
        </div>
        <details className="broadcast-json-example">
          <summary>JSON・CSVの書式とサンプル</summary>
          <p>CSVは先頭行に列名を指定します。タイムゾーンのない日時は日本時間として扱います。</p>
          <pre tabIndex={0} role="region" aria-label="CSVのサンプル">{BROADCAST_CSV_EXAMPLE}</pre>
          <p>各行に放送種別（<code>band</code>）、放送局（<code>channelName</code>）、開始・終了日時（<code>startsAt</code>・<code>endsAt</code>）を指定します。JSONの日時には +09:00 や Z を付けます。</p>
          <p>作品名は <code>title</code>、製作年は <code>productionYear</code> で指定します。入力した作品情報から映画を登録する場合は作品名が必須です。</p>
          <p><code>audio</code> は Unknown（未確認・省略時）、Subtitled（字幕）、Dubbed（吹替）、Original（原語）。<code>isFree</code> は true（無料）、false（有料）、null（未確認）です。</p>
          <pre tabIndex={0} role="region" aria-label="JSONのサンプル">{BROADCAST_IMPORT_EXAMPLE}</pre>
        </details>
        <div className="broadcast-import-grid broadcast-import-policies">
          <fieldset disabled={pending != null}>
            <legend>MovieRegistryに未登録の映画</legend>
            <div className="settings-actions">
              <label><input type="radio" name="broadcast-catalog" checked={!registerMissingMovies}
                onChange={() => { setRegisterMissingMovies(false); invalidate() }} />放送予定をスキップ</label>
              <label><input type="radio" name="broadcast-catalog" checked={registerMissingMovies}
                onChange={() => { setRegisterMissingMovies(true); invalidate() }} />映画も新規登録する</label>
            </div>
            <p className="settings-help">存在しない <code>movieId</code> の行と重複する放送予定は常にスキップします。</p>
          </fieldset>
          <fieldset disabled={!registerMissingMovies || pending != null} aria-describedby="broadcast-tmdb-help">
            <legend>TMDBに作品が見つからない場合</legend>
            <div className="settings-actions">
              <label><input type="radio" name="broadcast-tmdb" checked={!registerWithoutTmdb}
                onChange={() => { setRegisterWithoutTmdb(false); invalidate() }} />スキップ</label>
              <label><input type="radio" name="broadcast-tmdb" checked={registerWithoutTmdb}
                onChange={() => { setRegisterWithoutTmdb(true); invalidate() }} />入力した作品情報で登録</label>
            </div>
            <p id="broadcast-tmdb-help" className="settings-help">{registerMissingMovies ? '作品名がない行はスキップします。' : '「映画も新規登録する」を選ぶと設定できます。'}</p>
          </fieldset>
        </div>
        <div className="settings-actions">
          <button type="submit" className="theater-button theater-button-primary" disabled={pending != null || !input.trim()}>取り込み内容を確認</button>
        </div>
        {pending === 'file' && <p className="settings-notice" role="status">ファイルを読み込み中...</p>}
        {pending === 'preview' && <p className="settings-notice" role="status">映画と取り込み内容を確認中...</p>}
        {error && !preview && <p className="settings-error" role="alert">{error}</p>}
      </form>
      {preview && (
        <section className="theater-panel settings-stack" aria-labelledby="broadcast-preview-heading">
          <h2 id="broadcast-preview-heading">取り込み内容</h2>
          <p className="settings-help">登録済みの放送予定との重複はジョブの実行時に確認します。</p>
          <BroadcastImportCounts input={preview.outcome.rows.length} movies={preview.outcome.movies.length}
            registered={preview.outcome.rows.filter(row => row.status === 'Success').length}
            skipped={preview.outcome.rows.filter(row => row.status === 'Skipped').length}
            failed={preview.outcome.rows.filter(row => row.status === 'Failure').length} />
          <BroadcastImportTable rows={preview.outcome.rows} preview />
          <div className="settings-actions">
            <button type="button" className="theater-button theater-button-primary" disabled={pending != null}
              onClick={() => void submit()}>{pending === 'submit' ? '受付中...' : '登録を開始'}</button>
          </div>
          {error && <p className="settings-error" role="alert">{error}</p>}
        </section>
      )}
    </>
  )
}
