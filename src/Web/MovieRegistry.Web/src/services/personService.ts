import type {
  PersonListItem,
  PersonListPageResult,
  PersonListQuery,
  PersonSearchCandidate,
  PersonSummary,
  PersonsList,
} from '../models/person'
import type {
  PersonCreateRequest,
  PersonDetail,
  PersonImage,
  PersonMovieCredits,
  PersonTagRef,
  PersonUpdateRequest,
  UpsertUserPersonReview,
  UserPersonReview,
} from '../models/personDetail'
import { toExternalLinks } from '../utils/externalLinks'
import { ApiError, httpClient } from './httpClient'

const toImagePath = (image: Record<string, unknown>): string | null => {
  if (typeof image.path === 'string') {
    return image.path
  }

  if (typeof image.url === 'string') {
    return image.url
  }

  return null
}

const toPersonTagRefs = (value: unknown): PersonTagRef[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const tag = raw as Record<string, unknown>
      const id = Number(tag.id ?? 0)
      const name = typeof tag.name === 'string' ? tag.name.trim() : ''
      if (!Number.isFinite(id) || id <= 0 || !name) {
        return null
      }

      return { id, name } satisfies PersonTagRef
    })
    .filter((item): item is PersonTagRef => item !== null)
}

const toPersonDetail = (detail: Record<string, unknown>): PersonDetail => ({
  id: Number(detail.id ?? 0),
  name: String(detail.name ?? ''),
  englishName:
    typeof detail.englishName === 'string' ? detail.englishName : null,
  gender: typeof detail.gender === 'string' ? detail.gender : null,
  birthday: typeof detail.birthday === 'string' ? detail.birthday : null,
  deathDate: typeof detail.deathDate === 'string' ? detail.deathDate : null,
  biography: String(detail.biography ?? ''),
  primaryImageUrl:
    Array.isArray(detail.imageUrls) && detail.imageUrls.length > 0
      ? toImagePath(detail.imageUrls[0] as Record<string, unknown>)
      : null,
  imageUrls: Array.isArray(detail.imageUrls)
    ? detail.imageUrls
        .map((img): PersonImage | null => {
          const raw = img as Record<string, unknown>
          const url = toImagePath(raw)
          return url !== null ? { id: Number(raw.id ?? 0), url, ...(typeof raw.processingStatus === 'string' ? { processingStatus: raw.processingStatus, processingError: typeof raw.processingError === 'string' ? raw.processingError : null } : {}) } : null
        })
        .filter((img): img is PersonImage => img !== null)
    : [],
  tags: toPersonTagRefs(detail.tags),
  externalLinks: toExternalLinks(detail.externalIds, 'person'),
})

export const getRecentPeople = async (): Promise<PersonSummary[]> => {
  const data = await httpClient.get<PersonsList>(
    '/persons/search?take=10&sortBy=createdAt&sortOrder=desc',
    true,
  )
  return data.results.slice(0, 10)
}

const toPersonListItem = (person: PersonSummary): PersonListItem => ({
  id: person.id,
  name: person.name || 'Unknown Person',
  englishName: person.englishName,
  primaryImageUrl: person.primaryImageUrl,
  reviewScore: typeof person.reviewScore === 'number' ? person.reviewScore : null,
  createdAt: String(person.createdAt ?? ''),
})

const normalizePersonsListResponse = (
  raw: PersonsList,
  currentPage: number,
): PersonListPageResult => {
  const results = Array.isArray(raw.results)
    ? raw.results.map(toPersonListItem)
    : []

  const totalResults = Number(raw.totalResults ?? results.length)
  const totalPage = Number(
    raw.totalPage ?? (totalResults > 0 ? Math.ceil(totalResults / 50) : 1),
  )

  return {
    page: Number(raw.page ?? currentPage),
    totalPage,
    totalResults,
    results,
  }
}

const mapSortSelection = (sortSelection?: string | null): string => {
  if (sortSelection === 'reviewScore') {
    return 'reviewScore'
  }

  if (sortSelection === 'name') {
    return 'name'
  }

  return 'createdAt'
}

export const getPersonsPage = async (
  query: PersonListQuery,
): Promise<PersonListPageResult> => {
  const page = Math.max(1, query.page)
  const take = Math.max(1, query.take)
  const skip = (page - 1) * take
  const sortBy = mapSortSelection(query.sortSelection)
  const sortOrder = query.sortDirection === 'asc' ? 'asc' : 'desc'
  const searchText = query.queryText?.trim()

  const searchQuery = searchText ? `&query=${encodeURIComponent(searchText)}` : ''
  const tagQuery =
    typeof query.tagId === 'number' && query.tagId > 0 ? `&tagId=${query.tagId}` : ''
  const data = await httpClient.get<PersonsList>(
    `/persons/search?skip=${skip}&take=${take}&sortBy=${sortBy}&sortOrder=${sortOrder}${searchQuery}${tagQuery}`,
    true,
  )

  return normalizePersonsListResponse(data, page)
}

// スタッフ・キャスト追加ダイアログ用の人物名検索（最大8件）
export const searchPersons = async (
  query: string,
): Promise<PersonSearchCandidate[]> => {
  const trimmed = query.trim()
  if (!trimmed) {
    return []
  }

  const data = await httpClient.get<PersonsList>(
    `/persons/search?query=${encodeURIComponent(trimmed)}&take=8`,
    true,
  )

  if (!Array.isArray(data.results)) {
    return []
  }

  return data.results.map((person) => ({
    id: person.id,
    name: person.name || 'Unknown Person',
    primaryImageUrl: person.primaryImageUrl,
  }))
}

export const getPersonDetail = async (id: number): Promise<PersonDetail> => {
  const data = await httpClient.get<Record<string, unknown>>(`/persons/${id}`, true)
  return toPersonDetail(data)
}

export const getPersonFilmography = async (
  id: number,
): Promise<PersonMovieCredits> =>
  httpClient.get<PersonMovieCredits>(`/persons/${id}/movies`, true)

const toUserPersonReview = (data: Record<string, unknown>): UserPersonReview => ({
  userId: String(data.userId ?? ''),
  personId: Number(data.personId ?? 0),
  rating: Number(data.rating ?? 0),
  internalNote:
    typeof data.internalNote === 'string' ? data.internalNote : null,
})

export const getUserPersonReview = async (
  personId: number,
): Promise<UserPersonReview | null> => {
  try {
    const data = await httpClient.get<Record<string, unknown>>(
      `/users/me/persons/${personId}/review`,
      true,
    )
    return toUserPersonReview(data)
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) {
      return null
    }

    throw error
  }
}

export const upsertUserPersonReview = async (
  personId: number,
  review: UpsertUserPersonReview,
): Promise<UserPersonReview> => {
  const data = await httpClient.put<Record<string, unknown>>(
    `/users/me/persons/${personId}/review`,
    review,
    true,
  )
  return toUserPersonReview(data)
}

// 人物を新規作成する（画像は作成後にアップロードして紐付ける）
export const createPerson = async (
  request: PersonCreateRequest,
): Promise<PersonDetail> => {
  const data = await httpClient.post<Record<string, unknown>>(
    '/persons',
    request,
    true,
  )
  return toPersonDetail(data)
}

export const updatePerson = async (
  id: number,
  request: PersonUpdateRequest,
): Promise<PersonDetail> => {
  const data = await httpClient.put<Record<string, unknown>>(
    `/persons/${id}`,
    request,
    true,
  )
  return toPersonDetail(data)
}

// 人物を削除する（クレジット・レビュー・画像も含めて削除される）
export const deletePerson = async (id: number): Promise<void> => {
  await httpClient.delete<null>(`/persons/${id}`, true)
}

export interface ImageDto {
  processingStatus?: string
  processingError?: string | null
  id: number
  path: string
  description: string | null
  source: string
}

export const uploadPersonImage = async (
  personId: number,
  file: File,
): Promise<ImageDto> => {
  const formData = new FormData()
  formData.append('file', file)

  const data = await httpClient.postForm<Record<string, unknown>>(
    `/persons/${personId}/images`,
    formData,
    true,
  )

  return {
    id: Number(data.id ?? 0),
    path: String(data.path ?? ''),
    description: typeof data.description === 'string' ? data.description : null,
    source: String(data.source ?? 'LocalStorage'),
    processingStatus: typeof data.processingStatus === 'string' ? data.processingStatus : 'Ready',
    processingError: typeof data.processingError === 'string' ? data.processingError : null,
  }
}

export const registerExternalImage = async (
  personId: number,
  url: string,
): Promise<ImageDto> => {
  const data = await httpClient.post<Record<string, unknown>>(
    `/persons/${personId}/images/external`,
    { url },
    true,
  )

  return {
    id: Number(data.id ?? 0),
    path: String(data.path ?? ''),
    description: typeof data.description === 'string' ? data.description : null,
    source: String(data.source ?? 'External'),
  }
}
