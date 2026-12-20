import { userManagerClient, userManagerOrigin } from './userManagerClient'
import type {
  AdminClaimsSyncState,
  AdminUserListItem,
  AdminUserListResponse,
  AdminUserRoleUpdateRequest,
} from '../models/adminUser'

const BASE_PATH = '/admin/users'

/** バックエンドが返す相対 ThumbnailUrl を完全 URL に変換する */
const normalizeThumbnailUrl = (path: string | null): string | null => {
  if (!path) return null
  if (path.startsWith('http')) return path
  return `${userManagerOrigin}${path}`
}

/** 一覧行のサムネイル URL を正規化する */
const normalizeItem = (item: AdminUserListItem): AdminUserListItem => ({
  ...item,
  thumbnailUrl: normalizeThumbnailUrl(item.thumbnailUrl),
})

/** GET /api/v1/admin/users — 一覧とサマリを取得する。 */
export const getUsers = async (page: number, pageSize: number): Promise<AdminUserListResponse> => {
  const data = await userManagerClient.get<AdminUserListResponse>(`${BASE_PATH}?page=${page}&pageSize=${pageSize}`)
  return { ...data, items: data.items.map(normalizeItem) }
}

type AdminUserChange =
  | { kind: 'role'; role: AdminUserRoleUpdateRequest['role'] }
  | { kind: 'status'; status: 'Suspended' | 'Active' }
  | { kind: 'invitation-permission'; canInvite: boolean }
  | { kind: 'delete' }

/** 一覧で確認した版を指定して、Firebase 管理経路で DB のロール・利用状態を更新する。 */
export const changeFirebaseUser = (userId: string, eTag: string, change: AdminUserChange) => {
  const path = `${BASE_PATH}/${encodeURIComponent(userId)}`
  const headers = { 'If-Match': eTag, 'Idempotency-Key': crypto.randomUUID() }
  if (change.kind === 'delete') {
    return userManagerClient.requestWithStatus<AdminUserListItem | null>(path, { method: 'DELETE', headers })
  }

  const body = change.kind === 'invitation-permission'
    ? { canInvite: change.canInvite }
    : change.kind === 'role' ? { role: change.role } : { status: change.status }
  return userManagerClient.requestWithStatus<AdminUserListItem | null>(`${path}/${change.kind}`, {
    method: 'PUT',
    headers: { ...headers, 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })
}

const syncPath = (userId: string) => `${BASE_PATH}/${encodeURIComponent(userId)}/claims-sync`

/** 最新の同期状態を取得する。 */
export const getClaimsSync = (userId: string, signal?: AbortSignal) =>
  userManagerClient.get<AdminClaimsSyncState>(syncPath(userId), signal)

/** 現在の DB 値に対する再同期を新規に要求する。 */
export const resyncClaims = (userId: string) =>
  userManagerClient.requestWithStatus<AdminClaimsSyncState>(syncPath(userId), {
    method: 'POST',
    headers: { 'Idempotency-Key': crypto.randomUUID() },
  })
