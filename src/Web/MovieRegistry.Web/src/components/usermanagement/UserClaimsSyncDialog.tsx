import { useEffect, useState } from 'react'
import type { AdminClaimsSyncState, AdminUserListItem } from '../../models/adminUser'
import { getClaimsSync, resyncClaims } from '../../services/adminUserService'
import { adminUserAccessError, adminUserErrorMessage, syncLabel } from './adminUserFeedback'
import { UserDialogError, UserDialogShell } from './UserDialogParts'
import { useDialogSubmit } from './userDialog'

const syncActions = [
  { flag: 1, label: 'Claims の更新' },
  { flag: 2, label: 'アカウントの無効化' },
  { flag: 4, label: 'アカウントの有効化' },
  { flag: 8, label: 'セッションの失効' },
]

interface UserClaimsSyncDialogProps {
  user: AdminUserListItem
  onClose: () => void
  onReload: () => void
  onAccessError: (message: string) => void
  onWriteError: (error: unknown) => void
}

/** Firebase への反映状況を確認し、現在の DB 状態への再同期を指示する。 */
export const UserClaimsSyncDialog = ({
  user, onClose, onReload, onAccessError, onWriteError,
}: UserClaimsSyncDialogProps) => {
  const [sync, setSync] = useState<AdminClaimsSyncState | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const { submitting, runSubmit } = useDialogSubmit('同期状態を取得できませんでした。')

  useEffect(() => {
    const controller = new AbortController()
    void getClaimsSync(user.userId, controller.signal).then(setSync).catch(error => {
      if (controller.signal.aborted) return
      const message = adminUserErrorMessage(error)
      if (adminUserAccessError(error)) onAccessError(message)
      else setLoadError(message)
    })
    return () => controller.abort()
  }, [user.userId, onAccessError])

  const refresh = () => runSubmit(async () => {
    setNotice(null)
    setLoadError(null)
    try {
      setSync(await getClaimsSync(user.userId))
      onReload()
    } catch (error) {
      const message = adminUserErrorMessage(error)
      if (adminUserAccessError(error)) onAccessError(message)
      else setLoadError(message)
    }
  })

  const resync = () => runSubmit(async () => {
    setNotice(null)
    try {
      const result = await resyncClaims(user.userId)
      setSync(result.data)
      setNotice(result.status === 202
        ? '再同期を受け付けました。Firebase への反映は保留中です。'
        : 'Firebase への反映を確認しました。')
      onReload()
    } catch (error) {
      onWriteError(error)
    }
  })

  const pending = syncActions.filter(({ flag }) => (flag & (sync?.pendingActions ?? 0)) !== 0)

  return (
    <UserDialogShell titleId="sync-dialog-title" title="Firebase 同期詳細" onClose={submitting ? undefined : onClose}>
      <div className="user-dialog__body">
        <p className="user-dialog__confirm-text"><strong>{user.userName}</strong></p>
        <UserDialogError message={loadError} />
        {!loadError && !sync && <p role="status">読み込み中...</p>}
        {!loadError && sync && (
          <dl className="user-sync-details">
            <dt>同期状態</dt><dd>{syncLabel(sync)}</dd>
            <dt>目標バージョン</dt><dd>{sync.desiredVersion ?? '—'}</dd>
            <dt>同期済みバージョン</dt><dd>{sync.syncedVersion ?? '—'}</dd>
            <dt>保留中の処理</dt><dd>{pending.map(({ label }) => label).join('、') || 'なし'}</dd>
            {sync.lastError === 'InvalidBinding' && (
              <><dt>前回の同期</dt><dd>有効な Firebase の紐付けを確認できませんでした。</dd></>
            )}
          </dl>
        )}
        {notice && <p role="status">{notice}</p>}
      </div>
      <footer className="user-dialog__footer">
        <button type="button" className="theater-button"
          onClick={() => void refresh()} disabled={submitting || (!sync && !loadError)}>最新状態を取得</button>
        <button type="button" className="theater-button theater-button-primary"
          onClick={() => void resync()} disabled={submitting || !!loadError || sync?.desiredVersion == null}>再同期する</button>
      </footer>
    </UserDialogShell>
  )
}
