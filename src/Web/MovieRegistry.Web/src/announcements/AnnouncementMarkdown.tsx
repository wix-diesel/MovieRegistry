import Markdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import { safeMarkdownUrl } from './content'

export default function AnnouncementMarkdown({ body, source }: { body: string; source: URL }) {
  return (
    <div className="announcement-markdown">
      <Markdown
        skipHtml
        remarkPlugins={[remarkGfm]}
        urlTransform={(url, key) => safeMarkdownUrl(url, source, key === 'src')}
        components={{
          h1: ({ children }) => <h2>{children}</h2>,
          a: ({ href, children }) => href
            ? <a href={href} target="_blank" rel="noopener noreferrer">{children}</a>
            : <span>{children}</span>,
          img: ({ src, alt }) => src
            ? <img src={src} alt={alt ?? ''} loading="lazy" referrerPolicy="no-referrer" />
            : alt ? <span>{alt}</span> : null,
          table: ({ children }) => (
            <div className="announcement-table" role="region" aria-label="お知らせの表" tabIndex={0}>
              <table>{children}</table>
            </div>
          ),
        }}
      >{body}</Markdown>
    </div>
  )
}
