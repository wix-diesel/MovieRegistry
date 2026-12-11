export const categoryLabels = {
  feature: '新機能',
  maintenance: 'メンテナンス',
  bugfix: '不具合修正',
  general: 'その他',
} as const

export type AnnouncementCategory = keyof typeof categoryLabels

export interface Announcement {
  id: string
  title: string
  publishedAt: string
  category: AnnouncementCategory
  important: boolean
  summary?: string
  file: string
}

const idPattern = /^[a-z0-9][a-z0-9_-]{0,99}$/i
const filePattern = /^articles\/[a-z0-9][a-z0-9_-]{0,99}\.md$/i
const isoDate = /^(\d{4}-\d{2}-\d{2})T(?:[01]\d|2[0-3]):[0-5]\d(?::[0-5]\d(?:\.\d+)?)?(?:Z|[+-](?:[01]\d|2[0-3]):[0-5]\d)$/

export function isArticlePath(value: unknown): value is string {
  return typeof value === 'string' && value === value.trim() && value.startsWith('articles/') && filePattern.test(value)
}

function isPublishedDate(value: unknown): value is string {
  if (typeof value !== 'string' || value !== value.trim()) return false
  const date = isoDate.exec(value)
  if (!date || !Number.isFinite(Date.parse(value))) return false
  const midnight = new Date(date[1] + 'T00:00:00Z')
  return Number.isFinite(midnight.getTime()) && midnight.toISOString().startsWith(date[1])
}

export function parseAnnouncementIndex(input: unknown): Announcement[] {
  if (!Array.isArray(input)) throw new Error('お知らせインデックスは配列で指定してください。')

  const ids = new Set<string>()
  return input.map((entry: unknown, index) => {
    const position = 'お知らせ #' + (index + 1)
    if (typeof entry !== 'object' || entry === null || Array.isArray(entry)) {
      throw new Error(position + ' の形式が不正です。')
    }
    const { id, title, publishedAt, category, important, summary, file } = entry as Record<string, unknown>
    if (typeof id !== 'string' || id !== id.trim() || !idPattern.test(id) || ids.has(id)
      || typeof title !== 'string' || !title.trim()
      || !isPublishedDate(publishedAt)
      || typeof category !== 'string' || !category.trim()
      || typeof important !== 'boolean'
      || (summary !== undefined && typeof summary !== 'string')
      || !isArticlePath(file)) {
      throw new Error(position + ' の項目が不正か、ID が重複しています。')
    }
    ids.add(id)
    return {
      id, title, publishedAt, important, summary, file,
      category: Object.hasOwn(categoryLabels, category) ? category as AnnouncementCategory : 'general',
    }
  })
}

export function publishedAnnouncements(items: readonly Announcement[], now: number): Announcement[] {
  return items.filter(item => Date.parse(item.publishedAt) <= now)
    .sort((left, right) => Date.parse(right.publishedAt) - Date.parse(left.publishedAt) || left.id.localeCompare(right.id))
}

export function filterAnnouncements(items: readonly Announcement[], category: AnnouncementCategory | 'all') {
  return category === 'all' ? items : items.filter(item => item.category === category)
}

export const unreadAnnouncements = (items: readonly Announcement[], read: ReadonlySet<string>) =>
  items.filter(item => !read.has(item.id)).length
