import { useRef, useState } from 'react'
import type { AdminUserListItem, AdminUserRole } from '../../models/adminUser'
import { UserDialogError, UserDialogFooter, UserDialogShell } from './UserDialogParts'
import { ROLE_OPTIONS, useDialogSubmit } from './userDialog'

interface UserEditDialogProps {
  /** 編集対象ユーザー */
  user: AdminUserListItem
  /** 閉じる操作 */
  onClose: () => void
  /** ロール変更実行（失敗時は ApiError を throw する） */
  onSubmit: (role: AdminUserRole) => Promise<void>
}

/** ユーザー編集ダイアログ（ロール変更。メールは変更不可） */
export const UserEditDialog = ({ user, onClose, onSubmit }: UserEditDialogProps) => {
  const [role, setRole] = useState<AdminUserRole>(user.role)
  const roleSelect = useRef<HTMLSelectElement>(null)
  const { submitting, submitError, runSubmit } = useDialogSubmit('ロールの変更に失敗しました。')

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault()
    if (role === user.role) return
    void runSubmit(() => onSubmit(role))
  }

  return (
    <UserDialogShell titleId="edit-dialog-title" title="ロールを変更" initialFocusRef={roleSelect} onClose={submitting ? undefined : onClose}>
      <form onSubmit={handleSubmit}>
        <div className="user-dialog__body">
          <UserDialogError message={submitError} />

          <div className="user-dialog-field">
            <label htmlFor="edit-email">メールアドレス</label>
            <input id="edit-email" type="email" value={user.email} readOnly />
          </div>

          <div className="user-dialog-field">
            <label htmlFor="edit-role">ロール</label>
            <select
              id="edit-role"
              value={role}
              onChange={(e) => setRole(e.target.value as AdminUserRole)}
              disabled={submitting}
              ref={roleSelect}
            >
              {ROLE_OPTIONS.map((option) => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </select>
            <p className="user-dialog-field__hint">保存するとDBのロールが更新されます。Firebaseへの反映状況は同期詳細で確認できます。</p>
          </div>
        </div>

        <UserDialogFooter
          onClose={onClose}
          submitting={submitting}
          confirmDisabled={role === user.role}
          confirmLabel="変更を保存"
          submittingLabel="保存中..."
          variant="submit"
        />
      </form>
    </UserDialogShell>
  )
}
