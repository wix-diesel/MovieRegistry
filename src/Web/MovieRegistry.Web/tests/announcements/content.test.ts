import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  announcementStorageKey, fetchAnnouncementArticle, fetchAnnouncementIndex, readAnnouncementIds,
  resolveArticleUrl, resolveContentBase, safeMarkdownUrl, writeAnnouncementIds,
} from '../../src/announcements/content'
import { filterAnnouncements, parseAnnouncementIndex, publishedAnnouncements, unreadAnnouncements } from '../../src/announcements/indexData'

const item = {
  id: '2026-12-06-001', title: '映画検索', publishedAt: '2026-12-06T09:00:00+09:00',
  category: 'feature', important: true, file: 'articles/2026-12-06-001.md',
}

afterEach(() => {
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
  vi.restoreAllMocks()
  localStorage.clear()
})

describe('announcement index', () => {
  it('fetches and validates JSON without credentials', async () => {
    const fetch = vi.fn().mockResolvedValue(Response.json([item]))
    vi.stubGlobal('fetch', fetch)
    const signal = new AbortController().signal
    expect(await fetchAnnouncementIndex(signal)).toEqual([item])
    expect(fetch).toHaveBeenCalledWith(expect.objectContaining({ pathname: '/announcement-content/index.json' }), {
      credentials: 'omit', redirect: 'error', referrerPolicy: 'no-referrer', signal, headers: { Accept: 'application/json' },
    })
  })

  it('uses the container delivery URL with Firebase fixed at build time', async () => {
    vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'ui.example.test')
    vi.stubEnv('VITE_ANNOUNCEMENTS_BASE_URL', '/announcement-content')
    const url = 'https://deploymentfixture.blob.core.windows.net/announcements'
    window.movieRegistryAnnouncementsBaseUrl = url
    try {
      vi.resetModules()
      const content = await import('../../src/announcements/content')
      expect(content.announcementsBase).toBe(url)
    } finally {
      delete window.movieRegistryAnnouncementsBaseUrl
    }
  })

  it('reports invalid JSON and HTTP failures', async () => {
    const fetch = vi.fn().mockResolvedValueOnce(new Response('broken')).mockResolvedValueOnce(new Response('', { status: 503 }))
    vi.stubGlobal('fetch', fetch)
    const signal = new AbortController().signal
    await expect(fetchAnnouncementIndex(signal)).rejects.toThrow()
    await expect(fetchAnnouncementIndex(signal)).rejects.toMatchObject({ status: 503 })
  })

  it.each([
    null, {}, [item, item], [{ ...item, id: 'bad/id' }], [{ ...item, title: '' }],
    [{ ...item, publishedAt: '2026-02-30T09:00Z' }], [{ ...item, publishedAt: '2026-12-06T09:00' }],
    [{ ...item, important: 'true' }], [{ ...item, category: null }], [{ ...item, summary: [] }],
    [{ ...item, file: null }],
  ])('rejects invalid index %j', value => {
    expect(() => parseAnnouncementIndex(value)).toThrow()
  })

  it('sorts by publication time, excludes future items and filters categories', () => {
    const items = parseAnnouncementIndex([
      { ...item, id: 'older', publishedAt: '2026-12-05T09:00Z', category: 'new-category' },
      { ...item, id: 'future', publishedAt: '2026-12-06T09:00Z' },
      item,
    ])
    const published = publishedAnnouncements(items, Date.parse('2026-12-06T00:00Z'))
    expect(published.map(value => value.id)).toEqual([item.id, 'older'])
    expect(filterAnnouncements(published, 'general').map(value => value.id)).toEqual(['older'])
    expect(unreadAnnouncements(published, new Set([item.id]))).toBe(1)
  })
})

describe('article URLs', () => {
  const base = resolveContentBase('https://test.blob.core.windows.net/announcements', 'http://localhost')
  const source = resolveArticleUrl(item.file, base)

  it.each(['//test/a.md', 'https://test/a.md', '/articles/a.md', 'articles/../a.md', 'articles/%2Fa.md',
    'articles\\a.md', 'articles/a.md?query', 'articles/a.md#section', 'articles/a.md\n'])('rejects the file path %s', path => {
    expect(() => resolveArticleUrl(path, base)).toThrow()
  })

  it('resolves only the configured HTTPS origin and articles path', () => {
    expect(source.href).toBe('https://test.blob.core.windows.net/announcements/articles/2026-12-06-001.md')
    expect(() => resolveContentBase('http://test.blob.core.windows.net/announcements', 'https://localhost')).toThrow()
  })

  it('reports an HTML fallback as missing instead of treating it as an article', async () => {
    const fetch = vi.fn().mockResolvedValue(new Response('<html/>', { headers: { 'Content-Type': 'text/html' } }))
    vi.stubGlobal('fetch', fetch)
    await expect(fetchAnnouncementArticle(item.file, new AbortController().signal)).rejects.toMatchObject({ status: 404 })
    expect(fetch.mock.calls[0][1]).toMatchObject({ credentials: 'omit', redirect: 'error' })
  })

  it.each(['javascript:alert(1)', 'java\tscript:alert(1)', 'data:text/html,bad', '//example.com/test', '\\example.com'])('rejects dangerous link %s', url => {
    expect(safeMarkdownUrl(url, source, false)).toBe('')
  })

  it('permits HTTPS links and limits images to the configured media directory', () => {
    expect(safeMarkdownUrl('https://example.com/a', source, false)).toBe('https://example.com/a')
    expect(safeMarkdownUrl('media/cover.png', source, true)).toBe(base.href + 'articles/media/cover.png')
    for (const url of ['../media/cover.png', 'media/cover.svg', 'media/cover.png?track', 'https://example.com/cover.png']) {
      expect(safeMarkdownUrl(url, source, true)).toBe('')
    }
  })
})

describe('read status', () => {
  it('restores IDs by user and recovers from corrupt data', () => {
    const a = announcementStorageKey('first')
    const b = announcementStorageKey('second')
    writeAnnouncementIds(a, new Set([item.id]))
    expect(readAnnouncementIds(a)).toEqual(new Set([item.id]))
    expect(readAnnouncementIds(b)).toEqual(new Set())
    for (const invalid of ['{broken', '{}', '[1]']) {
      localStorage.setItem(a, invalid)
      expect(readAnnouncementIds(a)).toEqual(new Set())
    }
  })

  it('tolerates storage access failures', () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('denied') })
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('denied') })
    const key = announcementStorageKey('first')
    expect(readAnnouncementIds(key)).toEqual(new Set())
    expect(() => writeAnnouncementIds(key, new Set([item.id]))).not.toThrow()
  })
})
