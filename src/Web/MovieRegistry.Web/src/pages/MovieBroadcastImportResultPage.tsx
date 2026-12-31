import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { BroadcastImportCounts, BroadcastImportTable } from '../components/settings/BroadcastImportTable'
import { ImportTaskProgress } from '../components/settings/ImportTaskProgress'
import { ImportTaskStatus } from '../components/settings/ImportTaskStatus'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import type { ImportTaskDetail } from '../models/importTask'
import { broadcastImportDate } from '../utils/broadcast'
import { ApiError } from '../services/httpClient'
import { fetchTaskDetail } from '../services/importTaskService'
import { normalizeImportTaskStatus } from '../utils/importTaskStatusMeta'
import '../styles/broadcast-management-page.css'

const historyPath = '/settings/movie-broadcasts?view=history'

export function MovieBroadcastImportResultPage() {
  const { taskId = '' } = useParams()
  return <BroadcastJob key={taskId} taskId={taskId} />
}

function BroadcastJob({ taskId }: { taskId: string }) {
  const [task, setTask] = useState<ImportTaskDetail>()
  const [version, setVersion] = useState(0)
  const [busy, setBusy] = useState(true)
  const [error, setError] = useState<string>()
  useEffect(() => {
    const controller = new AbortController()
    fetchTaskDetail(taskId, controller.signal).then(result => {
      if (controller.signal.aborted) return
      if (result.broadcast) setTask(result)
      else setError('指定された放送予定ジョブが見つかりません。')
    }).catch((issue: unknown) => {
      if (controller.signal.aborted) return
      setError(issue instanceof ApiError && issue.status === 404 ? '指定された放送予定ジョブが見つかりません。'
        : '放送予定の登録結果を取得できませんでした。')
    }).finally(() => {
      if (!controller.signal.aborted) setBusy(false)
    })
    return () => controller.abort()
  }, [taskId, version])

  function refresh() {
    setError(undefined); setBusy(true); setVersion(value => value + 1)
  }

  const receipt = task?.broadcast
  const status = normalizeImportTaskStatus(task?.status)
  return (
    <SettingsLayout title="放送予定の一括登録結果" description={receipt?.source} narrow
      breadcrumbs={[{ label: 'BS・CS放送管理', to: historyPath }]}
      actions={<Link className="theater-button" to={historyPath}>一括登録履歴へ</Link>}>
      {busy && <p className="settings-notice" role="status">登録結果を読み込み中...</p>}
      {error && <div className="theater-panel settings-stack">
        <p className="settings-error" role="alert">{error}</p>
        {!task && <div className="settings-actions"><button className="theater-button" onClick={refresh}>再試行</button></div>}
      </div>}
      {task && receipt && (
        <section className="theater-panel settings-stack" aria-labelledby="broadcast-job-heading">
          <div className="settings-panel-heading"><h2 id="broadcast-job-heading">実行概要</h2>
            <button type="button" className="theater-button" disabled={busy} onClick={refresh}>更新</button>
          </div>
          <dl className="import-result-metadata">
            <div><dt>ステータス</dt><dd><ImportTaskStatus status={task.status} /></dd></div>
            <div><dt>受付日時（JST）</dt><dd>{broadcastImportDate(task.createdAt)}</dd></div>
            <div><dt>完了日時（JST）</dt><dd>{broadcastImportDate(task.completedAt)}</dd></div>
            <div><dt>MovieRegistry未登録</dt><dd>{receipt.registerMissingMovies ? '映画も新規登録' : 'スキップ'}</dd></div>
            <div><dt>TMDBで見つからない場合</dt><dd>{receipt.registerMissingMovies ? receipt.registerWithoutTmdb ? '入力した作品情報で登録' : 'スキップ' : '—'}</dd></div>
          </dl>
          <ImportTaskProgress task={task} refresh={refresh} />
          {status === 'Error' && <p className="settings-error">登録ジョブを完了できませんでした。</p>}
          {status === 'Completed' && <BroadcastImportCounts input={receipt.inputCount} movies={task.broadcastMovieCount ?? 0}
            registered={task.successCount ?? 0} skipped={task.skipCount ?? 0} failed={task.failureCount ?? 0} />}
          {Boolean(task.broadcastMovieCount) && (
            <div className="settings-actions">
              <Link className="theater-button" to={`/settings/movie-registration/${task.taskId}`}>映画一括登録のジョブを見る</Link>
            </div>
          )}
        </section>
      )}
      {task?.broadcastRows && (
        <section className="theater-panel settings-stack" aria-labelledby="broadcast-job-rows">
          <h2 id="broadcast-job-rows">放送予定ごとの結果</h2>
          <BroadcastImportTable rows={task.broadcastRows} />
        </section>
      )}
    </SettingsLayout>
  )
}
