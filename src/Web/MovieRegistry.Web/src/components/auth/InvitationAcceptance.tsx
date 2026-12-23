import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useAuth } from '../../auth/AuthProvider'
import {
  claimInvitationToken, clearInvitationToken, getInvitationToken, getInvitationTokenIssue,
} from '../../auth/invitationToken'
import type { ConfirmedDocumentAction } from '../../models/document'
import { ApiError } from '../../services/httpClient'
import {
  acceptInvitation, canRetryRegistrationWrite, getRegistration, previewInvitation, registrationError,
} from '../../services/registrationService'
import type { InvitationAcceptance as AcceptanceRequest, InvitationPreview } from '../../services/registrationService'
import { DocumentActionForm } from '../documents/DocumentActionForm'

const controlCharacter = /\p{Cc}/u
const edgeWhitespace = /^\p{White_Space}+|\p{White_Space}+$/gu

export function InvitationAcceptance() {
  const { firebaseUid, logout } = useAuth()
  const token = getInvitationToken(firebaseUid)
  const navigate = useNavigate()
  const [invitation, setInvitation] = useState<InvitationPreview | null>(null)
  const [loading, setLoading] = useState(Boolean(token && firebaseUid))
  const [attempt, setAttempt] = useState(0)
  const [submitting, setSubmitting] = useState(false)
  const [needsStatusCheck, setNeedsStatusCheck] = useState(false)
  const [canRetryWrite, setCanRetryWrite] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [userName, setUserName] = useState('')
  const [nameError, setNameError] = useState<string | null>(null)
  const nameInput = useRef<HTMLInputElement>(null)
  const request = useRef<AbortController | null>(null)
  const writing = useRef(false)
  const operation = useRef<{ key: string; payload: string } | null>(null)

  useEffect(() => {
    if (!token || !firebaseUid || claimInvitationToken(firebaseUid) !== token) return

    const controller = new AbortController()
    const { signal } = controller
    request.current = controller
    void previewInvitation(token, signal).then(preview => {
      signal.throwIfAborted()
      if (preview.kind === 'New' &&
          (!preview.requiredActions.some(action => action.kind === 'Terms') ||
           !preview.requiredActions.some(action => action.kind === 'Privacy'))) {
        setError('初回登録に必要な文書を確認できませんでした。')
        return
      }
      setInvitation(preview)
    }).catch(failure => {
      if (!signal.aborted) setError(registrationError(failure))
    }).finally(() => {
      if (!signal.aborted) setLoading(false)
    })
    return () => controller.abort()
  }, [attempt, firebaseUid, token])

  const finishAcceptance = (invitationKind: InvitationPreview['kind']) => {
    clearInvitationToken()
    void navigate('/registration-pending', { replace: true, state: { invitationKind, firebaseUid } })
  }

  const checkAfterFailure = async (current: InvitationPreview, signal: AbortSignal) => {
    setNeedsStatusCheck(true)
    try {
      const next = await getRegistration(signal)
      signal.throwIfAborted()
      if (next.status === 'Active' || next.status === 'PendingActivation') {
        finishAcceptance(current.kind)
        return
      }
      setNeedsStatusCheck(false)
      setCanRetryWrite(next.status === 'NotRegistered' || next.status === 'Invited' || next.status === 'PendingApproval')
      if (next.status === 'Suspended' || next.status === 'Deleted') {
        void navigate('/registration-pending', { replace: true })
      }
      if (next.status === 'Expired' || next.status === 'Revoked') {
        setInvitation(null)
        setError('この招待は利用できません。招待した管理者に新しいリンクを依頼してください。')
      }
    } catch (failure) {
      if (!signal.aborted) setError(registrationError(failure))
    }
  }

  const withRequest = async (run: (signal: AbortSignal) => Promise<void>) => {
    const signal = request.current?.signal
    if (!signal || signal.aborted || writing.current || !token || !firebaseUid ||
        claimInvitationToken(firebaseUid) !== token) return

    writing.current = true
    setSubmitting(true)
    setError(null)
    try {
      await run(signal)
    } finally {
      writing.current = false
      if (!signal.aborted) setSubmitting(false)
    }
  }

  const submit = async (actions: ConfirmedDocumentAction[]) => {
    if (!invitation || !token || needsStatusCheck) return

    const normalizedName = userName.replace(edgeWhitespace, '')
    if (invitation.kind === 'New' && (!normalizedName || normalizedName.length > 100 || controlCharacter.test(normalizedName))) {
      setNameError('前後の空白を除き、制御文字を含まない1〜100文字のユーザー名を入力してください。')
      nameInput.current?.focus()
      return
    }

    const input: AcceptanceRequest = {
      token,
      ...(invitation.kind === 'New' && { userName: normalizedName }),
      actions,
    }
    const payload = JSON.stringify(input)
    await withRequest(async signal => {
      if (operation.current?.payload !== payload) operation.current = { key: crypto.randomUUID(), payload }
      try {
        await acceptInvitation(input, operation.current.key, signal)
        signal.throwIfAborted()
        finishAcceptance(invitation.kind)
      } catch (failure) {
        if (signal.aborted) return
        setError(registrationError(failure))
        if (canRetryRegistrationWrite(failure)) {
          await checkAfterFailure(invitation, signal)
          return
        }
        operation.current = null
        setCanRetryWrite(false)
        if (failure instanceof ApiError &&
            (failure.code === 'document_actions_changed' || failure.code === 'invalid_document_actions')) {
          setInvitation(null)
        }
      }
    })
  }

  const retryPreview = () => {
    setLoading(true)
    setError(null)
    setAttempt(previous => previous + 1)
  }

  const tokenIssue = getInvitationTokenIssue(firebaseUid)
  return (
    <>
      {!token && <p>{tokenIssue ?? '管理者から届いた招待リンクを開いてください。'}</p>}
      {loading && <p role="status">招待を確認しています…</p>}
      {submitting && <p role="status">{needsStatusCheck ? '登録結果を確認しています…' : '登録しています…'}</p>}
      {error && <p className="status-error" role="alert">{error}</p>}
      {invitation?.kind === 'Migration' && <p>既存アカウントを引き継ぎます。ユーザー名は引き継がれます。</p>}
      {invitation && (
        <DocumentActionForm requiredActions={invitation.requiredActions} busy={submitting || needsStatusCheck}
          onSubmit={actions => void submit(actions)}
          submitLabel={canRetryWrite ? '登録を再試行' : '招待を受ける'}>
          {invitation.kind === 'New' && (
            <label>
              ユーザー名
              <input ref={nameInput} autoFocus disabled={submitting} value={userName} autoComplete="nickname"
                aria-required="true" aria-invalid={Boolean(nameError) || undefined}
                aria-describedby={nameError ? 'invitation-name-error' : 'invitation-name-hint'}
                onChange={event => {
                  setUserName(event.target.value)
                  setNameError(null)
                }} />
              <span id="invitation-name-hint">前後の空白を除き、1〜100文字で入力してください。</span>
              {nameError && <span id="invitation-name-error" className="status-error" role="alert">{nameError}</span>}
            </label>
          )}
        </DocumentActionForm>
      )}
      <div className="auth-actions">
        {token && error && !invitation && !loading &&
          <button type="button" className="theater-button" onClick={retryPreview}>招待内容を再確認</button>}
        {invitation && needsStatusCheck &&
          <button type="button" className="theater-button" disabled={submitting}
            onClick={() => void withRequest(signal => checkAfterFailure(invitation, signal))}>登録結果を確認</button>}
        {!loading && !submitting &&
          <Link className="theater-button" to="/registration-pending">利用状況を確認</Link>}
        <button type="button" className="theater-button" onClick={() => void logout()}>ログアウト</button>
      </div>
    </>
  )
}
