import { QRCodeSVG } from 'qrcode.react'
import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { useAuth } from '../../auth/AuthProvider'
import { userInvitationsEnabled } from '../../config/userInvitations'
import type { IssuedInvitation } from '../../services/adminInvitationService'
import { ApiError } from '../../services/httpClient'
import { getInvitationPermission, issueUserInvitation } from '../../services/userInvitationService'
import { formatLocalDateTime } from '../../utils/apiDateTime'

/** 新規会員を招待する。既存会員向けのフレンド登録とは独立して扱う。 */
export const UserInvitationPanel = () => {
  const { appUserId, role } = useAuth()
  if (!userInvitationsEnabled || !appUserId || role === 'Admin') return null
  return <InvitationForm key={appUserId} />
}

const InvitationForm = () => {
  const [permitted, setPermitted] = useState(false)
  const [email, setEmail] = useState('')
  const [invitation, setInvitation] = useState<IssuedInvitation>()
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState('')
  const [copyStatus, setCopyStatus] = useState('')
  const request = useRef<AbortController | null>(null)
  const key = useRef<string | null>(null)

  useEffect(() => {
    const check = new AbortController()
    void getInvitationPermission(check.signal).then(result => {
      if (!check.signal.aborted) setPermitted(result.canInvite)
    }).catch(() => {
      if (!check.signal.aborted) setPermitted(false)
    })
    return () => {
      check.abort()
      request.current?.abort()
    }
  }, [])

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    if (!permitted || !email.trim() || request.current) return
    const controller = new AbortController()
    request.current = controller
    key.current ??= crypto.randomUUID()
    setSubmitting(true)
    setError('')
    try {
      const issued = await issueUserInvitation(email.trim(), key.current, controller.signal)
      if (controller.signal.aborted) return
      setInvitation(issued)
    } catch (failure) {
      if (failure instanceof ApiError && [403, 404].includes(failure.status)) {
        setPermitted(false)
      } else {
        setError(failure instanceof ApiError && failure.status === 400
          ? '招待先のメールアドレスを確認してください。'
          : '発行結果を確認できませんでした。もう一度お試しください。')
      }
    } finally {
      request.current = null
      setSubmitting(false)
    }
  }

  const copyLink = async (url: string) => {
    try {
      await navigator.clipboard.writeText(url)
      setCopyStatus('招待リンクをコピーしました。')
    } catch {
      setCopyStatus('招待リンクを選択してコピーしてください。')
    }
  }

  if (!permitted) return null
  return (
    <section className="theater-panel settings-stack" aria-labelledby="member-invitation-title">
      <h2 id="member-invitation-title">Movie Registry に招待</h2>
      <p className="settings-help">招待先と一致する確認済みメールで登録できます。招待だけではフレンドになりません。</p>
      {invitation ? (
        <>
          <p>招待先 {email}</p>
          <p>有効期限 <time dateTime={invitation.expiresAt}>{formatLocalDateTime(invitation.expiresAt)}</time></p>
          {invitation.url ? (
            <>
              <p>この画面を閉じる前に、招待先の本人にだけリンクか QR コードを渡してください。</p>
              <QRCodeSVG value={invitation.url} size={180} marginSize={4} title="アプリ招待用QRコード" />
              <input aria-label="招待リンク" readOnly value={invitation.url} onFocus={event => event.target.select()} />
              <button className="theater-button" type="button" onClick={() => void copyLink(invitation.url!)}>リンクをコピー</button>
              <p role="status">{copyStatus}</p>
            </>
          ) : <p>招待は発行済みです。リンクの再発行は管理者に依頼してください。</p>}
          <button className="theater-button" type="button" onClick={() => {
            setEmail('')
            setCopyStatus('')
            setInvitation(undefined)
            key.current = null
          }}>閉じる</button>
        </>
      ) : (
        <form className="settings-stack" onSubmit={event => void submit(event)}>
          <label className="settings-field">
            招待先メールアドレス
            <input type="email" required maxLength={256} value={email} disabled={submitting}
              onChange={event => {
                setEmail(event.target.value)
                key.current = null
              }} />
          </label>
          <p className="settings-help">メールは自動送信されません。</p>
          {error && <p className="settings-error" role="alert">{error}</p>}
          <button type="submit" className="theater-button theater-button-primary" disabled={submitting || !email.trim()}>
            {submitting ? '発行中…' : '招待リンクを発行'}
          </button>
        </form>
      )}
    </section>
  )
}
