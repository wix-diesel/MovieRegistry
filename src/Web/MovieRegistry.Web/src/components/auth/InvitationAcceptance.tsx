import { useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '../../auth/AuthProvider'
import { claimInvitationToken, getInvitationToken } from '../../auth/invitationToken'
import { ApiError } from '../../services/httpClient'
import {
  acceptInvitation, canRetryRegistrationWrite, getInvitationDocument, previewInvitation, registrationError,
} from '../../services/registrationService'
import type { RequiredDocumentAction } from '../../services/registrationService'

const documentLabels = {
  Terms: { title: '利用規約', confirmation: '利用規約に同意する' },
  Privacy: { title: 'プライバシーポリシー', confirmation: 'プライバシーポリシーを確認した' },
}

interface InvitationDetails {
  kind: 'New' | 'Migration'
  documents: { required: RequiredDocumentAction; body: string }[]
}

function isValidUserName(value: string) {
  return value.length >= 1 && value.length <= 100 && !Array.from(value).some(character => {
    const code = character.charCodeAt(0)
    return code < 32 || (code >= 127 && code <= 159)
  })
}

export function InvitationAcceptance() {
  const { firebaseUid, logout } = useAuth()
  const token = getInvitationToken(firebaseUid)
  const navigate = useNavigate()
  const [invitation, setInvitation] = useState<InvitationDetails | null>(null)
  const [loading, setLoading] = useState(Boolean(token && firebaseUid))
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [userName, setUserName] = useState('')
  const [confirmed, setConfirmed] = useState<Partial<Record<RequiredDocumentAction['kind'], boolean>>>({})
  const request = useRef<AbortController | null>(null)
  const operationKey = useRef<string | null>(null)

  const loadInvitation = useCallback((signal: AbortSignal) => {
    if (!token || !firebaseUid || claimInvitationToken(firebaseUid) !== token) return
    return previewInvitation(token, signal).then(async preview => {
      const documents = await Promise.all(preview.requiredActions.map(async required => {
        const { body } = await getInvitationDocument(required, signal)
        return { required, body }
      }))
      signal.throwIfAborted()
      setInvitation({ kind: preview.kind, documents })
    }).catch(failure => {
      if (!signal.aborted) setError(registrationError(failure))
    }).finally(() => {
      if (!signal.aborted) setLoading(false)
    })
  }, [firebaseUid, token])

  useEffect(() => {
    const controller = new AbortController()
    request.current = controller
    void loadInvitation(controller.signal)
    return () => controller.abort()
  }, [loadInvitation])

  const normalizedName = userName.trim()
  const canSubmit = invitation && (invitation.kind === 'Migration' || isValidUserName(normalizedName)) &&
    invitation.documents.every(({ required }) => confirmed[required.kind])

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const signal = request.current?.signal
    if (!signal || submitting || !invitation || !canSubmit ||
      !token || !firebaseUid || claimInvitationToken(firebaseUid) !== token) return

    const key = operationKey.current ??= crypto.randomUUID()
    setSubmitting(true)
    setError(null)
    try {
      await acceptInvitation({
        token,
        ...(invitation.kind === 'New' && { userName: normalizedName }),
        actions: invitation.documents.map(({ required }) => ({ ...required, confirmed: true })),
      }, key, signal)
      signal.throwIfAborted()
      void navigate('/registration-pending', { replace: true })
    } catch (failure) {
      if (signal.aborted) return
      if (!canRetryRegistrationWrite(failure)) operationKey.current = null
      if (failure instanceof ApiError &&
          (failure.code === 'document_actions_changed' || failure.code === 'invalid_document_actions')) {
        setInvitation(null)
        setConfirmed({})
      }
      setError(registrationError(failure))
    } finally {
      if (!signal.aborted) setSubmitting(false)
    }
  }

  const retryPreview = () => {
    const signal = request.current?.signal
    if (!signal || loading) return
    setLoading(true)
    setError(null)
    void loadInvitation(signal)
  }

  return (
    <>
      {!token && <p>管理者から届いた招待リンクを開いてください。</p>}
      {loading && <p role="status">招待を確認しています…</p>}
      {submitting && <p role="status">登録しています…</p>}
      {error && <p className="status-error" role="alert">{error}</p>}
      {invitation && (
        <form className="registration-form" onSubmit={event => void submit(event)}>
          {invitation.kind === 'New' && (
            <label>
              ユーザー名
              <input required disabled={submitting} value={userName} autoComplete="nickname"
                aria-describedby="invitation-name-hint" onChange={event => {
                  setUserName(event.target.value)
                  operationKey.current = null
                }} />
              <span id="invitation-name-hint">前後の空白を除き、1〜100文字で入力してください。</span>
            </label>
          )}
          {invitation.documents.map(({ required, body }) => (
            <div className="registration-document" key={required.kind}>
              <details>
                <summary>{documentLabels[required.kind].title}（第{required.version}版）</summary>
                <div className="registration-document-body">{body}</div>
              </details>
              <label className="registration-document-confirmation">
                <input type="checkbox" required disabled={submitting} checked={confirmed[required.kind] ?? false}
                  onChange={event => {
                    const checked = event.target.checked
                    setConfirmed(current => ({ ...current, [required.kind]: checked }))
                    operationKey.current = null
                  }} />
                {documentLabels[required.kind].confirmation}
              </label>
            </div>
          ))}
          <button type="submit" className="theater-button" disabled={!canSubmit || submitting}>
            {error ? '登録を再試行' : '招待を受ける'}
          </button>
        </form>
      )}
      <div className="auth-actions">
        {token && error && !invitation && !loading &&
          <button type="button" className="theater-button" onClick={retryPreview}>招待内容を再確認</button>}
        {!loading && !submitting &&
          <Link className="theater-button" to="/registration-pending">利用状況を確認</Link>}
        <button type="button" className="theater-button" onClick={() => void logout()}>ログアウト</button>
      </div>
    </>
  )
}
