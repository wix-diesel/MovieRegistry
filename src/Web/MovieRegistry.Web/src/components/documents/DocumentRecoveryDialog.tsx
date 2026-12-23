import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react'
import type { RefObject } from 'react'
import { createPortal } from 'react-dom'
import { Link } from 'react-router-dom'
import { useAuth } from '../../auth/AuthProvider'
import { useDocumentAccess } from '../../auth/documentAccess'
import { invitationPath } from '../../auth/invitationToken'
import { documentKindLabels } from '../../models/document'
import type { ConfirmedDocumentAction, UserDocumentStatus } from '../../models/document'
import { recordCurrentUserDocumentActions } from '../../services/documentService'
import { ApiError } from '../../services/httpClient'
import { settingsDocumentPaths } from '../routing/returnPath'
import { DocumentActionForm } from './DocumentActionForm'
import { DocumentDialogButton } from './DocumentDialogButton'
import '../../styles/auth-page.css'
import '../../styles/document-view.css'

function ReconfirmationForm({ status }: { status: UserDocumentStatus }) {
  const { recheck, notifyOtherTabs } = useDocumentAccess()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const request = useRef<AbortController | null>(null)

  useEffect(() => () => request.current?.abort(), [])

  const submit = async (actions: ConfirmedDocumentAction[]) => {
    if (request.current || actions.length === 0) return
    const controller = new AbortController()
    const { signal } = controller
    request.current = controller
    setBusy(true)
    setError(null)
    try {
      await recordCurrentUserDocumentActions(actions, AbortSignal.any([signal, AbortSignal.timeout(10_000)]))
      signal.throwIfAborted()
      notifyOtherTabs()
      await recheck(true)
    } catch (failure) {
      if (signal.aborted) return
      const conflict = failure instanceof ApiError && failure.status === 409
      const next = await recheck(true)
      if (signal.aborted || next.kind !== 'ready') return
      const remaining = next.status.requiredActions
      if (remaining.length === 0) {
        notifyOtherTabs()
      } else {
        setError(conflict
          ? '必要な文書の版または操作が変わりました。表示された文書を確認してください。'
          : '送信結果を確認しました。未完了の文書を確認し、時間をおいて再試行してください。')
      }
    } finally {
      request.current = null
      if (!signal.aborted) setBusy(false)
    }
  }

  const required = status.documents.filter(document => status.requiredActions.some(action => action.kind === document.kind))
  return (
    <>
      {required.map(document => (
        <section className="document-changes" key={document.kind}>
          <h3>{documentKindLabels[document.kind]}の変更点</h3>
          {document.changes.map(change => (
            <div key={change.version}>
              <h4>第{change.version}版</h4>
              <p>{change.changes.trim() || '記載なし'}</p>
            </div>
          ))}
        </section>
      ))}
      {error && <p role="alert" className="status-error">{error}</p>}
      <DocumentActionForm requiredActions={status.requiredActions} submitLabel="確認を完了" busy={busy}
        onSubmit={actions => void submit(actions)} />
    </>
  )
}

export function DocumentRecoveryDialog({ returnFocus }: { returnFocus: RefObject<HTMLElement | null> }) {
  const { logout } = useAuth()
  const { state, hasDraft, recheck } = useDocumentAccess()
  const ref = useRef<HTMLDialogElement>(null)
  const titleId = useId()
  const [retrying, setRetrying] = useState(false)
  const status = state.kind === 'ready' ? state.status : null
  const required = status?.requiredActions ?? []
  const initial = required.length > 0 && required.every(action => action.version === 1)
  const suspended = state.kind === 'inactive' && ['Suspended', 'Deleted'].includes(state.registration)
  const title = state.kind === 'inactive'
    ? (suspended ? 'アカウントを利用できません' : '利用状況の確認が必要です')
    : required.length ? (initial ? '文書の初回確認が必要です' : '文書の再確認が必要です') : '文書の対応状況を確認'

  useLayoutEffect(() => {
    const dialog = ref.current
    const opener = returnFocus.current ?? document.activeElement
    dialog?.showModal()
    return () => {
      if (dialog?.open) dialog.close()
      if (opener instanceof HTMLElement && opener.isConnected) opener.focus({ preventScroll: true })
    }
  }, [returnFocus])

  const refresh = async () => {
    setRetrying(true)
    try {
      await recheck()
    } finally {
      setRetrying(false)
    }
  }

  const signOut = () => {
    if (hasDraft && !window.confirm('未保存の変更を破棄してログアウトしますか？')) return
    void logout()
  }

  return createPortal(
    <dialog ref={ref} className="theater-panel document-dialog" aria-labelledby={titleId}
      onCancel={event => event.preventDefault()}>
      <h2 id={titleId}>{title}</h2>
      <div className="document-dialog-content document-recovery-content">
        {(state.kind === 'checking' || (status && required.length === 0)) &&
          <p role="status">文書の対応状況を確認しています…</p>}
        {state.kind === 'unavailable' && (
          <p role="alert">文書の対応状況を確認できませんでした。時間をおいて再試行してください。</p>
        )}
        {suspended && <p role="alert">アカウントの利用が停止されています。管理者にお問い合わせください。</p>}
        {hasDraft && <p role="status">未保存の変更があります。確認が完了すると編集中の画面に戻ります。</p>}
        {status && required.length > 0 && <ReconfirmationForm status={status} />}
        <div className="auth-actions">
          {status ? status.documents.filter(document => !required.some(action => action.kind === document.kind))
            .map(document => <DocumentDialogButton key={document.kind} document={{ kind: document.kind, version: document.currentVersion }} />)
            : Object.entries(settingsDocumentPaths).map(([kind, path]) => (
              <Link key={path} className="theater-button" to={path} target={hasDraft ? '_blank' : undefined}
                rel={hasDraft ? 'noopener' : undefined}>{kind === 'Terms' ? documentKindLabels.Terms : documentKindLabels.Privacy}</Link>
            ))}
          {state.kind === 'inactive' && !suspended && (
            <>
              <Link className="theater-button" to="/registration-pending">利用状況を確認</Link>
              <Link className="theater-button" to={invitationPath}>招待を確認</Link>
            </>
          )}
          {state.kind !== 'checking' && (
            <button type="button" className="theater-button" disabled={retrying}
              onClick={() => void refresh()}>{state.kind === 'unavailable' ? '再試行' : '対応状況を再確認'}</button>
          )}
          <button type="button" className="theater-button" onClick={signOut}>ログアウト</button>
        </div>
      </div>
    </dialog>,
    document.body,
  )
}
