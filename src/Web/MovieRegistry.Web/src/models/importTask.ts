import type { BroadcastImportReceipt, BroadcastImportRow } from './movieBroadcast'

/** インポートタスクのステータス */
export type ImportTaskStatus =
  | 'Ready'
  | 'InProgress'
  | 'Completed'
  | 'Error'
  | 'Unknown'
  | 'Canceled'

export type ImportTaskStatusValue = ImportTaskStatus | number | string | null | undefined

/** MovieRegistry.Import.API のインポートタスク */
export interface ImportTask {
  taskId: string
  status: ImportTaskStatusValue
  successCount: number | null
  failureCount: number | null
  skipCount: number | null
  createdAt: string
  updatedAt: string
  startedAt: string | null
  completedAt: string | null
  requestedByUserId: string | null
  totalCount?: number | null
  processedCount?: number
  executionState?: 'Waiting' | 'Interrupted' | 'LaunchFailed' | 'LaunchUnconfirmed' | null
  canRetry?: boolean
  broadcast?: BroadcastImportReceipt | null
  broadcastMovieCount?: number | null
}

/** POST /api/v1/movies/import/csv/file・/import/json/file・/import/text のレスポンス */
export interface CreateImportTaskResponse {
  taskId: string
}

/** 個別映画の登録結果ステータス（RegisterStatus enum） */
export type RegisterStatus = 'Success' | 'Failed' | 'Skipped'

/** RegisterStatus の正規化後の値 */
export type RegisterStatusValue = RegisterStatus | number | string | null | undefined

/** 個別映画の登録結果（ImportItemResultDto に対応） */
export interface ImportItemResult {
  /** CSV行番号（CSV登録の場合のみ設定、JSON登録の場合はnull） */
  lineNumber: number | null
  /** 映画タイトル（JSON登録の場合のみ設定、CSV登録の場合はnull） */
  title: string | null
  /** 外部プロバイダー（ExternalProvider enum、文字列または数値） */
  provider: string | number
  /** 外部プロバイダーのID */
  providerId: string | null
  /** 登録処理の結果ステータス（RegisterStatus enum） */
  status: RegisterStatusValue
  /** 失敗時のエラーメッセージ（成功・スキップ時はnull） */
  errorMessage: string | null
  /** 登録成功またはスキップ時の映画ID（失敗時はnull） */
  movieId: number | null
  source?: string | null
}

/** GET /api/v1/tasks/{taskId} のレスポンス（詳細ページ用、Results含む） */
export interface ImportTaskDetail extends ImportTask {
  /** 各映画の登録結果一覧（Completed時のみ設定、それ以外はnullまたは空） */
  results: ImportItemResult[] | null
  broadcastRows?: BroadcastImportRow[] | null
}
