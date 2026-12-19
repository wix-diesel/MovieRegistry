import type { AdminUserListItem } from '../../models/adminUser'
import { UserDialogError, UserDialogFooter, UserDialogShell } from './UserDialogParts'
import { useDialogSubmit } from './userDialog'

export type UserLifecycleAction = 'suspend' | 'resume' | 'delete' | 'allow-invite' | 'deny-invite'
const actions = {
  'allow-invite': {
    title: 'アプリへの招待を許可',
    confirm: '招待を許可する',
    detail: 'このユーザーは新規登録用の招待リンクを発行できます。登録には招待先と一致する確認済みメールが必要です。ロールは変わりません。',
  },
  'deny-invite': {
    title: '招待権限の取り消し',
    confirm: '招待権限を取り消す',
    detail: '以後は招待リンクを発行できません。発行済みのリンクは招待管理から個別に取り消せます。',
  },
  suspend: {
    title: '利用停止',
    confirm: '利用を停止する',
    detail: 'DB の利用状態を停止にします。発行済みのトークンで一部の通常操作が継続できる場合があります。',
  },
  resume: {
    title: '利用再開',
    confirm: '利用を再開する',
    detail: '再開を受け付け、Firebase への同期が完了すると利用可能になります。',
  },
  delete: {
    title: '論理削除',
    confirm: '論理削除する',
    detail: '利用を停止し、論理削除します。ユーザー ID、プロフィール、映画の個人データ、監査履歴は保持されます。この画面からは元に戻せません。',
  },
}

interface UserLifecycleConfirmDialogProps {
  user: AdminUserListItem
  action: UserLifecycleAction
  onClose: () => void
  onConfirm: () => Promise<void>
}

/** ユーザー管理操作の対象と影響を確認する。 */
export const UserLifecycleConfirmDialog = ({
  user, action, onClose, onConfirm,
}: UserLifecycleConfirmDialogProps) => {

  const labels = actions[action]
  const { submitting, submitError, runSubmit } = useDialogSubmit('操作を完了できませんでした。')

  return (
    <UserDialogShell titleId="lifecycle-dialog-title" title={labels.title} onClose={submitting ? undefined : onClose}>
      <form onSubmit={event => {
        event.preventDefault()
        void runSubmit(onConfirm)
      }}>
        <div className="user-dialog__body">
          <UserDialogError message={submitError} />
          <p className="user-dialog__confirm-text">
            <strong>{user.userName}</strong>（{user.email}）
          </p>
          <p className="user-dialog__confirm-text">{labels.detail}</p>
        </div>

        <UserDialogFooter
          onClose={onClose}
          submitting={submitting}
          confirmLabel={labels.confirm}
          submittingLabel="処理中..."
          {...(action === 'resume' || action === 'allow-invite'
            ? { variant: 'submit' as const }
            : { variant: 'danger' as const, onConfirm: () => void runSubmit(onConfirm) })}
        />
      </form>
    </UserDialogShell>
  )
}
