import { httpClient } from './httpClient'

export interface GenreOption {
  id: number
  name: string
}

const toGenreOption = (raw: Record<string, unknown>): GenreOption | null => {
  const id = Number(raw.id ?? 0)
  const name = typeof raw.name === 'string' ? raw.name.trim() : ''
  if (!Number.isFinite(id) || id <= 0 || !name) {
    return null
  }
  return { id, name }
}

// ジャンルを検索する（query 省略時は全件取得）
export const searchGenres = async (query?: string): Promise<GenreOption[]> => {
  const params = query?.trim()
    ? `?query=${encodeURIComponent(query.trim())}`
    : ''
  const data = await httpClient.get<Record<string, unknown>[]>(
    `/genres/search${params}`,
    true,
  )

  if (!Array.isArray(data)) {
    return []
  }

  return data
    .map(toGenreOption)
    .filter((item): item is GenreOption => item !== null)
}

// 未登録のジャンル名を一括作成する（既存名は既存レコードが返る）
export const createGenresBulk = async (
  names: string[],
): Promise<GenreOption[]> => {
  const data = await httpClient.post<Record<string, unknown>[]>(
    '/genres/bulk',
    names,
    true,
  )

  if (!Array.isArray(data)) {
    return []
  }

  return data
    .map(toGenreOption)
    .filter((item): item is GenreOption => item !== null)
}
