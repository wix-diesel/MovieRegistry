import { useEffect, useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { DocumentTime } from '../components/documents/DocumentTime'
import { DocumentView } from '../components/documents/DocumentView'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import { documentKindLabels } from '../models/document'
import type { DocumentKind, UserDocumentStatus } from '../models/document'
import { getCurrentUserDocumentStatus } from '../services/documentService'

type UserDocument = UserDocumentStatus['documents'][number]
type DocumentStatusLoad =
  | { status: 'loading' | 'error' }
  | { status: 'ready'; document: UserDocument }

function DocumentHistory({ document }: { document: UserDocument }) {
  const { kind, lastAction, initialExemptionVersion } = document
  const action = kind === 'Terms' ? '同意' : '確認'
  return (
    <section className="theater-panel settings-stack" aria-labelledby="document-history">
      <h2 id="document-history">{action}履歴</h2>
      {lastAction ? (
        <p>最終{action}：第{lastAction.version}版 <DocumentTime value={lastAction.actedAt} /></p>
      ) : initialExemptionVersion !== null ? (
        <p>初版免除：第{initialExemptionVersion}版への{action}は免除されています。</p>
      ) : (
        <p>{action}履歴はありません。</p>
      )}
    </section>
  )
}

function CurrentDocument({ kind }: { kind: DocumentKind }) {
  const [state, setState] = useState<DocumentStatusLoad>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(10_000)])
    void getCurrentUserDocumentStatus(signal).then(status => {
      signal.throwIfAborted()
      const document = status.documents.find(document => document.kind === kind)
      setState(document ? { status: 'ready', document } : { status: 'error' })
    }).catch(() => {
      if (!controller.signal.aborted) setState({ status: 'error' })
    })
    return () => controller.abort()
  }, [attempt, kind])

  if (state.status === 'loading') return <p role="status">文書の対応状況を読み込んでいます…</p>
  if (state.status !== 'ready') return (
    <section className="theater-panel settings-stack">
      <p role="alert">文書の対応状況を読み込めませんでした。</p>
      <div>
        <button type="button" className="theater-button" onClick={() => {
          setState({ status: 'loading' })
          setAttempt(previous => previous + 1)
        }}>再読み込み</button>
      </div>
    </section>
  )

  const { document } = state
  return (
    <>
      <DocumentHistory document={document} />
      <article className="theater-panel" aria-labelledby="current-document-version">
        <h2 id="current-document-version">現行版（第{document.currentVersion}版）</h2>
        <DocumentView document={{ kind, version: document.currentVersion }} />
      </article>
    </>
  )
}

export function SettingsDocumentPage({ kind }: { kind: DocumentKind }) {
  const location = useLocation()
  const navigate = useNavigate()
  const backLink = (
    <Link className="theater-button" to="/settings#settings-documents" onClick={event => {
      if (location.state?.from === '/settings' && event.button === 0 &&
          !event.metaKey && !event.ctrlKey && !event.altKey && !event.shiftKey) {
        event.preventDefault()
        void navigate(-1)
      }
    }}>設定に戻る</Link>
  )

  return (
    <SettingsLayout title={documentKindLabels[kind]} narrow actions={backLink}>
      <CurrentDocument key={kind} kind={kind} />
    </SettingsLayout>
  )
}
