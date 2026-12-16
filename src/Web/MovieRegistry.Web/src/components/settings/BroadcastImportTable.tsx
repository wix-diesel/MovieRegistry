import { useState } from 'react'
import type { BroadcastImportRow } from '../../models/movieBroadcast'
import { broadcastImportDate } from '../../utils/broadcast'

const PAGE_SIZE = 10
const resultLabel = { Success: '登録', Skipped: 'スキップ', Failure: '失敗' }

export function BroadcastImportCounts({ input, registered, skipped, failed, movies }: {
  input: number; registered: number; skipped: number; failed: number; movies: number
}) {
  return (
    <dl className="broadcast-import-counts">
      <div><dt>入力</dt><dd>{input}件</dd></div>
      <div><dt>放送予定を登録</dt><dd>{registered}件</dd></div>
      <div><dt>放送予定をスキップ</dt><dd>{skipped}件</dd></div>
      <div><dt>失敗</dt><dd>{failed}件</dd></div>
      <div><dt>映画を新規登録</dt><dd>{movies}件</dd></div>
    </dl>
  )
}

export function BroadcastImportTable({ rows, preview = false }: { rows: BroadcastImportRow[]; preview?: boolean }) {
  const [filter, setFilter] = useState<BroadcastImportRow['status'] | 'all'>('all')
  const [page, setPage] = useState(0)
  const visible = filter === 'all' ? rows : rows.filter(row => row.status === filter)
  const current = Math.min(page, Math.max(0, Math.ceil(visible.length / PAGE_SIZE) - 1))
  const start = current * PAGE_SIZE
  return (
    <>
      {!preview && (
        <fieldset>
          <legend>表示対象</legend>
          <div className="settings-actions">
            {(['all', 'Success', 'Skipped', 'Failure'] as const).map(value => (
              <button key={value} type="button" className="theater-button" aria-pressed={value === filter}
                onClick={() => { setFilter(value); setPage(0) }}>{value === 'all' ? 'すべて' : resultLabel[value]}</button>
            ))}
          </div>
        </fieldset>
      )}
      {visible.length ? (
        <div className="settings-table-scroll" role="region" aria-label={preview ? '取り込み内容の表' : '放送予定ごとの結果の表'} tabIndex={0}>
          <table className="settings-table broadcast-import-table">
            <thead><tr><th scope="col">行</th><th scope="col">映画・指定ID</th><th scope="col">放送局</th>
              <th scope="col">放送日時（JST）</th><th scope="col">{preview ? '登録予定' : '結果'}</th></tr></thead>
            <tbody>{visible.slice(start, start + PAGE_SIZE).map(row => {
              const input = row.input
              const id = input.movieId != null ? `MovieRegistry ${input.movieId}` : input.tmdbId != null ? `TMDB ${input.tmdbId}` : '作品名で指定'
              const label = resultLabel[row.status] + (preview && row.status !== 'Failure' ? '予定' : '')
              return (
                <tr key={row.lineNumber}>
                  <td>{row.lineNumber}</td>
                  <td>{row.title || id}{row.title && <small className="settings-help">{id}</small>}</td>
                  <td>{input.band} / {input.channelName}</td>
                  <td className="broadcast-import-time">
                    <time dateTime={input.startsAt}>{broadcastImportDate(input.startsAt)}</time>
                    <small className="settings-help">〜 <time dateTime={input.endsAt}>{broadcastImportDate(input.endsAt)}</time></small>
                  </td>
                  <td><span className={`settings-chip ${row.status === 'Success' ? 'settings-success' : row.status === 'Failure' ? 'settings-error' : ''}`}>{label}</span>
                    {row.reason && <small className="settings-help">{row.reason}</small>}
                    {row.movieSource && <small className="settings-help">映画も{preview ? '新規登録' : '新規登録済み'}（{row.movieSource === 'JSON' ? '入力した作品情報' : row.movieSource}）</small>}
                  </td>
                </tr>
              )
            })}</tbody>
          </table>
        </div>
      ) : <p className="settings-notice">該当する放送予定はありません。</p>}
      {visible.length > PAGE_SIZE && (
        <nav className="settings-pagination" aria-label="放送予定のページ">
          <p className="settings-help" role="status">{visible.length}件中 {start + 1}〜{Math.min(start + PAGE_SIZE, visible.length)}件</p>
          <div className="settings-actions">
            <button type="button" className="theater-button" disabled={current === 0} onClick={() => setPage(current - 1)}>前へ</button>
            <button type="button" className="theater-button" disabled={start + PAGE_SIZE >= visible.length} onClick={() => setPage(current + 1)}>次へ</button>
          </div>
        </nav>
      )}
    </>
  )
}
