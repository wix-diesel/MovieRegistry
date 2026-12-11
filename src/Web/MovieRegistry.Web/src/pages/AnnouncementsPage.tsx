import { lazy, Suspense, useEffect, useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { useAnnouncements } from '../announcements/AnnouncementProvider'
import { AnnouncementHttpError, fetchAnnouncementArticle } from '../announcements/content'
import { categoryLabels, filterAnnouncements } from '../announcements/indexData'
import type { Announcement, AnnouncementCategory } from '../announcements/indexData'
import { SettingsLayout } from '../components/settings/SettingsLayout'
import '../styles/announcements-page.css'

const AnnouncementMarkdown = lazy(() => import('../announcements/AnnouncementMarkdown'))
const formatDate = new Intl.DateTimeFormat('ja-JP', {
  dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Tokyo',
})

const options: ReadonlyArray<{ value: AnnouncementCategory | 'all'; label: string }> = [
  { value: 'all', label: 'すべて' },
  { value: 'feature', label: categoryLabels.feature },
  { value: 'maintenance', label: categoryLabels.maintenance },
  { value: 'bugfix', label: categoryLabels.bugfix },
  { value: 'general', label: categoryLabels.general },
]

function categoryQuery(value: string | null): string {
  return options.some(option => option.value !== 'all' && option.value === value)
    ? '?' + new URLSearchParams({ category: value ?? '' }) : ''
}

function AnnouncementMetadata({ article, unread }: { article: Announcement; unread?: boolean }) {
  return (
    <div className="announcement-meta">
      <time dateTime={article.publishedAt}>{formatDate.format(Date.parse(article.publishedAt))}</time>
      <span className="settings-chip">{categoryLabels[article.category]}</span>
      {article.important && <span className="settings-chip announcement-important">重要</span>}
      {unread && <span className="settings-chip announcement-unread">未読</span>}
    </div>
  )
}

function AnnouncementError({ message, retry }: { message: string; retry?: () => void }) {
  return (
    <div role="alert" className="theater-panel settings-stack settings-error">
      <p>{message}</p>
      {retry && <div><button type="button" className="theater-button" onClick={retry}>再読み込み</button></div>}
    </div>
  )
}

export function AnnouncementsPage() {
  const [params, setParams] = useSearchParams()
  const { index, published, read, refresh } = useAnnouncements()
  const selected = options.find(option => option.value === params.get('category'))?.value ?? 'all'
  const matching = filterAnnouncements(published, selected)
  const featured = published.find(article => article.important)

  return (
    <SettingsLayout title="お知らせ" description="Movie Registry の機能更新やメンテナンス予定を確認できます。"
      activeKey="announcements" breadcrumbRoot={{ label: 'トップ', to: '/top' }} breadcrumbs={[]} narrow>
      {index.status === 'loading' && <p role="status">お知らせを読み込んでいます…</p>}
      {index.status === 'disabled' && <p>お知らせの配信先が設定されていません。</p>}
      {index.status === 'error' && <AnnouncementError message="お知らせを読み込めませんでした。" retry={() => refresh(true)} />}
      {index.status === 'ready' && <>
        {featured && <section className="theater-panel settings-stack" aria-labelledby="announcement-featured">
          <div className="settings-panel-heading">
            <h2 id="announcement-featured">注目のお知らせ</h2>
            <span className="settings-chip announcement-important">重要</span>
          </div>
          <div className="settings-stack announcement-featured-copy">
            <h3>{featured.title}</h3>
            {featured.summary && <p className="settings-help">{featured.summary}</p>}
          </div>
          <div>
            <Link className="theater-button theater-button-primary" to={'/announcements/' + featured.id + categoryQuery(selected)}>
              お知らせを読む<span className="material-symbols-outlined" aria-hidden="true">arrow_forward</span>
            </Link>
          </div>
        </section>}
        <section className="theater-panel settings-stack" aria-labelledby="announcement-latest">
          <div className="settings-panel-heading">
            <h2 id="announcement-latest">最新のお知らせ</h2>
            <span role="status" className="settings-help">{matching.length}件</span>
          </div>
          {published.length > 0 && <div className="announcement-filters" role="group" aria-label="カテゴリ">
            {options.map(({ value, label }) => (
              <button type="button" className="theater-button" key={value} aria-pressed={selected === value}
                onClick={() => setParams(value === 'all' ? {} : { category: value }, { preventScrollReset: true })}>
                {label}
              </button>
            ))}
          </div>}
          {matching.length === 0 ? (
            <p className="settings-help">{published.length ? 'このカテゴリのお知らせはありません。' : 'お知らせはありません。'}</p>
          ) : (
            <ul className="announcement-list">
              {matching.map(article => (
                <li key={article.id}>
                  <Link className="announcement-row" to={'/announcements/' + article.id + categoryQuery(selected)}>
                    <AnnouncementMetadata article={article} unread={!read.has(article.id)} />
                    <strong>{article.title}</strong>
                    {article.summary && <p className="settings-help">{article.summary}</p>}
                    <span className="announcement-arrow material-symbols-outlined" aria-hidden="true">chevron_right</span>
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </section>
      </>}
    </SettingsLayout>
  )
}

type ArticleState =
  | { status: 'loading' | 'missing' | 'error' }
  | { status: 'ready'; body: string; source: URL }

function AnnouncementBody({ article }: { article: Announcement }) {
  const { markRead } = useAnnouncements()
  const [state, setState] = useState<ArticleState>({ status: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const { id, file } = article

  useEffect(() => {
    const controller = new AbortController()
    void fetchAnnouncementArticle(file, controller.signal).then(content => {
      if (controller.signal.aborted) return
      setState({ status: 'ready', ...content })
      markRead(id)
    }).catch((error: unknown) => {
      if (controller.signal.aborted) return
      setState({ status: error instanceof AnnouncementHttpError && error.status === 404 ? 'missing' : 'error' })
    })
    return () => controller.abort()
  }, [attempt, file, id, markRead])

  if (state.status === 'loading') return <p role="status">本文を読み込んでいます…</p>
  if (state.status === 'missing') return <AnnouncementError message="お知らせの本文が見つかりません。" />
  if (state.status === 'error') return <AnnouncementError message="お知らせの本文を読み込めませんでした。" retry={() => {
    setState({ status: 'loading' })
    setAttempt(previous => previous + 1)
  }} />
  if (state.status !== 'ready') return null

  return (
    <Suspense fallback={<p role="status">本文を表示しています…</p>}>
      <AnnouncementMarkdown body={state.body} source={state.source} />
    </Suspense>
  )
}

export function AnnouncementDetailPage() {
  const { id } = useParams()
  const [params] = useSearchParams()
  const { index, published, refresh } = useAnnouncements()
  const article = published.find(item => item.id === id)
  const listUrl = '/announcements' + categoryQuery(params.get('category'))

  return (
    <SettingsLayout title={article?.title ?? 'お知らせ詳細'} activeKey="announcements" narrow
      breadcrumbRoot={{ label: 'トップ', to: '/top' }} breadcrumbs={[{ label: 'お知らせ', to: listUrl }]}>
      {index.status === 'loading' && <p role="status">お知らせを読み込んでいます…</p>}
      {index.status === 'disabled' && <p>お知らせの配信先が設定されていません。</p>}
      {index.status === 'error' && <AnnouncementError message="お知らせを読み込めませんでした。" retry={() => refresh(true)} />}
      {index.status === 'ready' && (article ? (
        <article className="theater-panel settings-stack">
          <AnnouncementMetadata article={article} />
          <AnnouncementBody key={article.id + ':' + article.file} article={article} />
        </article>
      ) : <AnnouncementError message="お知らせが見つかりません。" />)}
      <div><Link className="theater-button" to={listUrl}>お知らせ一覧へ</Link></div>
    </SettingsLayout>
  )
}
