import { useState } from 'react'
import type { ImportTask } from '../../models/importTask'
import { ApiError } from '../../services/httpClient'
import { retryImportTask } from '../../services/importTaskService'

const stateLabels = {
  Waiting: '実行待ち',
  Interrupted: '処理が中断されました。',
  LaunchFailed: 'ジョブの起動に失敗しました。',
  LaunchUnconfirmed: 'ジョブが起動したか確認できませんでした。',
}

export function ImportTaskProgress({ task, refresh }: { task: ImportTask; refresh: () => void }) {
  const [retrying, setRetrying] = useState(false)
  const [error, setError] = useState<string>()
  const processed = task.processedCount ?? 0
  const total = task.totalCount

  async function retry() {
    setRetrying(true)
    setError(undefined)
    try {
      await retryImportTask(task.taskId)
      refresh()
    } catch (issue) {
      setError(issue instanceof ApiError && issue.status === 409
        ? '現在は再実行できません。最新の状態を確認してください。'
        : 'ジョブの起動を確認できませんでした。少し待ってから最新の状態を確認してください。')
    } finally {
      setRetrying(false)
    }
  }

  return (
    <>
      {task.executionState && <p className="settings-help" role="status">{stateLabels[task.executionState]}</p>}
      {total != null && (
        <div>
          <span>{processed} / {total} 件{total > 0 ? `（${Math.floor(processed * 100 / total)}%）` : ''}</span>
          {total > 0 && <progress value={processed} max={total} aria-label="インポート進捗" />}
        </div>
      )}
      {task.canRetry && <div className="settings-actions">
        <button type="button" className="theater-button" disabled={retrying} onClick={() => void retry()}>再実行</button>
      </div>}
      {error && <p className="settings-error" role="alert">{error}</p>}
    </>
  )
}
