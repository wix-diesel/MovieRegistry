import { httpClient } from './httpClient'
import type { TagItem, TagKind } from '../models/tag'

const kindToQueryValue = (kind: TagKind): string => kind.toLowerCase()

const toTagItem = (raw: Record<string, unknown>): TagItem | null => {
  const id = Number(raw.id ?? 0)
  const name = typeof raw.name === 'string' ? raw.name : ''
  const kind = typeof raw.kind === 'string' ? (raw.kind as TagKind) : 'Movie'
  const assignmentCount = Number(raw.assignmentCount ?? 0)
  if (!Number.isFinite(id) || id <= 0 || !name) {
    return null
  }
  return { id, name, kind, assignmentCount: Number.isFinite(assignmentCount) ? assignmentCount : 0 }
}

// 指定した種別のタグを一覧取得する
export const fetchTags = async (kind: TagKind): Promise<TagItem[]> => {
  const data = await httpClient.get<Record<string, unknown>[]>(
    `/tags?kind=${kindToQueryValue(kind)}`,
  )

  if (!Array.isArray(data)) {
    return []
  }

  return data.map(toTagItem).filter((item): item is TagItem => item !== null)
}

// 指定した ID のタグを 1 件取得する
export const fetchTag = async (id: number): Promise<TagItem> => {
  const raw = await httpClient.get<Record<string, unknown>>(`/tags/${id}`)
  const item = toTagItem(raw)
  if (!item) {
    throw new Error('タグの取得に失敗しました。')
  }
  return item
}

// 指定した種別で新しいタグを追加する
export const createTag = async (name: string, kind: TagKind): Promise<TagItem> => {
  const raw = await httpClient.post<Record<string, unknown>>(
    `/tags?kind=${kindToQueryValue(kind)}`,
    name,
  )
  const item = toTagItem(raw)
  if (!item) {
    throw new Error('タグの作成に失敗しました。')
  }
  return item
}

// 複数のタグを指定した種別で一括追加する（既存の同名タグは既存レコードが返る）
export const createTagsBulk = async (names: string[], kind: TagKind): Promise<TagItem[]> => {
  const data = await httpClient.post<Record<string, unknown>[]>(
    `/tags/bulk?kind=${kindToQueryValue(kind)}`,
    names,
  )

  if (!Array.isArray(data)) {
    return []
  }

  return data.map(toTagItem).filter((item): item is TagItem => item !== null)
}

// タグの名称を変更する（種別は変更できない）
export const updateTag = async (id: number, name: string): Promise<TagItem> => {
  const raw = await httpClient.put<Record<string, unknown>>(`/tags/${id}`, name)
  const item = toTagItem(raw)
  if (!item) {
    throw new Error('タグの更新に失敗しました。')
  }
  return item
}

// タグを削除する（割り当ても解除される）
export const deleteTag = async (id: number): Promise<void> => {
  await httpClient.delete<void>(`/tags/${id}`)
}
