import { ApiError } from '../../services/httpClient'
import type { AdminClaimsSyncState } from '../../models/adminUser'

export const syncLabels: Record<AdminClaimsSyncState['status'], string> = {
  NotConfigured: '同期未設定',
  Pending: '同期待ち',
  Synced: '同期済み',
  Error: '同期エラー',
  Unknown: '同期結果不明',
}

export const syncLabel = (sync: AdminClaimsSyncState) => syncLabels[sync.status] ?? syncLabels.Unknown

const protectedActionMessages: ReadonlyMap<string, string> = new Map([
  ['self_demotion', '自分自身を降格することはできません。'],
  ['self_suspension', '自分自身の利用を停止することはできません。'],
  ['self_deletion', '自分自身を削除することはできません。'],
  ['last_active_admin', '最後の有効な管理者の降格・停止・削除はできません。'],
  ['role_change_unavailable', 'ロール変更には、有効な Firebase の紐付けと利用状態 Active が必要です。'],
  ['resume_binding_required', '利用再開には有効な Firebase の紐付けが必要です。'],
  ['suspension_sync_pending', '利用を再開する前に、Firebase への停止状態の同期を完了させてください。'],
  ['claims_sync_not_configured', '再同期に必要な同期設定または Firebase の紐付けを確認できません。'],
])

export const adminUserAccessError = (error: unknown): boolean =>
  error instanceof ApiError &&
  (error.status === 401 || error.status === 503 ||
    (error.status === 403 && !['self_demotion', 'self_suspension', 'self_deletion'].includes(error.code ?? '')))

export const adminUserErrorMessage = (error: unknown, write = false): string => {
  if (error instanceof ApiError) {
    const { status, code } = error
    if (status === 401) return 'セッションを確認できません。再ログインしてください。'
    if (status === 503) {
      return write && code !== 'authorization_unavailable'
        ? '操作結果を確認できません。ユーザー一覧と同期状態を再取得してから確認してください。'
        : '最新の管理者権限を確認できません。時間をおいてユーザー一覧を再取得してください。'
    }
    if ([403, 409].includes(status) && code) {
      const message = protectedActionMessages.get(code)
      if (message) return message
    }
    if (status === 403) return '最新の管理者権限が必要です。権限を確認してください。'
    if (status === 412) return '他の操作でユーザー情報が更新されました。最新の一覧を確認し、操作をやり直してください。'
    if (status === 404 || status === 409) return 'ユーザーの状態を確認し、最新の一覧から操作をやり直してください。'
    if (status < 500) return '操作を受け付けられませんでした。最新の一覧を確認してください。'
  }
  return write ? '操作結果を確認できません。最新の一覧と同期状態を確認してください。'
    : 'ユーザー管理情報を取得できませんでした。'
}
