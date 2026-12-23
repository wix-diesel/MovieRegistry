import Markdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import type { DocumentVersion } from '../../models/document'
import { parseApiDateTime } from '../../utils/apiDateTime'

const japanDateTime = new Intl.DateTimeFormat('ja-JP', {
  timeZone: 'Asia/Tokyo',
  dateStyle: 'long',
  timeStyle: 'medium',
})

function DocumentTime({ value }: { value: string }) {
  const date = parseApiDateTime(value)
  if (Number.isNaN(date.getTime())) return '—'
  return <time dateTime={date.toISOString()}>{japanDateTime.format(date)}（日本時間）</time>
}

export default function DocumentContent({ document }: { document: DocumentVersion }) {
  return (
    <>
      <dl className="document-metadata">
        <div><dt>公開日時</dt><dd><DocumentTime value={document.publishedAt} /></dd></div>
        <div><dt>施行日時</dt><dd><DocumentTime value={document.effectiveAt} /></dd></div>
        <div>
          <dt>取消状態</dt>
          <dd>{document.cancelledAt
            ? <>取消済み <DocumentTime value={document.cancelledAt} /></>
            : '取消なし'}</dd>
        </div>
      </dl>
      <section className="document-changes">
        <h2>変更点</h2>
        <p>{document.changes.trim() ? document.changes : '記載なし'}</p>
      </section>
      <div className="document-markdown">
        <Markdown skipHtml remarkPlugins={[remarkGfm]} components={{
          h1: ({ children }) => <h2>{children}</h2>,
          a: ({ href, children }) => href
            ? <a href={href} target="_blank" rel="noopener noreferrer">{children}</a>
            : <span>{children}</span>,
          img: ({ src, alt }) => src
            ? <img src={src} alt={alt ?? ''} loading="lazy" referrerPolicy="no-referrer" />
            : alt ? <span>{alt}</span> : null,
          table: ({ children }) => (
            <div className="document-table" role="region" aria-label="文書内の表" tabIndex={0}>
              <table>{children}</table>
            </div>
          ),
        }}>{document.body}</Markdown>
      </div>
    </>
  )
}
