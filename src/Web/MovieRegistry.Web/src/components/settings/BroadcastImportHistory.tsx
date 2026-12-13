import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import type { ImportTask } from '../../models/importTask'
import { fetchTasks } from '../../services/importTaskService'
import { parseApiDateTime } from '../../utils/apiDateTime'
import { normalizeImportTaskStatus } from '../../utils/importTaskStatusMeta'
import { broadcastImportDate } from '../../utils/broadcast'
import { ImportTaskStatus } from './ImportTaskStatus'

const PAGE_SIZE = 10

export function BroadcastImportHistory() {
  const [tasks, setTasks] = useState<ImportTask[]>([])
  const [version, setVersion] = useState(0)
  const [page, setPage] = useState(0)
  const [busy, setBusy] = useState(true)
  const [error, setError] = useState<string>()
  useEffect(() => {
    const controller = new AbortController()
    fetchTasks(controller.signal).then(data => {
      if (controller.signal.aborted) return
      setTasks(data.filter(task => task.broadcast).sort((a, b) =>
        parseApiDateTime(b.createdAt).getTime() - parseApiDateTime(a.createdAt).getTime()))
    }).catch((issue: unknown) => {
      if (!controller.signal.aborted) setError(issue instanceof Error ? issue.message : '登録履歴を取得できませんでした。')
    }).finally(() => {
      if (!controller.signal.aborted) setBusy(false)
    })
    return () => controller.abort()
  }, [version])
  const current = Math.min(page, Math.max(0, Math.ceil(tasks.length / PAGE_SIZE) - 1))
  const start = current * PAGE_SIZE

  return (
    <section className="theater-panel settings-stack" aria-labelledby="broadcast-history-heading">
      <div className="settings-panel-heading">
        <h2 id="broadcast-history-heading">JSON登録履歴</h2>
        <button className="theater-button" type="button" disabled={busy} onClick={() => {
          setError(undefined); setBusy(true); setVersion(value => value + 1)
        }}>更新</button>
      </div>
      <p className="settings-help">JSONごとに処理状況と放送予定の結果を確認できます。</p>
      {busy && <p className="settings-notice" role="status">登録履歴を読み込み中...</p>}
      {error && <p className="settings-error" role="alert">{error}</p>}
      {!busy && !error && tasks.length === 0 && <p className="settings-notice">JSON登録ジョブがありません。</p>}
      {tasks.length > 0 && (
        <div className="settings-table-scroll" role="region" aria-label="JSON登録履歴の表" tabIndex={0}>
          <table className="settings-table">
            <thead><tr><th scope="col">受付日時（JST）</th><th scope="col">入力元</th><th scope="col">ステータス</th>
              <th scope="col">放送予定</th><th scope="col">新規映画</th><th scope="col">詳細</th></tr></thead>
            <tbody>{tasks.slice(start, start + PAGE_SIZE).map(task => {
              const done = normalizeImportTaskStatus(task.status) === 'Completed'
              return (
                <tr key={task.taskId}>
                  <td>{broadcastImportDate(task.createdAt)}</td><td>{task.broadcast?.source}</td>
                  <td><ImportTaskStatus status={task.status} /></td>
                  <td>{done ? `${task.successCount}件登録 / ${task.skipCount}件スキップ / ${task.failureCount}件失敗` : `${task.broadcast?.inputCount}件受付`}</td>
                  <td>{task.broadcastMovieCount != null ? `${task.broadcastMovieCount}件` : '—'}</td>
                  <td><Link className="theater-section-link" to={`/settings/movie-broadcasts/${task.taskId}`}>{done ? '結果を見る' : '状況を見る'}</Link></td>
                </tr>
              )
            })}</tbody>
          </table>
        </div>
      )}
      {tasks.length > PAGE_SIZE && (
        <nav className="settings-pagination" aria-label="JSON登録履歴のページ">
          <p className="settings-help">{tasks.length}件中 {start + 1}〜{Math.min(start + PAGE_SIZE, tasks.length)}件</p>
          <div className="settings-actions">
            <button type="button" className="theater-button" disabled={current === 0} onClick={() => setPage(current - 1)}>前へ</button>
            <button type="button" className="theater-button" disabled={start + PAGE_SIZE >= tasks.length} onClick={() => setPage(current + 1)}>次へ</button>
          </div>
        </nav>
      )}
    </section>
  )
}
