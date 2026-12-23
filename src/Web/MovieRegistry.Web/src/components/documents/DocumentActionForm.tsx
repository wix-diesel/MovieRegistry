import { useEffect, useId, useRef, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import { documentKindLabels } from '../../models/document'
import type { ConfirmedDocumentAction, DocumentVersion, RequiredDocumentAction } from '../../models/document'
import { getDocumentVersion } from '../../services/documentService'
import { DocumentDialogButton } from './DocumentDialogButton'

const actionLabels = {
  Terms: '利用規約に同意します',
  Privacy: 'プライバシーポリシーを確認しました',
}

type DocumentLoad =
  | { status: 'loading' | 'error' }
  | { status: 'ready'; documents: DocumentVersion[] }

interface DocumentActionFormProps {
  requiredActions: readonly RequiredDocumentAction[]
  children?: ReactNode
  busy: boolean
  submitLabel: string
  onSubmit: (actions: ConfirmedDocumentAction[]) => void
}

/** 指定された版を表示し、本人が明示的に確認した操作を呼び出し元へ渡す。 */
export function DocumentActionForm(props: DocumentActionFormProps) {
  const key = props.requiredActions.map(({ kind, version, action }) => `${kind}:${version}:${action}`).sort().join(',')
  return <DocumentActionFormContent key={key} {...props} />
}

function DocumentActionFormContent({ requiredActions, children, busy, submitLabel, onSubmit }: DocumentActionFormProps) {
  const [actions] = useState(() => [...requiredActions])
  const [load, setLoad] = useState<DocumentLoad>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [confirmed, setConfirmed] = useState(false)
  const [showError, setShowError] = useState(false)
  const checkbox = useRef<HTMLInputElement>(null)
  const errorId = useId()
  const hasActions = actions.length > 0

  useEffect(() => {
    if (!actions.length) return
    const controller = new AbortController()
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(10_000)])
    void Promise.all(actions.map(async ({ kind, version }) => {
      const document = await getDocumentVersion(kind, version, signal)
      if (document.kind !== kind || document.version !== version || document.cancelledAt !== null) {
        throw new Error('指定された版の文書を利用できません。')
      }
      return document
    })).then(documents => {
      signal.throwIfAborted()
      setLoad({ status: 'ready', documents })
    }).catch(() => {
      if (!controller.signal.aborted) setLoad({ status: 'error' })
    })
    return () => controller.abort()
  }, [actions, attempt])

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (busy || (hasActions && load.status !== 'ready')) return
    if (hasActions && !confirmed) {
      setShowError(true)
      checkbox.current?.focus()
      return
    }
    onSubmit(actions.map(action => ({ ...action, confirmed: true })))
  }

  return (
    <form className="registration-form" onSubmit={submit} aria-busy={busy}>
      {children}
      {hasActions && (
        <div className="registration-document">
          {load.status === 'loading' && <p role="status">文書を読み込んでいます…</p>}
          {load.status === 'error' && (
            <>
              <p role="alert">文書を読み込めませんでした。</p>
              <button type="button" className="theater-button" disabled={busy} onClick={() => {
                setLoad({ status: 'loading' })
                setAttempt(previous => previous + 1)
              }}>文書を再読み込み</button>
            </>
          )}
          {load.status === 'ready' && load.documents.map(document =>
            <DocumentDialogButton key={document.kind} document={document} disabled={busy} />)}
          <label className="registration-document-confirmation">
            <input ref={checkbox} type="checkbox" disabled={busy || load.status !== 'ready'} checked={confirmed}
              aria-invalid={showError || undefined} aria-describedby={showError ? errorId : undefined}
              onChange={event => {
                setConfirmed(event.target.checked)
                setShowError(false)
              }} />
            {actions.length === 2 ? '利用規約に同意し、プライバシーポリシーを確認しました' : actionLabels[actions[0].kind]}
          </label>
          {showError && <p id={errorId} className="status-error" role="alert">
            {actions.length === 2 ? '両方の文書' : documentKindLabels[actions[0].kind]}を確認し、チェックを入れてください。
          </p>}
        </div>
      )}
      <button type="submit" className="theater-button" disabled={busy || (hasActions && load.status !== 'ready')}>
        {submitLabel}
      </button>
    </form>
  )
}
