import { lazy, Suspense, useEffect, useState } from 'react'
import type { DocumentReference, DocumentVersion } from '../../models/document'
import { getDocumentVersion } from '../../services/documentService'
import { ApiError } from '../../services/httpClient'
import '../../styles/document-view.css'

const DocumentContent = lazy(() => import('./DocumentContent'))

function LoadedDocument({ document }: { document: DocumentVersion }) {
  return (
    <Suspense fallback={<p role="status">文書を表示しています…</p>}>
      <DocumentContent document={document} />
    </Suspense>
  )
}

type DocumentLoad =
  | { status: 'loading' | 'missing' | 'error' }
  | { status: 'ready'; document: DocumentVersion }

function DocumentLoader({ kind, version }: DocumentReference) {
  const [state, setState] = useState<DocumentLoad>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(10_000)])
    void getDocumentVersion(kind, version, signal).then(document => {
      signal.throwIfAborted()
      setState({ status: 'ready', document })
    }).catch((error: unknown) => {
      if (controller.signal.aborted) return
      setState({ status: error instanceof ApiError && error.status === 404 ? 'missing' : 'error' })
    })
    return () => controller.abort()
  }, [attempt, kind, version])

  if (state.status === 'ready') return <LoadedDocument document={state.document} />
  if (state.status === 'loading') return <p role="status">文書を読み込んでいます…</p>

  return (
    <div>
      <p role="alert">{state.status === 'missing'
        ? '指定された版の文書は公開されていないか、存在しません。'
        : '文書を読み込めませんでした。'}</p>
      <button type="button" className="theater-button" onClick={() => {
        setState({ status: 'loading' })
        setAttempt(previous => previous + 1)
      }}>再読み込み</button>
    </div>
  )
}

export function DocumentView({ document }: { document: DocumentReference | DocumentVersion }) {
  if ('body' in document) return <LoadedDocument document={document} />
  const { kind, version } = document
  return <DocumentLoader key={`${kind}:${version}`} kind={kind} version={version} />
}
