import { useEffect } from 'react'
import { useParams } from 'react-router-dom'
import { DocumentView } from '../components/documents/DocumentView'
import { buildPageTitle } from '../config/appConfig'
import { documentKindLabels } from '../models/document'

const kinds = ['Terms', 'Privacy'] as const

export function DocumentVersionPage() {
  const { kind: kindParam, version: versionParam } = useParams()
  const kind = kinds.find(value => value.toLowerCase() === kindParam?.toLowerCase())
  const version = versionParam && /^\d+$/.test(versionParam) ? Number(versionParam) : 0
  const documentVersion = kind && version > 0 && version <= 2_147_483_647 ? { kind, version } : null
  const title = documentVersion ? `${documentKindLabels[documentVersion.kind]}（第${version}版）` : '文書'

  useEffect(() => {
    document.title = buildPageTitle(title)
  }, [title])

  return (
    <main className="theater-width document-page">
      <article className="theater-panel">
        <h1>{title}</h1>
        {documentVersion
          ? <DocumentView document={documentVersion} />
          : <p role="alert">指定された文書が見つかりません。</p>}
      </article>
    </main>
  )
}
