import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { ImportTaskStatus } from '../components/settings/ImportTaskStatus'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import type { ImportTask } from '../models/importTask'
import { ApiError } from '../services/httpClient'
import type { DuplicateMode, ImportContentType } from '../services/importTaskService'
import {
  createTaskFromCsv,
  createTaskFromIds,
  createTaskFromJson,
  fetchTasks,
} from '../services/importTaskService'
import { formatLocalDateTime, parseApiDateTime } from '../utils/apiDateTime'
import '../styles/movie-batch-register-page.css'

const MAX_IDS = 500
const MAX_FILE_BYTES = 10_485_760
const PAGE_SIZE = 10

// Import API が最新権限を確認できない場合の Retry-After に合わせる。
const TASKS_AUTHORIZATION_RETRY_DELAY_MS = 60_000

/** テキストをカンマ・改行で分割し、空要素を除去する */
const parseIds = (text: string): string[] =>
  text
    .split(/[,\n]/)
    .map(s => s.trim())
    .filter(s => s.length > 0)

/** ファイルが JSON 形式かどうかを判定する */
const isJsonFile = (file: File): boolean =>
  file.name.toLowerCase().endsWith('.json') || file.type === 'application/json'

const formatDate = (value: string | null) =>
  formatLocalDateTime(value, { dateStyle: 'short', timeStyle: 'short' })

/** 件数（null を含む場合は「—」を返す） */
const formatCount = (task: ImportTask): string => {
  if (task.broadcast) return `${task.broadcastMovieCount ?? 0}件`
  if (
    task.successCount === null ||
    task.failureCount === null ||
    task.skipCount === null
  )
    return '—'
  return String(task.successCount + task.failureCount + task.skipCount)
}

export function MovieBatchRegisterPage() {
  const [inputText, setInputText] = useState('')
  const [uploadFile, setUploadFile] = useState<File | null>(null)
  const [isDragActive, setIsDragActive] = useState(false)
  const [isSubmitting, setIsSubmitting] = useState(false)
  const [duplicateMode, setDuplicateMode] = useState<DuplicateMode>('Skip')
  const [contentType, setContentType] = useState<ImportContentType>('Movie')
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const [successMessage, setSuccessMessage] = useState<string | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)

  const [tasks, setTasks] = useState<ImportTask[]>([])
  const [tasksLoading, setTasksLoading] = useState(true)
  const [tasksWaitingForRetry, setTasksWaitingForRetry] = useState(false)
  const [tasksError, setTasksError] = useState<string | null>(null)
  const [currentPage, setCurrentPage] = useState(0)
  const [tasksFetchTrigger, setTasksFetchTrigger] = useState(0)

  const idCount = parseIds(inputText).length
  const isTextOverLimit = idCount > MAX_IDS
  const isFileOverSize = uploadFile !== null && uploadFile.size > MAX_FILE_BYTES
  const hasFile = uploadFile !== null
  const isJsonUpload = uploadFile !== null && isJsonFile(uploadFile)
  const isEmpty = !hasFile && inputText.trim() === ''
  const isDisabled = isSubmitting || isEmpty || (hasFile ? isFileOverSize : isTextOverLimit)

  const totalPages = Math.ceil(tasks.length / PAGE_SIZE)
  const pagedTasks = tasks.slice(currentPage * PAGE_SIZE, (currentPage + 1) * PAGE_SIZE)

  const refreshTasks = useCallback(() => {
    setTasksLoading(true)
    setTasksWaitingForRetry(false)
    setTasksError(null)
    setCurrentPage(0)
    setTasksFetchTrigger(t => t + 1)
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    let retryTimer: number | undefined

    const loadTasks = async (canRetry: boolean) => {
      try {
        const data = await fetchTasks(controller.signal)
        if (controller.signal.aborted) return
        const sorted = data.filter(task => !task.broadcast || (task.broadcastMovieCount ?? 0) > 0).sort(
          (a, b) => parseApiDateTime(b.createdAt).getTime() - parseApiDateTime(a.createdAt).getTime(),
        )
        setTasks(sorted)
      } catch (error) {
        if (controller.signal.aborted) return
        if (canRetry && error instanceof ApiError &&
          error.status === 503 && error.code === 'authorization_unavailable') {
          setTasksWaitingForRetry(true)
          retryTimer = window.setTimeout(() => {
            setTasksWaitingForRetry(false)
            void loadTasks(false)
          }, TASKS_AUTHORIZATION_RETRY_DELAY_MS)
          return
        }

        setTasksError(error instanceof ApiError
          ? `タスク一覧の取得に失敗しました: ${error.message}`
          : 'タスク一覧の取得に失敗しました。')
      }

      setTasksLoading(false)
    }

    void loadTasks(true)

    return () => {
      controller.abort()
      window.clearTimeout(retryTimer)
    }
  }, [tasksFetchTrigger])

  const handleFileSelect = (file: File) => {
    setUploadFile(file)
    setErrorMessage(null)
    setSuccessMessage(null)
  }

  const handleFileInputChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0]
    if (file) handleFileSelect(file)
  }

  const handleDragOver = (e: React.DragEvent) => {
    e.preventDefault()
    e.stopPropagation()
    if (!isSubmitting) setIsDragActive(true)
  }

  const handleDragLeave = (e: React.DragEvent) => {
    e.preventDefault()
    e.stopPropagation()
    setIsDragActive(false)
  }

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault()
    e.stopPropagation()
    setIsDragActive(false)
    const file = e.dataTransfer.files[0]
    if (file && !isSubmitting) handleFileSelect(file)
  }

  const clearFile = () => {
    setUploadFile(null)
    if (fileInputRef.current) fileInputRef.current.value = ''
  }

  const handleSubmit = async () => {
    setErrorMessage(null)
    setSuccessMessage(null)

    if (isDisabled) return

    setIsSubmitting(true)
    try {
      if (uploadFile) {
        if (isJsonFile(uploadFile)) {
          await createTaskFromJson(uploadFile, duplicateMode === 'FillMissing' ? 'Skip' : duplicateMode)
        } else {
          await createTaskFromCsv(uploadFile, duplicateMode, contentType)
        }
      } else {
        await createTaskFromIds(inputText, duplicateMode, contentType)
      }
      setSuccessMessage('バッチジョブを作成しました。')
      setInputText('')
      clearFile()
      refreshTasks()
    } catch (err) {
      if (err instanceof ApiError) {
        setErrorMessage(`エラー: ${err.message}`)
      } else {
        setErrorMessage('予期しないエラーが発生しました。再度お試しください。')
      }
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <SettingsLayout
      title="映画一括登録"
      description="TMDB IDやCSV・JSONファイルから作品情報を取り込みます。"
      breadcrumbs={[]}
      actions={<>
        <Link className="theater-button" to="/movies/new">映画を手動登録</Link>
        <Link className="theater-button" to="/owned/import">所有映画を一括登録</Link>
      </>}
    >
      <section className="theater-panel settings-stack" aria-labelledby="import-heading">
        <h2 id="import-heading">登録内容</h2>
        <form className="settings-stack" onSubmit={event => { event.preventDefault(); void handleSubmit() }}>
          <fieldset disabled={isSubmitting || isJsonUpload}>
            <legend>登録対象</legend>
            <div className="settings-actions">
              {(['Movie', 'Tv'] as const).map(type => (
                <label key={type}>
                  <input type="radio" name="contentType" checked={contentType === type} onChange={() => setContentType(type)} />
                  {type === 'Movie' ? '映画' : 'ドラマ'}
                </label>
              ))}
            </div>
            <p className="settings-help">
              {isJsonUpload
                ? 'JSONはファイル内の作品情報をそのまま登録します。'
                : 'ID入力・CSVの全作品を選択した種類で登録します。CSVのType列よりこの選択を優先します。'}
            </p>
          </fieldset>

          <div className="settings-columns">
            <div className="settings-stack">
              <label className="settings-field">
                TMDB ID
                <textarea rows={5} placeholder="例：550, 157336, 120" value={inputText}
                  onChange={event => setInputText(event.target.value)} disabled={isSubmitting || hasFile} />
              </label>
              <p className="settings-help">カンマまたは改行で区切って、500件まで入力できます。</p>
              {!hasFile && isTextOverLimit ? <p className="settings-error" role="alert">現在{idCount}件です。500件以内で入力してください。</p> : null}
            </div>

            <div className={`settings-stack mbr-upload${isDragActive ? ' mbr-upload--active' : ''}`}
              onDragOver={handleDragOver} onDragLeave={handleDragLeave} onDrop={handleDrop}>
              <label className="settings-field">
                CSV / JSON ファイル
                <input ref={fileInputRef} type="file" accept=".csv,.json" onChange={handleFileInputChange} disabled={isSubmitting} />
              </label>
              {uploadFile ? (
                <div className="settings-actions">
                  <p className="settings-help">選択済み：{uploadFile.name}</p>
                  <button type="button" className="theater-button" onClick={clearFile} disabled={isSubmitting}>選択を解除</button>
                </div>
              ) : <p className="settings-help">ファイルをドラッグ＆ドロップして選択することもできます。</p>}
              {isFileOverSize ? <p className="settings-error" role="alert">ファイルは10MB以下にしてください。</p> : null}
            </div>
          </div>

          <fieldset disabled={isSubmitting}>
            <legend>同一データが見つかった場合</legend>
            <div className="settings-actions">
              <label>
                <input type="radio" name="duplicateMode" checked={duplicateMode === 'Skip'} onChange={() => setDuplicateMode('Skip')} />
                スキップ
              </label>
              <label>
                <input type="radio" name="duplicateMode" checked={duplicateMode === 'Update'} onChange={() => setDuplicateMode('Update')} />
                更新
              </label>
              {!isJsonUpload ? (
                <label>
                  <input type="radio" name="duplicateMode" checked={duplicateMode === 'FillMissing'} onChange={() => setDuplicateMode('FillMissing')} />
                  不足項目を補完
                </label>
              ) : null}
            </div>
            <p className="settings-help">
              {duplicateMode === 'Update'
                ? '登録済みの作品は、空でない新しい値で更新します。'
                : duplicateMode === 'FillMissing' && !isJsonUpload
                  ? 'TMDB ID が一致する登録済みの作品に、不足している情報を追加します。'
                  : '登録済みの作品はスキップします。'}
            </p>
          </fieldset>

          {errorMessage ? <p className="settings-notice settings-error" role="alert">{errorMessage}</p> : null}
          {successMessage ? <p className="settings-notice settings-success" role="status">{successMessage}</p> : null}
          <div className="settings-actions">
            <button type="submit" className="theater-button theater-button-primary" disabled={isDisabled}>
              {isSubmitting ? '登録処理を開始中...' : '登録を開始'}
            </button>
          </div>
        </form>
      </section>

      <section className="theater-panel settings-stack" aria-labelledby="import-history-heading">
        <div className="settings-panel-heading">
          <h2 id="import-history-heading">登録履歴</h2>
          <button type="button" className="theater-button" onClick={refreshTasks} disabled={tasksLoading && !tasksWaitingForRetry}>更新</button>
        </div>
        {tasksLoading ? (
          <p className="settings-notice" role="status">
            {tasksWaitingForRetry ? '利用権限を確認できなかったため、1 分後に登録履歴を再取得します。' : '登録履歴を読み込み中...'}
          </p>
        ) : null}
        {tasksError ? <p className="settings-notice settings-error" role="alert">{tasksError}</p> : null}
        {!tasksLoading && !tasksError && tasks.length === 0 ? <p className="settings-notice">ジョブがありません</p> : null}
        {!tasksLoading && !tasksError && tasks.length > 0 ? (
          <>
            <div className="settings-table-scroll" role="region" aria-label="登録ジョブの履歴" tabIndex={0}>
              <table className="settings-table mbr-history-table">
                <thead>
                  <tr>
                    <th scope="col">ジョブID</th>
                    <th scope="col">登録日時</th>
                    <th scope="col">処理完了日時</th>
                    <th scope="col">登録元</th>
                    <th scope="col">件数</th>
                    <th scope="col">ステータス</th>
                    <th scope="col">詳細</th>
                  </tr>
                </thead>
                <tbody>
                  {pagedTasks.map(task => (
                    <tr key={task.taskId}>
                      <td>{task.taskId.slice(0, 8).toUpperCase()}</td>
                      <td>{formatDate(task.createdAt)}</td>
                      <td>{formatDate(task.completedAt)}</td>
                      <td>{task.broadcast ? (
                        <Link className="theater-section-link" to={`/settings/movie-broadcasts/${task.taskId}`}>
                          放送予定の一括登録<br />
                          <span className="settings-help">{task.broadcast.source}</span>
                        </Link>
                      ) : '映画一括登録'}</td>
                      <td>{formatCount(task)}</td>
                      <td><ImportTaskStatus status={task.status} /></td>
                      <td><Link className="theater-section-link" to={`/settings/movie-registration/${task.taskId}`}>結果を見る</Link></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="settings-pagination">
              <p className="settings-help">
                {tasks.length}件中 {currentPage * PAGE_SIZE + 1}〜{Math.min((currentPage + 1) * PAGE_SIZE, tasks.length)}件を表示
              </p>
              {totalPages > 1 ? (
                <nav className="settings-actions" aria-label="登録履歴のページ">
                  <button type="button" className="theater-button" onClick={() => setCurrentPage(page => page - 1)} disabled={currentPage === 0}>前へ</button>
                  <button type="button" className="theater-button" onClick={() => setCurrentPage(page => page + 1)} disabled={currentPage >= totalPages - 1}>次へ</button>
                </nav>
              ) : null}
            </div>
          </>
        ) : null}
      </section>
    </SettingsLayout>
  )
}
