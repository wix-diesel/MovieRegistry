import { formatLocalDateTime } from '../../utils/apiDateTime'
import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import type { AdminUserRole } from '../../models/adminUser'
import {
  approveInvitation, invitationError, issueInvitation, issueMailboxChallenge,
  isUnconfirmedInvitationWrite, reissueInvitation, revokeInvitation,
} from '../../services/adminInvitationService'
import type { AdminInvitation, ApprovalProof, IssuedInvitation, KnownContact, MailboxChallenge } from '../../services/adminInvitationService'
import { ApiError } from '../../services/httpClient'
import { emailMatchLabel, isCurrent, providerLabel } from './invitationDisplay'
import { UserDialogError, UserDialogFooter, UserDialogShell } from './UserDialogParts'
import { ROLE_OPTIONS } from './userDialog'

export type InvitationAction =
  | { kind: 'issue' }
  | { kind: 'reissue' | 'revoke' | 'approve' | 'mailbox'; invitation: AdminInvitation }

const titles = {
  issue: '招待を発行',
  reissue: '招待を再発行',
  revoke: '招待を取り消す',
  approve: '本人確認と承認',
  mailbox: 'メール確認コードを発行',
}

const contactLabels: Record<KnownContact, string> = {
  InPerson: '対面',
  KnownPhone: '既知の電話番号',
  KnownMessaging: '既知のメッセージ経路',
}

type Result =
  | { kind: 'link'; data: IssuedInvitation }
  | { kind: 'mailbox'; data: MailboxChallenge }
  | { kind: 'approval'; status: string }

interface Attempt {
  key: string
  send: (key: string, signal: AbortSignal) => Promise<Result | null>
}

interface Props {
  action: InvitationAction
  onClose: () => void
  onChange: (notice?: string, approved?: boolean) => void
}

export const AdminInvitationDialog = ({ action, onClose, onChange }: Props) => {
  const invitation = action.kind === 'issue' ? undefined : action.invitation
  const [email, setEmail] = useState('')
  const [role, setRole] = useState<AdminUserRole>('User')
  const [basis, setBasis] = useState<KnownContact | 'InvitationMailbox' | ''>('')
  const [code, setCode] = useState('')
  const [identityConfirmed, setIdentityConfirmed] = useState(false)
  const [mismatchConfirmed, setMismatchConfirmed] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)
  const [mustReload, setMustReload] = useState(false)
  const [retry, setRetry] = useState<Attempt | null>(null)
  const [result, setResult] = useState<Result | null>(null)
  const [copyStatus, setCopyStatus] = useState('')
  const request = useRef<AbortController | null>(null)
  const emailInput = useRef<HTMLInputElement>(null)

  useEffect(() => () => request.current?.abort(), [])

  const byMailbox = basis === 'InvitationMailbox'
  const mailboxAvailable = invitation?.candidateEmailMatches === true && isCurrent(invitation.mailboxVerifiedUntil)
  const canCheckCode = isCurrent(invitation?.verificationExpiresAt)
  const mismatch = invitation?.candidateEmailMatches === false
  const canApprove = () => Boolean(invitation?.candidateUid && identityConfirmed &&
    (byMailbox ? mailboxAvailable :
      basis && isCurrent(invitation.verificationExpiresAt) && /^[A-Za-z0-9_-]{21}[AQgw]$/.test(code.trim()) &&
        (!mismatch || mismatchConfirmed)))

  const run = async (attempt: Attempt) => {
    if (request.current) return
    const controller = new AbortController()
    request.current = controller
    setSubmitting(true)
    setError(null)
    try {
      const response = await attempt.send(attempt.key, controller.signal)
      if (controller.signal.aborted) return
      setResult(response)
      setRetry(response?.kind === 'approval' && response.status === 'PendingActivation' ? attempt : null)
      onChange(response ? undefined : '招待を取り消しました。', response?.kind === 'approval')
      if (!response) onClose()
    } catch (failure) {
      if (controller.signal.aborted) return
      const unconfirmed = isUnconfirmedInvitationWrite(failure)
      setError(invitationError(failure))
      setRetry(unconfirmed ? attempt : null)
      if (!unconfirmed && failure instanceof ApiError &&
          ([404, 409, 410, 412].includes(failure.status) ||
            (failure.status === 403 && failure.code !== 'invitation_challenge_incorrect'))) {
        setMustReload(true)
        onChange()
      }
    } finally {
      request.current = null
      if (!controller.signal.aborted) setSubmitting(false)
    }
  }

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (request.current || mustReload) return
    if (retry) {
      void run(retry)
      return
    }
    if (result) return

    let send: Attempt['send']
    switch (action.kind) {
      case 'issue':
        if (!email.trim()) return
        send = async (key, signal) => ({ kind: 'link', data: await issueInvitation({ email: email.trim(), initialRole: role }, key, signal) })
        break
      case 'reissue':
        send = async (key, signal) => ({ kind: 'link', data: await reissueInvitation(action.invitation, key, signal) })
        break
      case 'revoke':
        send = async (key, signal) => {
          await revokeInvitation(action.invitation, key, signal)
          return null
        }
        break
      case 'mailbox':
        send = async (key, signal) => ({ kind: 'mailbox', data: await issueMailboxChallenge(action.invitation, key, signal) })
        break
      case 'approve': {
        if (!isCurrent(action.invitation.expiresAt)) {
          setError('招待の期限が切れました。一覧を確認してください。')
          setMustReload(true)
          onChange()
          return
        }
        if (!isCurrent(byMailbox ? action.invitation.mailboxVerifiedUntil : action.invitation.verificationExpiresAt)) {
          setError('確認期限が切れました。一覧から最新の確認状態を確認してください。')
          setMustReload(true)
          onChange()
          return
        }
        if (!basis || !canApprove()) return
        const proof: ApprovalProof = basis === 'InvitationMailbox'
          ? { verificationMethod: 'MailboxChallengeConfirmed', verificationBasis: basis }
          : { verificationMethod: 'AdminIdentityConfirmed', verificationBasis: basis, code: code.trim(), confirmEmailMismatch: mismatch && mismatchConfirmed }
        send = async (key, signal) => ({ kind: 'approval', status: (await approveInvitation(action.invitation, proof, key, signal)).status })
        break
      }
    }
    void run({ key: crypto.randomUUID(), send })
  }

  const close = () => {
    if (request.current) return
    if (retry && !result) onChange()
    onClose()
  }

  const shareValue = result?.kind === 'link' ? result.data.url : result?.kind === 'mailbox' ? result.data.code : undefined
  const shareLabel = result?.kind === 'mailbox' ? 'メール確認コード' : '招待 URL'
  const copy = async () => {
    if (!shareValue) return
    try {
      await navigator.clipboard.writeText(shareValue)
      setCopyStatus('コピーしました。')
    } catch {
      setCopyStatus('自動でコピーできませんでした。表示された値を選択してコピーしてください。')
    }
  }

  const pending = result?.kind === 'approval' && result.status === 'PendingActivation'
  const locked = submitting || Boolean(retry) || mustReload
  const finish = mustReload || Boolean(result && !pending)

  return (
    <UserDialogShell
      titleId="invitation-dialog-title"
      title={titles[action.kind]}
      initialFocusRef={emailInput}
      dismissOnBackdrop={false}
      onClose={submitting ? undefined : close}
    >
      <form onSubmit={submit}>
        <div className="user-dialog__body">
          <UserDialogError message={error} />
          {retry && !result && <p>同じ操作を再試行すると結果を確認できます。閉じる場合は、次の操作の前に招待一覧を確認してください。</p>}
          {action.kind === 'issue' && !result && (
            <>
              <div className="user-dialog-field">
                <label htmlFor="invitation-email">招待先メールアドレス</label>
                <input id="invitation-email" type="email" autoComplete="off" required maxLength={256}
                  ref={emailInput} disabled={locked} value={email} onChange={event => setEmail(event.target.value)} />
              </div>
              <div className="user-dialog-field">
                <label htmlFor="invitation-role">初期ロール</label>
                <select id="invitation-role" value={role} disabled={locked}
                  onChange={event => setRole(event.target.value as AdminUserRole)}>
                  {ROLE_OPTIONS.map(option => <option key={option}>{option}</option>)}
                </select>
              </div>
            </>
          )}
          {invitation && !result && (
            <p>{invitation.email} · {invitation.initialRole}
              {invitation.targetUserId && <><br />紐付け先ユーザー ID {invitation.targetUserId}</>}
            </p>
          )}
          {action.kind === 'reissue' && !result && <p>元の招待と申請を無効にし、新しい URL を発行します。</p>}
          {action.kind === 'revoke' && <p>この招待と申請を無効にします。</p>}
          {action.kind === 'mailbox' && !result && <p>申請者が入力する確認コードを発行します。発行後、招待先のメールアドレスに手動で送ってください。</p>}
          {action.kind === 'approve' && !result && (
            <>
              <dl className="invitation-verification">
                <dt>申請 UID</dt><dd>{invitation?.candidateUid ?? '不明'}</dd>
                <dt>プロバイダー</dt><dd>{providerLabel(invitation?.candidateProvider)}</dd>
                <dt>プロバイダーのメール</dt><dd>{emailMatchLabel(invitation?.candidateEmailMatches)}</dd>
                <dt>メール所有確認</dt><dd>{mailboxAvailable ? '確認済み' : '有効な確認なし'}</dd>
              </dl>
              <p>対面または以前から知っている連絡経路で本人と申請を確認し、本人から確認番号を受け取ってください。</p>
              {!canCheckCode && <p>本人確認番号が使えない場合は、申請者に招待リンクから登録するよう案内してください。</p>}
              <div className="user-dialog-field">
                <label htmlFor="invitation-basis">確認根拠</label>
                <select id="invitation-basis" value={basis} required disabled={locked}
                  onChange={event => {
                    setBasis(event.target.value as typeof basis)
                    setIdentityConfirmed(false)
                    setMismatchConfirmed(false)
                  }}>
                  <option value="">確認経路を選択</option>
                  {Object.entries(contactLabels).map(([value, label]) =>
                    <option key={value} value={value} disabled={!canCheckCode}>{label}</option>)}
                  {mailboxAvailable && <option value="InvitationMailbox">招待先メールの確認済みコード</option>}
                </select>
              </div>
              {basis && !byMailbox && (
                <div className="user-dialog-field">
                  <label htmlFor="invitation-code">本人確認番号</label>
                  <input id="invitation-code" required type="text" autoComplete="off" spellCheck={false}
                    disabled={locked} value={code} onChange={event => setCode(event.target.value)} />
                </div>
              )}
              {basis && (
                <label className="invitation-check">
                  <input type="checkbox" checked={identityConfirmed} disabled={locked}
                    onChange={event => setIdentityConfirmed(event.target.checked)} />
                  {byMailbox ? '招待先メールの所有確認とこの申請 UID を確認しました。' : '既知の経路で本人とこの申請 UID を確認しました。'}
                </label>
              )}
              {basis && mismatch && (
                <label className="invitation-check">
                  <input type="checkbox" checked={mismatchConfirmed} disabled={locked}
                    onChange={event => setMismatchConfirmed(event.target.checked)} />
                  招待先と異なるメールでの申請を本人に確認しました。
                </label>
              )}
            </>
          )}
          {result?.kind === 'link' && (
            <>
              <p>招待 ID {result.data.invitationId}<br />有効期限 {formatLocalDateTime(result.data.expiresAt)}</p>
              <p>{shareValue ? 'URL はこの画面で一度だけ表示します。コピーして招待する本人に共有してください。招待先の確認済みメールアドレスでログインすると登録が完了します。' :
                '招待は発行済みです。URL を取得できなかった場合は、一覧でこの招待 ID を確認し、再発行してください。'}</p>
            </>
          )}
          {result?.kind === 'mailbox' && (
            <>
              {shareValue && <p>手動送付先 {result.data.email}<br />
                {result.data.expiresAt && <>有効期限 {formatLocalDateTime(result.data.expiresAt)}</>}
              </p>}
              <p>{shareValue ? 'コードはこの画面で一度だけ表示します。' :
                'コードは発行済みです。取得できなかった場合は、一覧から新しいコードを発行してください。'}</p>
            </>
          )}
          {shareValue && (
            <div className="user-dialog-field">
              <label htmlFor="invitation-share">{shareLabel}</label>
              <input id="invitation-share" readOnly value={shareValue} onFocus={event => event.currentTarget.select()} />
              <button type="button" className="theater-button" onClick={() => void copy()}>
                {shareLabel}をコピー
              </button>
              {copyStatus && <span role="status">{copyStatus}</span>}
            </div>
          )}
          {result?.kind === 'approval' && (
            <p role="status">{pending ? '紐付けが確定しました。利用権限の同期を待っています。' :
              result.status === 'Active' ? '承認が完了し、利用権限が反映されました。' :
                '紐付けは確定済みです。現在の利用状態はユーザー一覧で確認してください。'}</p>
          )}
        </div>
        {finish ? (
          <footer className="user-dialog__footer">
            <button type="button" className="theater-button" onClick={close}>
              {mustReload ? '閉じて一覧を確認' : '完了'}
            </button>
          </footer>
        ) : (
          <UserDialogFooter onClose={close} submitting={submitting} submittingLabel="処理中…"
            variant="submit" confirmDisabled={!retry && action.kind === 'approve' && !canApprove()}
            confirmLabel={pending ? '同期を再確認' : retry ? '同じ操作を再試行' : action.kind === 'approve' ? '承認する' : titles[action.kind]} />
        )}
      </form>
    </UserDialogShell>
  )
}
