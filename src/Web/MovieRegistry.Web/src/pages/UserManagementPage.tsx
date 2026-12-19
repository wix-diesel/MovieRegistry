import { useCallback, useEffect, useState } from 'react'
import { userInvitationsEnabled } from '../config/userInvitations'
import { useAuth } from '../auth/AuthProvider'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { handleImageError } from '../constants/image'
import { AdminInvitationPanel } from '../components/usermanagement/AdminInvitationPanel'
import { adminUserAccessError, adminUserErrorMessage, syncLabel } from '../components/usermanagement/adminUserFeedback'
import { UserClaimsSyncDialog } from '../components/usermanagement/UserClaimsSyncDialog'
import { UserLifecycleConfirmDialog } from '../components/usermanagement/UserLifecycleConfirmDialog'
import type { UserLifecycleAction } from '../components/usermanagement/UserLifecycleConfirmDialog'
import { UserEditDialog } from '../components/usermanagement/UserEditDialog'
import {
  changeFirebaseUser,
  getUsers,
} from '../services/adminUserService'
import type {
  AdminUserListItem,
  AdminUserListResponse,
  AdminUserRole,
  AdminUserStatus,
} from '../models/adminUser'
import { formatLocalDateTime } from '../utils/apiDateTime'
import '../styles/user-management-page.css'

const PAGE_SIZE = 20

interface Feedback {
  type: 'success' | 'pending' | 'error'
  message: string
}

const formatDate = (value: string | null) =>
  formatLocalDateTime(value, { year: 'numeric', month: 'short', day: 'numeric' })

const shortId = (userId: string): string => `#${userId.slice(0, 8).toUpperCase()}`

const statusLabels: Record<AdminUserStatus, string> = {
  Active: '利用中',
  Pending: '登録待ち',
  Invited: '招待済み',
  PendingApproval: '承認待ち',
  PendingActivation: '権限の反映待ち',
  Suspended: '利用停止中',
  Deleted: '削除済み',
}

export default function UserManagementPage() {
  const { appUserId, role } = useAuth()

  const [data, setData] = useState<AdminUserListResponse | null>(null)
  const [page, setPage] = useState(1)
  const [refreshKey, setRefreshKey] = useState(0)
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [feedback, setFeedback] = useState<Feedback | null>(null)

  const [editTarget, setEditTarget] = useState<AdminUserListItem | null>(null)
  const [lifecycleTarget, setLifecycleTarget] = useState<{ user: AdminUserListItem; action: UserLifecycleAction } | null>(null)
  const [syncTarget, setSyncTarget] = useState<AdminUserListItem | null>(null)
  const [accessError, setAccessError] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false

    void (async () => {
      setLoading(true)
      setLoadError(null)
      try {
        const response = await getUsers(page, PAGE_SIZE)
        if (!cancelled) {
          setData(response)
        }
      } catch (err) {
        if (!cancelled) {
          setData(null)
          setLoadError(adminUserErrorMessage(err))
        }
      } finally {
        if (!cancelled) {
          setLoading(false)
        }
      }
    })()

    return () => {
      cancelled = true
    }
  }, [page, refreshKey])

  const reload = () => {
    setLoading(true)
    setRefreshKey((key) => key + 1)
  }

  const closeDialogs = useCallback(() => {
    setEditTarget(null)
    setLifecycleTarget(null)
    setSyncTarget(null)
  }, [])

  const blockAdminAccess = useCallback((message: string) => {
    closeDialogs()
    setData(null)
    setFeedback(null)
    setAccessError(message)
  }, [closeDialogs])

  const handleFirebaseWriteError = (error: unknown) => {
    const message = adminUserErrorMessage(error, true)
    if (adminUserAccessError(error)) {
      blockAdminAccess(message)
      return
    }

    closeDialogs()
    setFeedback({ type: 'error', message })
    reload()
  }

  const runFirebaseChange = async (user: AdminUserListItem, change: Parameters<typeof changeFirebaseUser>[2], message: string) => {
    if (!user.eTag) return
    try {
      const result = await changeFirebaseUser(user.userId, user.eTag, change)
      closeDialogs()
      const sync = result.data?.claimsSync
      setFeedback(result.status === 202
        ? { type: 'pending', message: `DB に変更を保存しました。Firebase への反映は保留中です。${sync ? `（${syncLabel(sync)}）` : ''}` }
        : { type: 'success', message })
      reload()
    } catch (error) {
      handleFirebaseWriteError(error)
    }
  }

  const handleUpdateRole = async (role: AdminUserRole) => {
    if (!editTarget) return
    await runFirebaseChange(editTarget, { kind: 'role', role }, 'DB のロールを変更しました。')
  }

  const handleLifecycle = async () => {
    if (!lifecycleTarget) return
    const { user, action } = lifecycleTarget
    if (action === 'allow-invite' || action === 'deny-invite') {
      const canInvite = action === 'allow-invite'
      await runFirebaseChange(user, { kind: 'invitation-permission', canInvite },
        canInvite ? 'アプリへの招待を許可しました。' : '招待権限を取り消しました。')
    } else if (action === 'delete') {
      await runFirebaseChange(user, { kind: 'delete' }, 'ユーザーを論理削除しました。')
    } else {
      const status = action === 'suspend' ? 'Suspended' : 'Active'
      await runFirebaseChange(user, { kind: 'status', status },
        action === 'suspend' ? '利用を停止しました。' : '利用を再開しました。')
    }
  }

  const listingError = accessError ?? loadError
  const summary = listingError ? undefined : data?.summary
  const items = data?.items ?? []
  const totalItems = data?.totalItems ?? 0
  const totalPages = Math.max(1, Math.ceil(totalItems / PAGE_SIZE))

  return (
    <SettingsLayout
      title="ユーザー管理"
      description="ロール、利用状態、招待の進行状況を確認できます。"
      breadcrumbs={[]}
      actions={!listingError && data && <a className="theater-button" href="#invitation-heading">招待管理へ</a>}
    >
      {feedback && (
        <div
          className={`settings-notice user-feedback user-feedback--${feedback.type}`}
          role={feedback.type === 'error' ? 'alert' : 'status'}
        >
          {feedback.message}
        </div>
      )}

      {summary && (
        <dl className="user-management-summary">
          <div className="theater-panel user-summary-card">
            <dt>全ユーザー</dt><dd>{summary.totalCount}</dd>
          </div>
          <div className="theater-panel user-summary-card">
            <dt>直近1か月の利用者</dt><dd>{summary.activeCount}</dd>
          </div>
          <div className="theater-panel user-summary-card">
            <dt>承認待ち</dt><dd>{summary.pendingCount}</dd>
          </div>
        </dl>
      )}

      <section className="theater-panel settings-stack" aria-labelledby="user-list-heading">
        <h2 id="user-list-heading">ユーザー一覧</h2>
        {listingError ? (
          <div className="settings-stack">
            <p className="settings-notice settings-error" role="alert">{listingError}</p>
            <button type="button" className="theater-button"
              onClick={() => {
                setAccessError(null)
                setLoadError(null)
                reload()
              }}>ユーザー一覧を再取得</button>
          </div>
        ) : loading ? (
          <p className="settings-notice" role="status">ユーザー一覧を読み込み中…</p>
        ) : items.length === 0 ? (
          <p className="settings-notice">ユーザーが登録されていません。</p>
        ) : (
          <div className="settings-table-scroll user-table-scroll" tabIndex={0} role="region" aria-label="ユーザー一覧の表">
            <table className="settings-table" aria-labelledby="user-list-heading">
              <thead>
                <tr>
                  <th scope="col">ユーザーID</th>
                  <th scope="col">ユーザー</th>
                  <th scope="col">ロール（DB）</th>
                  <th scope="col">登録日</th>
                  <th scope="col">最終ログイン</th>
                  <th scope="col">利用状態（DB）</th>
                  <th scope="col">Firebase 同期</th>
                  <th scope="col">操作</th>
                </tr>
              </thead>
              <tbody>
                {items.map((item) => {
                  const self = item.userId.toLowerCase() === appUserId?.toLowerCase()
                  const canManage = Boolean(item.eTag && item.claimsSync && !self)
                  const sync = item.claimsSync
                  const canResume = sync?.status === 'Synced' && sync.desiredVersion != null &&
                    sync.desiredVersion === sync.syncedVersion && sync.pendingActions === 0
                  return (
                    <tr key={item.userId}>
                      <td><code>{shortId(item.userId)}</code></td>
                      <td>
                        <div className="user-cell">
                          {item.thumbnailUrl ? (
                            <img className="user-cell__avatar" src={item.thumbnailUrl} alt="" onError={handleImageError} />
                          ) : (
                            <div className="user-cell__avatar user-cell__avatar--placeholder">
                              <span className="material-symbols-outlined" aria-hidden="true">person</span>
                            </div>
                          )}
                          <div className="user-cell__names">
                            <span className="user-cell__name">{item.userName}</span>
                            <span className="user-cell__email">{item.email}</span>
                          </div>
                        </div>
                      </td>
                      <td>
                        <span className="settings-chip">{item.role}</span>
                      </td>
                      <td><time dateTime={item.createdAt}>{formatDate(item.createdAt)}</time></td>
                      <td>{item.lastLoginAt
                        ? <time dateTime={item.lastLoginAt}>{formatDate(item.lastLoginAt)}</time>
                        : '未ログイン'}</td>
                      <td>
                        <span className={`settings-chip user-status user-status--${item.status.toLowerCase()}`}>
                          {statusLabels[item.status]}
                        </span>
                      </td>
                      <td className="user-sync-summary">
                        {item.claimsSync ? (
                          <>
                            <span className={`settings-chip user-status user-status--${item.claimsSync.status.toLowerCase()}`}>{syncLabel(item.claimsSync)}</span>
                            <small>目標 {item.claimsSync.desiredVersion ?? '—'} / 同期済み {item.claimsSync.syncedVersion ?? '—'}</small>
                          </>
                        ) : '—'}
                      </td>
                      <td>
                        <div className="row-actions">
                          {self && <span className="settings-help">自分のアカウント</span>}
                          {canManage && item.status === 'Active' && <button
                            type="button"
                            className="theater-button"
                            onClick={() => {
                              setFeedback(null)
                              setEditTarget(item)
                            }}
                          >
                            ロール変更
                          </button>}
                          {userInvitationsEnabled && role === 'Admin' && canManage && item.role !== 'Admin' &&
                            typeof item.canInvite === 'boolean' &&
                            (item.status === 'Active' || (item.status === 'Suspended' && item.canInvite)) && (
                              <button type="button" className="theater-button"
                                onClick={() => {
                                  setFeedback(null)
                                  setLifecycleTarget({ user: item, action: item.canInvite ? 'deny-invite' : 'allow-invite' })
                                }}>
                                {item.canInvite ? '招待権限を取り消す' : '招待を許可'}
                              </button>
                            )}
                          {canManage && (item.status === 'Active' || item.status === 'PendingActivation') && (
                            <button type="button" className="theater-button"
                              onClick={() => {
                                setFeedback(null)
                                setLifecycleTarget({ user: item, action: 'suspend' })
                              }}>
                              利用停止
                            </button>
                          )}
                          {canManage && item.status === 'Suspended' && (
                            <button type="button" className="theater-button"
                              title={canResume ? '利用再開' : '利用再開には停止状態の同期完了が必要です'}
                              disabled={!canResume}
                              onClick={() => {
                                setFeedback(null)
                                setLifecycleTarget({ user: item, action: 'resume' })
                              }}>
                              利用再開
                            </button>
                          )}
                          {canManage && item.status !== 'Deleted' && <button
                            type="button"
                            className="theater-button settings-error"
                            onClick={() => {
                              setFeedback(null)
                              setLifecycleTarget({ user: item, action: 'delete' })
                            }}
                          >
                            論理削除
                          </button>}
                          {item.claimsSync && (
                            <button type="button" className="theater-button"
                              onClick={() => setSyncTarget(item)}>
                              同期詳細
                            </button>
                          )}
                        </div>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}

        {!listingError && !loading && items.length > 0 && (
          <div className="settings-pagination">
            <span className="settings-help">
              {totalItems} 件中 {items.length} 件を表示
            </span>
            <div className="settings-actions">
              <button
                type="button"
                className="theater-icon-button"
                disabled={page <= 1}
                onClick={() => setPage((p) => Math.max(1, p - 1))}
                aria-label="前のページ"
              >
                <span className="material-symbols-outlined">chevron_left</span>
              </button>
              <button
                type="button"
                className="theater-icon-button"
                disabled={page >= totalPages}
                onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
                aria-label="次のページ"
              >
                <span className="material-symbols-outlined">chevron_right</span>
              </button>
            </div>
          </div>
        )}
      </section>
      {!listingError && data && <AdminInvitationPanel onApproved={reload} />}

      {editTarget && !listingError && (
        <UserEditDialog
          user={editTarget}
          onClose={() => setEditTarget(null)}
          onSubmit={handleUpdateRole}
        />
      )}
      {lifecycleTarget && !listingError && (
        <UserLifecycleConfirmDialog
          {...lifecycleTarget}
          onClose={() => setLifecycleTarget(null)}
          onConfirm={handleLifecycle}
        />
      )}
      {syncTarget && !listingError && (
        <UserClaimsSyncDialog
          user={syncTarget}
          onClose={() => setSyncTarget(null)}
          onReload={reload}
          onAccessError={blockAdminAccess}
          onWriteError={handleFirebaseWriteError}
        />
      )}
    </SettingsLayout>
  )
}
