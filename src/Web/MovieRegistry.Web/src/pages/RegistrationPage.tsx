import { useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'
import { claimInvitationToken, getInvitationToken, invitationPath } from '../auth/invitationToken'
import {
  acceptInvitation, canRetryRegistrationWrite, getRegistration, registrationError, verifyInvitationMailbox,
} from '../services/registrationService'
import type { Registration } from '../services/registrationService'
import { AuthLayout } from '../components/auth/AuthLayout'
import { buildPageTitle } from '../config/appConfig'

const statusMessages: Record<Registration['status'], string> = {
  NotRegistered: '利用を始めるには、管理者から届いた招待リンクを開いてください。',
  Invited: '管理者から届いた招待リンクを開いて、登録してください。',
  PendingApproval: '承認待ちの申請があります。招待リンクを開き直すと、自動登録を試せます。',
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
  const { accountName, firebaseUid, getIdToken, logout, roles } = useAuth()
  const navigate = useNavigate()
  const title = invitation ? '招待の確認' : '利用状況の確認'

  useEffect(() => {
    document.title = buildPageTitle(title)
  }, [title])
  const token = invitation ? getInvitationToken(firebaseUid) : null
  const hasAccess = roles.length > 0
  const [registration, setRegistration] = useState<Registration | null>(null)
  const [busy, setBusy] = useState(!invitation || Boolean(token))
  const [error, setError] = useState<string | null>(null)
  const [mailboxCode, setMailboxCode] = useState('')
  const acceptKey = useRef<string | null>(null)
  const [verifyKey, setVerifyKey] = useState<string | null>(null)
  const pageRequest = useRef<AbortController | null>(null)

  const checkRegistration = useCallback((signal: AbortSignal) =>
    getRegistration(signal).then(async next => {
      signal.throwIfAborted()
      setRegistration(next)
      if (next.status === 'Active' && !hasAccess && !(await getIdToken?.(true)) && !signal.aborted) {
        setError('利用権限を更新できませんでした。時間をおいて利用状況を確認してください。')
      }
    }).catch(failure => {
      if (!signal.aborted) setError(registrationError(failure))
    }).finally(() => {
      if (!signal.aborted) setBusy(false)
    }), [hasAccess, getIdToken])

  const accept = useCallback((signal: AbortSignal) => {
    if (!token || !firebaseUid || claimInvitationToken(firebaseUid) !== token) return
    const key = acceptKey.current ??= crypto.randomUUID()
    return acceptInvitation(token, key, signal).then(() => {
      signal.throwIfAborted()
      void navigate('/registration-pending', { replace: true })
    }).catch(failure => {
      if (!signal.aborted) {
        if (!canRetryRegistrationWrite(failure)) acceptKey.current = null
        setError(registrationError(failure))
      }
    }).finally(() => {
      if (!signal.aborted) setBusy(false)
    })
  }, [token, firebaseUid, navigate])

  useEffect(() => {
    const controller = new AbortController()
    pageRequest.current = controller
    if (invitation) void accept(controller.signal)
    else void checkRegistration(controller.signal)
    return () => controller.abort()
  }, [invitation, accept, checkRegistration])

  const active = registration?.status === 'Active'
  useEffect(() => {
    if (active && hasAccess) void navigate('/top', { replace: true })
  }, [active, hasAccess, navigate])

  const refresh = () => {
    const signal = pageRequest.current?.signal
    if (!signal || busy) return
    setBusy(true)
    setError(null)
    if (invitation) void accept(signal)
    else void checkRegistration(signal)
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
    <AuthLayout title={title}>
      {accountName && <p className="auth-help">サインイン中のアカウント：{accountName}</p>}
      {busy && <p role="status">{invitation ? '招待を確認して登録しています…' : '確認しています…'}</p>}
      {error && <p className="status-error" role="alert">{error}</p>}
      {registration && (
        <div className="registration-status" role="status">
          <span className="settings-chip">{statusLabels[registration.status]}</span>
          <p>{statusMessages[registration.status]}</p>
        </div>
      )}
      {invitation && !token && <p>管理者から届いた招待リンクを開いてください。</p>}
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
        {invitation ? (
          <>
            {token && error && <button type="button" className="theater-button" onClick={refresh}>登録を再試行</button>}
            {!busy && <Link className="theater-button" to="/registration-pending">利用状況を確認</Link>}
          </>
        ) : (
          <>
            <button type="button" className="theater-button" disabled={busy} onClick={refresh}>利用状況を確認</button>
            {(registration?.status === 'NotRegistered' || registration?.status === 'Invited') && (
              <Link className="theater-button" to={invitationPath}>招待を確認</Link>
            )}
          </>
        )}
        <button type="button" className="theater-button" onClick={() => void logout()}>ログアウト</button>
      </div>
    </AuthLayout>
  )
}
