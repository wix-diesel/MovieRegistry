import { useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { invitationPath } from '../auth/invitationToken'
import {
  canRetryRegistrationWrite, getRegistration, registrationError, verifyInvitationMailbox,
} from '../services/registrationService'
import type { InvitationKind, Registration } from '../services/registrationService'
import { AuthLayout } from '../components/auth/AuthLayout'
import { InvitationAcceptance } from '../components/auth/InvitationAcceptance'
import { buildPageTitle } from '../config/appConfig'
import { DocumentDialogButton } from '../components/documents/DocumentDialogButton'
import type { RequiredDocumentAction } from '../models/document'
import { getCurrentUserDocumentStatus } from '../services/documentService'

const statusMessages: Record<Registration['status'], string> = {
  NotRegistered: '利用を始めるには、管理者から届いた招待リンクを開いてください。',
  Invited: '管理者から届いた招待リンクを開いて、登録してください。',
  PendingApproval: '承認待ちの申請があります。招待リンクを開き直して登録手続きに進めます。',
  PendingActivation: '登録が完了しました。利用権限の反映を待っています。時間をおいて利用状況を確認してください。',
  Active: '登録が完了しました。利用権限を確認しています。',
  Suspended: 'アカウントの利用が停止されています。管理者にお問い合わせください。',
  Deleted: 'このアカウントでは利用できません。管理者にお問い合わせください。',
  Revoked: '招待は取り消されました。招待した管理者にお問い合わせください。',
  Expired: '招待の有効期限が切れました。招待した管理者に新しいリンクを依頼してください。',
}

const statusLabels: Record<Registration['status'], string> = {
  NotRegistered: '未登録',
  Invited: '招待済み',
  PendingApproval: '承認待ち',
  PendingActivation: '権限の反映待ち',
  Active: '登録済み',
  Suspended: '利用停止中',
  Deleted: '削除済み',
  Revoked: '招待取消',
  Expired: '期限切れ',
}

export function RegistrationPage({ invitation = false }: { invitation?: boolean }) {
  const { accountName, firebaseUid } = useAuth()
  const title = invitation ? '招待の確認' : '利用状況の確認'

  useEffect(() => {
    document.title = buildPageTitle(title)
  }, [title])

  return (
    <AuthLayout title={title}>
      {accountName && <p className="auth-help">サインイン中のアカウント：{accountName}</p>}
      {invitation ? <InvitationAcceptance key={firebaseUid} /> : <RegistrationStatus key={firebaseUid} />}
    </AuthLayout>
  )
}

function RegistrationStatus() {
  const { firebaseUid, getIdToken, logout, roles } = useAuth()
  const navigate = useNavigate()
  const { state }: { state: unknown } = useLocation()
  const invitationKind: InvitationKind | null = state && typeof state === 'object' &&
    'firebaseUid' in state && state.firebaseUid === firebaseUid && 'invitationKind' in state &&
    (state.invitationKind === 'New' || state.invitationKind === 'Migration') ? state.invitationKind : null
  const hasAccess = roles.length > 0
  const [registration, setRegistration] = useState<Registration | null>(null)
  const [busy, setBusy] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [mailboxCode, setMailboxCode] = useState('')
  const [verifyKey, setVerifyKey] = useState<string | null>(null)
  const [requiredActions, setRequiredActions] = useState<RequiredDocumentAction[]>([])
  const pageRequest = useRef<AbortController | null>(null)
  const refreshedToken = useRef(false)

  const checkRegistration = useCallback((signal: AbortSignal) =>
    getRegistration(signal).then(async next => {
      signal.throwIfAborted()
      setRegistration(next)
      if (next.status !== 'Active') {
        setRequiredActions([])
        return
      }

      if (!hasAccess || (invitationKind && !refreshedToken.current)) {
        const token = await getIdToken(true)
        signal.throwIfAborted()
        if (!token) {
          setError('利用権限を更新できませんでした。時間をおいて利用状況を確認してください。')
          return
        }
        refreshedToken.current = true
      }
      if (!hasAccess) return

      if (invitationKind) {
        const documentSignal = AbortSignal.any([signal, AbortSignal.timeout(10_000)])
        const status = await getCurrentUserDocumentStatus(documentSignal)
        documentSignal.throwIfAborted()
        setRequiredActions(status.requiredActions)
        if (status.requiredActions.length > 0) return
      }

      void navigate(invitationKind === 'New' ? '/dashboard' : '/top', { replace: true })
    }).catch(failure => {
      if (!signal.aborted) setError(registrationError(failure))
    }).finally(() => {
      if (!signal.aborted) setBusy(false)
    }), [hasAccess, getIdToken, invitationKind, navigate])

  useEffect(() => {
    const controller = new AbortController()
    pageRequest.current = controller
    void checkRegistration(controller.signal)
    return () => controller.abort()
  }, [checkRegistration])

  const refresh = () => {
    const signal = pageRequest.current?.signal
    if (!signal || busy) return
    setBusy(true)
    setError(null)
    void checkRegistration(signal)
  }

  const verify = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const code = mailboxCode.trim()
    const signal = pageRequest.current?.signal
    if (!signal || busy || !registration?.invitationId || !code) return

    const key = verifyKey ?? crypto.randomUUID()
    setVerifyKey(key)
    setBusy(true)
    setError(null)
    try {
      const next = await verifyInvitationMailbox(registration.invitationId, code, key, signal)
      signal.throwIfAborted()
      setRegistration(next)
      setVerifyKey(null)
      setMailboxCode('')
    } catch (failure) {
      if (!signal.aborted) {
        if (!canRetryRegistrationWrite(failure)) setVerifyKey(null)
        setError(registrationError(failure))
      }
    } finally {
      if (!signal.aborted) setBusy(false)
    }
  }

  const pending = registration?.status === 'PendingApproval'
  return (
    <>
      {busy && <p role="status">確認しています…</p>}
      {error && <p className="status-error" role="alert">{error}</p>}
      {registration && (
        <div className="registration-status" role="status">
          <span className="settings-chip">{statusLabels[registration.status]}</span>
          <p>{statusMessages[registration.status]}</p>
        </div>
      )}
      {requiredActions.length > 0 && (
        <section className="theater-panel registration-document">
          <h2>文書の再確認が必要です</h2>
          {requiredActions.map(action => <DocumentDialogButton key={action.kind} document={action} />)}
        </section>
      )}
      {pending && (
        <section className="theater-panel registration-verification">
          <h2>過去の申請の本人確認</h2>
          {registration.mailboxVerified ? <p>メール確認が完了しました。管理者の承認をお待ちください。</p> : (
            <form className="registration-form" onSubmit={event => void verify(event)}>
              <label>
                メール確認コード
                <input value={mailboxCode} required disabled={busy} autoComplete="off"
                  maxLength={22} spellCheck={false} onChange={event => {
                    setMailboxCode(event.target.value)
                    setVerifyKey(null)
                  }} />
              </label>
              <p>管理者からメールで確認コードを受け取った場合に入力してください。</p>
              <button type="submit" className="theater-button" disabled={busy}>メールを確認</button>
            </form>
          )}
        </section>
      )}
      <div className="auth-actions">
        <button type="button" className="theater-button" disabled={busy} onClick={refresh}>利用状況を確認</button>
        {(registration?.status === 'NotRegistered' || registration?.status === 'Invited') && (
          <Link className="theater-button" to={invitationPath}>招待を確認</Link>
        )}
        <button type="button" className="theater-button" onClick={() => void logout()}>ログアウト</button>
      </div>
    </>
  )
}
