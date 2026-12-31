import type { BroadcastImportPreview, BroadcastImportRequest } from '../models/movieBroadcast'
import type { CreateImportTaskResponse, ImportTask, ImportTaskDetail } from '../models/importTask'
import { httpClient } from './httpClient'
import { buildApiUrl, registerApiBase } from './apiUrls'

const taskIdPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

const registerUrl = (path: string): string =>
  new URL(buildApiUrl(registerApiBase, path), window.location.origin).href

/** 全インポートタスクを取得する（GET /api/v1/tasks） */
export const fetchTasks = (signal?: AbortSignal): Promise<ImportTask[]> =>
  httpClient.get<ImportTask[]>(registerUrl('/tasks'), true, signal)

/** タスク詳細を取得する（GET /api/v1/tasks/{taskId}）。非GUID形式の場合は例外をスローする */
export const fetchTaskDetail = (taskId: string, signal?: AbortSignal): Promise<ImportTaskDetail> => {
  if (!taskIdPattern.test(taskId)) {
    return Promise.reject(new Error('無効なタスクIDフォーマットです。'))
  }
  const url = registerUrl(`/tasks/${taskId}`)
  return signal ? httpClient.get<ImportTaskDetail>(url, true, signal) : httpClient.get<ImportTaskDetail>(url)
}

/** 中断したタスクの実行を再要求する。 */
export const retryImportTask = (taskId: string): Promise<CreateImportTaskResponse> =>
  taskIdPattern.test(taskId)
    ? httpClient.post<CreateImportTaskResponse>(registerUrl(`/tasks/${taskId}/retry`), {})
    : Promise.reject(new Error('無効なタスクIDフォーマットです。'))

/** 同一映画が既に登録されている場合の処理モード */
export type DuplicateMode = 'Skip' | 'Update' | 'FillMissing'

/** TMDbから一括登録する作品種別 */
export type ImportContentType = 'Movie' | 'Tv'

/** テキスト入力でインポートタスクを作成する（POST /api/v1/movies/import/text） */
export const createTaskFromIds = (
  text: string,
  duplicateMode: DuplicateMode = 'Skip',
  contentType: ImportContentType = 'Movie',
): Promise<CreateImportTaskResponse> =>
  httpClient.post<CreateImportTaskResponse>(
    registerUrl(`/movies/import/text?provider=Tmdb&duplicateMode=${duplicateMode}&contentType=${contentType}`),
    { text },
  )

/** CSVファイルでインポートタスクを作成する（POST /api/v1/movies/import/csv/file） */
export const createTaskFromCsv = (
  file: File,
  duplicateMode: DuplicateMode = 'Skip',
  contentType: ImportContentType = 'Movie',
): Promise<CreateImportTaskResponse> => {
  const formData = new FormData()
  formData.append('file', file)
  return httpClient.postForm<CreateImportTaskResponse>(
    registerUrl(`/movies/import/csv/file?provider=Tmdb&duplicateMode=${duplicateMode}&contentType=${contentType}`),
    formData,
  )
}

/** JSONファイルでインポートタスクを作成する（POST /api/v1/movies/import/json/file） */
export const createTaskFromJson = (
  file: File,
  duplicateMode: DuplicateMode = 'Skip',
): Promise<CreateImportTaskResponse> => {
  const formData = new FormData()
  formData.append('file', file)
  return httpClient.postForm<CreateImportTaskResponse>(
    registerUrl(`/movies/import/json/file?duplicateMode=${duplicateMode}`),
    formData,
  )
}

function broadcastForm(request: BroadcastImportRequest) {
  const form = new FormData()
  form.append('file', request.file)
  form.append('registerMissingMovies', String(request.registerMissingMovies))
  form.append('registerWithoutTmdb', String(request.registerWithoutTmdb))
  return form
}

/** 放送予定の照合結果を取得する。 */
export const previewBroadcastImport = (request: BroadcastImportRequest) =>
  httpClient.postForm<BroadcastImportPreview>(registerUrl('/broadcast-imports/preview'), broadcastForm(request))

/** 放送予定の登録ジョブを受付する。 */
export const createBroadcastImport = (request: BroadcastImportRequest) =>
  httpClient.postForm<CreateImportTaskResponse>(registerUrl('/broadcast-imports'), broadcastForm(request))
