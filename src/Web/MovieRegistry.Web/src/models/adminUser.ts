/** アプリロール（User / Writer / Admin） */
export type AdminUserRole = 'User' | 'Writer' | 'Admin'

/** DB の利用状態 */
export type AdminUserStatus = 'Active' | 'Pending' | 'Invited' | 'PendingApproval' | 'PendingActivation' | 'Suspended' | 'Deleted'

/** Firebase への同期状態 */
export interface AdminClaimsSyncState {
  desiredVersion: number | null
  syncedVersion: number | null
  status: 'NotConfigured' | 'Pending' | 'Synced' | 'Error' | 'Unknown'
  pendingActions: number
  lastError: string | null
}

/** 管理者向けユーザー一覧の 1 行 */
export interface AdminUserListItem {
  userId: string
  email: string
  userName: string
  thumbnailUrl: string | null
  role: AdminUserRole
  status: AdminUserStatus
  createdAt: string
  lastLoginAt: string | null
  canInvite?: boolean
  eTag?: string
  claimsSync?: AdminClaimsSyncState
}

/** サマリ集計（総数 / アクティブ / 登録待ち） */
export interface AdminUserSummary {
  totalCount: number
  activeCount: number
  pendingCount: number
}

/** ユーザー一覧レスポンス（サマリ + 一覧 + ページング） */
export interface AdminUserListResponse {
  summary: AdminUserSummary
  items: AdminUserListItem[]
  page: number
  pageSize: number
  totalItems: number
}

/** ロール変更要求（ロールのみ） */
export interface AdminUserRoleUpdateRequest {
  role: AdminUserRole
}
