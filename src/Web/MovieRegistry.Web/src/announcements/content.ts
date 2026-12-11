import { isArticlePath, parseAnnouncementIndex } from './indexData'

const localBase = '/announcement-content'
const runtimeBase = typeof window !== 'undefined' ? window.movieRegistryAnnouncementsBaseUrl : undefined
const configuredBase = runtimeBase ?? import.meta.env.VITE_ANNOUNCEMENTS_BASE_URL
export const announcementsBase = configuredBase?.trim() || (import.meta.env.DEV ? localBase : null)

export function resolveContentBase(value: string, origin: string): URL {
  if (value === localBase || value === localBase + '/') return new URL(localBase + '/', origin)
  const base = new URL(value)
  if (base.protocol !== 'https:' || base.username || base.password || base.search || base.hash) {
    throw new Error('お知らせ配信先の URL が不正です。')
  }
  base.pathname = base.pathname.replace(/\/+$/, '') + '/'
  return base
}

function getContentBase(): URL {
  if (!announcementsBase) throw new Error('お知らせの配信先が設定されていません。')
  return resolveContentBase(announcementsBase, window.location.origin)
}

export function resolveArticleUrl(file: string, base: URL): URL {
  if (!isArticlePath(file)) throw new Error('お知らせ本文のパスが不正です。')
  const article = new URL(file, base)
  if (article.origin !== base.origin || !article.pathname.startsWith(base.pathname + 'articles/')) {
    throw new Error('お知らせ本文の配信先が不正です。')
  }
  return article
}

export class AnnouncementHttpError extends Error {
  readonly status: number

  constructor(status: number) {
    super('お知らせの取得に失敗しました (HTTP ' + status + ')。')
    this.status = status
  }
}

async function fetchContent(url: URL, accept: string, signal: AbortSignal): Promise<Response> {
  const response = await fetch(url, {
    signal,
    credentials: 'omit',
    redirect: 'error',
    referrerPolicy: 'no-referrer',
    headers: { Accept: accept },
  })
  if (!response.ok) throw new AnnouncementHttpError(response.status)
  return response
}

export async function fetchAnnouncementIndex(signal: AbortSignal) {
  const response = await fetchContent(new URL('index.json', getContentBase()), 'application/json', signal)
  const data: unknown = await response.json()
  return parseAnnouncementIndex(data)
}

export async function fetchAnnouncementArticle(file: string, signal: AbortSignal) {
  const source = resolveArticleUrl(file, getContentBase())
  const response = await fetchContent(source, 'text/markdown, text/plain', signal)
  if (response.headers.get('content-type')?.includes('text/html')) throw new AnnouncementHttpError(404)
  return { body: await response.text(), source }
}

export const announcementStorageKey = (userId: string) =>
  'movie-registry:announcements:read:v1:' + encodeURIComponent(announcementsBase ?? '') + ':' + encodeURIComponent(userId)

export function readAnnouncementIds(key: string): Set<string> {
  try {
    const stored: unknown = JSON.parse(window.localStorage.getItem(key) ?? '[]')
    return Array.isArray(stored) && stored.every((value: unknown) => typeof value === 'string')
      ? new Set<string>(stored) : new Set()
  } catch {
    return new Set()
  }
}

export function writeAnnouncementIds(key: string, ids: ReadonlySet<string>): void {
  try {
    window.localStorage.setItem(key, JSON.stringify([...ids]))
  } catch {
    // Keep the session state when browser storage is unavailable.
  }
}

export function safeMarkdownUrl(value: string, source: URL, image: boolean): string {
  if (!value || value.startsWith('//') || value.includes('\\') || [...value].some(character => character <= ' ' || character === '\x7f')) return ''
  try {
    const resolved = new URL(value, source)
    if (resolved.protocol !== 'https:' && resolved.protocol !== 'http:') return ''
    if (resolved.username || resolved.password) return ''
    if (image && (resolved.origin !== source.origin
      || !resolved.pathname.startsWith(new URL('media/', source).pathname)
      || /%/.test(resolved.pathname) || resolved.search || resolved.hash
      || !/\.(?:png|jpe?g|webp|gif|avif)$/i.test(resolved.pathname))) return ''
    return resolved.href
  } catch {
    return ''
  }
}
