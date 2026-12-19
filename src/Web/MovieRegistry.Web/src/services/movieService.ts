import type {
  MovieDetail,
  MovieEditCastCredit,
  MovieEditCrewCredit,
  MovieEditDetail,
  MovieEditExternalId,
  MovieExternalReviewScores,
  MovieImage,
  MovieListItem,
  MovieListPageResult,
  MovieListQuery,
  MovieOwnership,
  MovieReview,
  MovieWishlist,
  MovieSeriesRef,
  MovieSummary,
  MovieTagRef,
  MovieWatchProvider,
  MovieWatchProviderGroup,
  MovieWatchProviderSection,
  MoviesList,
} from '../models/movie'
import { normalizeExternalProviderKey } from '../constants/movieEditOptions'
import { toExternalLinks } from '../utils/externalLinks'
import { ApiError, httpClient } from './httpClient'

const NO_IMAGE_URL = '/no-image.svg'

const toText = (value: unknown): string =>
  typeof value === 'string' ? value : ''

const toStringArray = (value: unknown): string[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((item) => toText(item).trim())
    .filter((item) => item.length > 0)
}

const toReleasedYear = (releasedDate: string): string => {
  const trimmed = releasedDate.trim()
  if (trimmed.length >= 4) {
    return trimmed.slice(0, 4)
  }

  return ''
}

const isHttpUrl = (value: string): boolean => {
  try {
    const parsed = new URL(value)
    return parsed.protocol === 'http:' || parsed.protocol === 'https:'
  } catch {
    return false
  }
}

const toImages = (value: unknown, title: string): MovieImage[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw, index) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const image = raw as Record<string, unknown>
      const path = toText(image.path).trim()
      if (path.length === 0) {
        return null
      }

      const description = toText(image.description).trim()
      // "poster"/"backdrop" は表示用途を示すトークンであり、代替テキストとしては不適切なため
      // その場合はタイトル由来のフォールバックを使用する
      const normalizedDescription = description.toLowerCase()
      const isPurposeToken = normalizedDescription === 'poster' || normalizedDescription === 'backdrop'
      const fallbackAltText = `${title || '映画'} の画像 ${index + 1}`
      return {
        id: String(image.id ?? `image-${index}`),
        url: path,
        ...(typeof image.processingStatus === 'string' ? { processingStatus: image.processingStatus, processingError: typeof image.processingError === 'string' ? image.processingError : null } : {}),
        altText: description && !isPurposeToken ? description : fallbackAltText,
        description: description || null,
      } satisfies MovieImage
    })
    .filter((item): item is MovieImage => item !== null)
}

const toExternalLinkUrl = (value: unknown): string | null => {
  if (!Array.isArray(value)) {
    return null
  }

  for (const raw of value) {
    if (!raw || typeof raw !== 'object') {
      continue
    }

    const candidate = toText((raw as Record<string, unknown>).url).trim()
    if (candidate && isHttpUrl(candidate)) {
      return candidate
    }
  }

  return null
}

const toCastMembers = (value: unknown) => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const cast = raw as Record<string, unknown>
      const personName = toText(cast.personName).trim()
      if (!personName) {
        return null
      }

      const roleName = toText(cast.characterName).trim()
      const personImage = toText(cast.personImageUrl).trim()

      return {
        personId: Number(cast.personId ?? 0),
        personName,
        roleName: roleName || '-',
        personImageUrl: personImage || null,
      }
    })
    .filter((item): item is NonNullable<typeof item> => item !== null)
}

const toStaffMembers = (value: unknown) => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const crew = raw as Record<string, unknown>
      const personName = toText(crew.personName).trim()
      if (!personName) {
        return null
      }

      const jobName = toText(crew.job).trim()
      const personImage = toText(crew.personImageUrl).trim()

      return {
        personId: Number(crew.personId ?? 0),
        personName,
        jobName: jobName || '-',
        personImageUrl: personImage || null,
      }
    })
    .filter((item): item is NonNullable<typeof item> => item !== null)
}

const toDirectorNames = (staffMembers: { jobName: string; personName: string }[]): string[] => {
  const directors = staffMembers
    .filter((member) => {
      const normalized = member.jobName.trim().toLowerCase()
      return normalized === 'director' || normalized.includes('監督')
    })
    .map((member) => member.personName)

  return directors.length > 0 ? directors : []
}

const toMovieTagRefs = (value: unknown): MovieTagRef[] => {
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
      const name = toText(tag.name).trim()
      if (!Number.isFinite(id) || id <= 0 || !name) {
        return null
      }

      return { id, name } satisfies MovieTagRef
    })
    .filter((item): item is MovieTagRef => item !== null)
}

const toSeriesRefs = (value: unknown): MovieSeriesRef[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const series = raw as Record<string, unknown>
      const id = Number(series.id ?? 0)
      const name = toText(series.name).trim()
      if (!Number.isFinite(id) || id <= 0 || !name) {
        return null
      }

      return { id, name } satisfies MovieSeriesRef
    })
    .filter((item): item is MovieSeriesRef => item !== null)
}

const toMovieDetail = (detail: Record<string, unknown>): MovieDetail => ({
  id: Number(detail.id ?? 0),
  title: toText(detail.title),
  originalTitle: toText(detail.originalTitle),
  releasedDate: toText(detail.releasedDate),
  overview: toText(detail.overview),
  mainImageUrl:
    typeof detail.mainImageUrl === 'string'
      ? detail.mainImageUrl
      : toImages(detail.images, toText(detail.title))[0]?.url ?? NO_IMAGE_URL,
  runtime: toNumber(detail.runtime),
  productionCountries: toStringArray(detail.countries),
  languages: toStringArray(detail.languages),
  productionYear: toReleasedYear(toText(detail.releasedDate)),
  directorNames: toDirectorNames(
    toStaffMembers(
      (detail.credits as Record<string, unknown> | undefined)?.crew,
    ),
  ),
  castMembers: toCastMembers((detail.credits as Record<string, unknown> | undefined)?.cast),
  staffMembers: toStaffMembers((detail.credits as Record<string, unknown> | undefined)?.crew),
  images: toImages(detail.images, toText(detail.title)),
  series: toSeriesRefs(detail.series),
  externalLinkUrl: toExternalLinkUrl(detail.externalIds),
  externalLinks: toExternalLinks(detail.externalIds, 'movie'),
  tags: toMovieTagRefs(detail.tags),
  tmdbReviewScore: toNumber(detail.tmdbReviewScore),
  tmdbVoteCount: toNumber(detail.tmdbVoteCount),
  imdbReviewScore: toNumber(detail.imdbReviewScore),
  imdbVoteCount: toNumber(detail.imdbVoteCount),
  watchProviders: toWatchProviderGroups(detail.watchProviders),
  watchPageUrl: toWatchPageUrl(detail.watchPageUrl),
})

// API はグループ化・整列済みの配列を返すため、受け取った順をそのまま保つ。
// フィールドが欠落した応答（旧サーバー）では空配列へフォールバックする
const toWatchProviderGroups = (value: unknown): MovieWatchProviderGroup[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .filter((raw): raw is Record<string, unknown> => typeof raw === 'object' && raw !== null)
    .map((group) => ({
      offerType: toText(group.offerType).trim(),
      label: toText(group.label).trim(),
      providers: toWatchProviders(group.providers),
    }))
    .filter((group) => group.offerType.length > 0 && group.providers.length > 0)
}

const toWatchProviders = (value: unknown): MovieWatchProvider[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .filter((raw): raw is Record<string, unknown> => typeof raw === 'object' && raw !== null)
    .map((provider) => ({
      providerId: Number(provider.providerId ?? 0),
      name: toText(provider.name).trim(),
      logoUrl: toWatchProviderLogoUrl(provider.logoUrl),
    }))
    .filter((provider) => provider.name.length > 0)
}

const toWatchProviderLogoUrl = (value: unknown): string | null => {
  const url = toText(value).trim()
  return url.length > 0 && isHttpUrl(url) ? url : null
}

const toWatchPageUrl = (value: unknown): string | null => {
  const url = toText(value).trim()
  return url.length > 0 && isHttpUrl(url) ? url : null
}

const toNumber = (value: unknown): number | null => {
  if (typeof value === 'number' && Number.isFinite(value)) {
    return value
  }

  if (typeof value === 'string' && value.trim() !== '') {
    const parsed = Number(value)
    return Number.isFinite(parsed) ? parsed : null
  }

  return null
}

const toMovieSummary = (movie: Record<string, unknown>): MovieSummary => {
  const runtimeMinutes =
    toNumber(movie.runtimeMinutes) ?? toNumber(movie.runtime) ?? toNumber(movie.length)

  const reviewScore =
    toNumber(movie.reviewScore) ??
    toNumber(movie.userReviewScore) ??
    toNumber(movie.myReviewScore)

  const ownedValue = movie.owned ?? movie.isOwned ?? movie.hasOwned

  return {
    id: Number(movie.id ?? 0),
    title: String(movie.title ?? ''),
    originalTitle: String(movie.originalTitle ?? ''),
    releasedDate: String(movie.releasedDate ?? ''),
    mainImageUrl:
      typeof movie.mainImageUrl === 'string'
        ? movie.mainImageUrl
        : typeof movie.posterPath === 'string'
          ? movie.posterPath
          : null,
    createdAt:
      typeof movie.createdAt === 'string' ? movie.createdAt : null,
    runtimeMinutes,
    reviewScore,
    tmdbReviewScore: toNumber(movie.tmdbReviewScore),
    owned: typeof ownedValue === 'boolean' ? ownedValue : false,
  }
}

const toMovieListItem = (movie: MovieSummary): MovieListItem => {
  const year = movie.releasedDate ? movie.releasedDate.slice(0, 4) : '-'
  const runtimeDisplay =
    typeof movie.runtimeMinutes === 'number' && movie.runtimeMinutes > 0
      ? `${movie.runtimeMinutes} min`
      : '-'

  const scoreDisplay =
    typeof movie.reviewScore === 'number'
      ? Number.isInteger(movie.reviewScore)
        ? String(movie.reviewScore)
        : movie.reviewScore.toFixed(1)
      : '-'

  return {
    id: movie.id,
    title: movie.title || 'Untitled Movie',
    originalTitle: movie.originalTitle,
    releasedYearDisplay: year || '-',
    runtimeDisplay,
    thumbnailUrl: movie.mainImageUrl,
    reviewScoreDisplay: scoreDisplay,
    tmdbScoreDisplay:
      typeof movie.tmdbReviewScore === 'number'
        ? movie.tmdbReviewScore.toFixed(1)
        : null,
    owned: movie.owned === true,
  }
}

const normalizeMoviesListResponse = (
  raw: Record<string, unknown> | Record<string, unknown>[],
  currentPage: number,
): MoviesList => {
  if (Array.isArray(raw)) {
    const results = raw.map(toMovieSummary)
    return {
      page: currentPage,
      totalPage: 1,
      totalResults: results.length,
      results,
    }
  }

  const rawResults = Array.isArray(raw.results)
    ? (raw.results as Record<string, unknown>[])
    : []

  const results = rawResults.map(toMovieSummary)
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

const SORT_SELECTION_MAP: Record<string, string> = {
  default: 'createdAt',
  registration: 'createdAt',
  release: 'releasedDate',
  title: 'title',
  score: 'reviewScore',
  wishlistedAt: 'wishlistedAt',
}

export const getMoviesPage = async (
  query: MovieListQuery,
): Promise<MovieListPageResult> => {
  const page = Math.max(1, query.page)
  const take = Math.max(1, query.take)
  const skip = (page - 1) * take

  const sortBy = SORT_SELECTION_MAP[query.sortSelection ?? 'default'] ?? 'createdAt'
  const sortOrder = query.sortDirection ?? 'desc'

  const params = new URLSearchParams({
    skip: String(skip),
    take: String(take),
    sortBy,
    sortOrder,
  })

  if (query.queryText && query.queryText.trim()) {
    params.set('query', query.queryText.trim())
  }

  if (query.ownedOnly) {
    params.set('ownedOnly', 'true')
  }

  if (query.wishlistOnly) {
    params.set('wishlistOnly', 'true')
  }

  if (typeof query.tagId === 'number' && query.tagId > 0) {
    params.set('tagId', String(query.tagId))
  }

  const raw = await httpClient.get<Record<string, unknown> | Record<string, unknown>[]>(
    `/movies/search?${params.toString()}`,
    true,
  )

  const normalized = normalizeMoviesListResponse(raw, page)

  return {
    page: normalized.page,
    totalPage: normalized.totalPage,
    totalResults: normalized.totalResults,
    results: normalized.results.map(toMovieListItem),
  }
}

export const getRecentMovies = async (): Promise<MovieSummary[]> => {
  const raw = await httpClient.get<Record<string, unknown> | Record<string, unknown>[]>(
    '/movies/search?take=10&sortBy=createdAt&sortOrder=desc',
    true,
  )
  const data = normalizeMoviesListResponse(raw, 1)
  return data.results.slice(0, 10)
}

export const getMovieDetail = async (id: number): Promise<MovieDetail> => {
  const data = await httpClient.get<Record<string, unknown>>(`/movies/${id}`, true)
  return toMovieDetail(data)
}

export const getMovieCoreDetail = async (id: number): Promise<MovieDetail> => {
  const data = await httpClient.get<Record<string, unknown>>(`/movies/${id}/core`, true)
  return toMovieDetail(data)
}

export const getMovieExternalReviewScores = async (
  id: number,
): Promise<MovieExternalReviewScores> => {
  const data = await httpClient.get<Record<string, unknown>>(`/movies/${id}/review-scores`, true)
  return {
    tmdbReviewScore: toNumber(data.tmdbReviewScore),
    tmdbVoteCount: toNumber(data.tmdbVoteCount),
    imdbReviewScore: toNumber(data.imdbReviewScore),
    imdbVoteCount: toNumber(data.imdbVoteCount),
  }
}

export const getMovieWatchProviders = async (
  id: number,
): Promise<MovieWatchProviderSection> => {
  const data = await httpClient.get<Record<string, unknown>>(`/movies/${id}/watch-providers`, true)
  return {
    watchProviders: toWatchProviderGroups(data.watchProviders),
    watchPageUrl: toWatchPageUrl(data.watchPageUrl),
  }
}

const toMovieEditCastCredits = (value: unknown): MovieEditCastCredit[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const cast = raw as Record<string, unknown>
      const personId = Number(cast.personId ?? 0)
      if (!Number.isFinite(personId) || personId <= 0) {
        return null
      }

      return {
        personId,
        personName: toText(cast.personName),
        personImageUrl: toText(cast.personImageUrl).trim() || null,
        characterName: toText(cast.characterName),
      } satisfies MovieEditCastCredit
    })
    .filter((item): item is MovieEditCastCredit => item !== null)
}

const toMovieEditCrewCredits = (value: unknown): MovieEditCrewCredit[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const crew = raw as Record<string, unknown>
      const personId = Number(crew.personId ?? 0)
      if (!Number.isFinite(personId) || personId <= 0) {
        return null
      }

      return {
        personId,
        personName: toText(crew.personName),
        personImageUrl: toText(crew.personImageUrl).trim() || null,
        job: toText(crew.job),
      } satisfies MovieEditCrewCredit
    })
    .filter((item): item is MovieEditCrewCredit => item !== null)
}

const toMovieEditExternalIds = (value: unknown): MovieEditExternalId[] => {
  if (!Array.isArray(value)) {
    return []
  }

  return value
    .map((raw) => {
      if (!raw || typeof raw !== 'object') {
        return null
      }

      const item = raw as Record<string, unknown>
      const id = Number(item.id ?? 0)
      if (!Number.isFinite(id) || id <= 0) {
        return null
      }

      return {
        id,
        provider: normalizeExternalProviderKey(item.provider),
        externalId: toText(item.externalId).trim(),
      } satisfies MovieEditExternalId
    })
    .filter((item): item is MovieEditExternalId => item !== null)
}

const toMovieEditDetail = (detail: Record<string, unknown>): MovieEditDetail => {
  const credits = detail.credits as Record<string, unknown> | undefined

  return {
    id: Number(detail.id ?? 0),
    title: toText(detail.title),
    originalTitle: toText(detail.originalTitle),
    releasedDate: toText(detail.releasedDate),
    runtime: toNumber(detail.runtime),
    countries: toStringArray(detail.countries),
    languages: toStringArray(detail.languages),
    genres: Array.isArray(detail.genres)
      ? detail.genres
          .map((raw) => {
            if (!raw || typeof raw !== 'object') {
              return null
            }
            const genre = raw as Record<string, unknown>
            const id = Number(genre.id ?? 0)
            const name = toText(genre.name).trim()
            return id > 0 && name ? { id, name } : null
          })
          .filter((item): item is { id: number; name: string } => item !== null)
      : [],
    series: toSeriesRefs(detail.series),
    overview: toText(detail.overview),
    images: toImages(detail.images, toText(detail.title)),
    castCredits: toMovieEditCastCredits(credits?.cast),
    crewCredits: toMovieEditCrewCredits(credits?.crew),
    externalIds: toMovieEditExternalIds(detail.externalIds),
    tags: toMovieTagRefs(detail.tags),
  }
}

// 編集ページ用に未加工の映画詳細を取得する
export const getMovieEditDetail = async (id: number): Promise<MovieEditDetail> => {
  const data = await httpClient.get<Record<string, unknown>>(`/movies/${id}`, true)
  return toMovieEditDetail(data)
}

// 映画を削除する（クレジット・外部ID・画像も含めて削除される）
export const deleteMovie = async (id: number): Promise<void> => {
  await httpClient.delete<null>(`/movies/${id}`, true)
}

export interface MovieCreateRequest extends MovieBasicInfoUpdateRequest {
  credits: {
    cast: { personId: number; characterName: string }[]
    crew: { personId: number; job: string }[]
  }
  externalIds: { provider: string; externalId: string }[]
}

// 映画を新規登録する（基本情報・クレジット・外部IDを一括で送信する）
export const createMovie = async (
  request: MovieCreateRequest,
): Promise<MovieEditDetail> => {
  const data = await httpClient.post<Record<string, unknown>>('/movies', request, true)
  return toMovieEditDetail(data)
}

export interface MovieBasicInfoUpdateRequest {
  title: string
  originalTitle: string
  releasedDate: string | null
  runtime: number | null
  countries: string[]
  languages: string[]
  genreIds: number[]
  // 省略した場合はバックエンドが既存のシリーズ関連を保持する（空配列は全解除）
  seriesIds?: number[]
  // 省略した場合はバックエンドが既存のタグ割り当てを保持する（空配列は全解除）
  tagIds?: number[]
  overview: string
}

// 基本情報のみを更新する（クレジット・外部IDには影響しない）
export const updateMovieBasicInfo = async (
  id: number,
  request: MovieBasicInfoUpdateRequest,
): Promise<MovieEditDetail> => {
  const data = await httpClient.patch<Record<string, unknown>>(
    `/movies/${id}`,
    request,
    true,
  )
  return toMovieEditDetail(data)
}

// クレジットを1件追加する（即時保存）
export const addMovieCredit = async (
  movieId: number,
  credit: { personId: number; role: string; characterName: string },
): Promise<MovieEditDetail> => {
  const data = await httpClient.post<Record<string, unknown>>(
    `/movies/${movieId}/credits`,
    credit,
    true,
  )
  return toMovieEditDetail(data)
}

// 複合キー（personId + role）でクレジットを1件削除する（即時保存）
export const removeMovieCredit = async (
  movieId: number,
  personId: number,
  role: string,
): Promise<void> => {
  await httpClient.delete<null>(
    `/movies/${movieId}/credits/${personId}/${encodeURIComponent(role)}`,
    true,
  )
}

// 外部サービスIDを1件追加する（URL はバックエンドが生成する）
export const addMovieExternalId = async (
  movieId: number,
  externalId: { provider: string; externalId: string },
): Promise<MovieEditDetail> => {
  const data = await httpClient.post<Record<string, unknown>>(
    `/movies/${movieId}/external-ids`,
    externalId,
    true,
  )
  return toMovieEditDetail(data)
}

// 外部サービスIDを1件削除する（即時保存）
export const removeMovieExternalId = async (
  movieId: number,
  externalServiceIdId: number,
): Promise<void> => {
  await httpClient.delete<null>(
    `/movies/${movieId}/external-ids/${externalServiceIdId}`,
    true,
  )
}

export interface MovieImageRegisterResult {
  processingStatus?: string
  processingError?: string | null
  id: number
  path: string
  description: string | null
  source: string
}

const toMovieImageRegisterResult = (
  data: Record<string, unknown>,
): MovieImageRegisterResult => ({
  id: Number(data.id ?? 0),
  path: String(data.path ?? ''),
  description: typeof data.description === 'string' ? data.description : null,
  source: String(data.source ?? 'LocalStorage'),
  processingStatus: typeof data.processingStatus === 'string' ? data.processingStatus : 'Ready',
  processingError: typeof data.processingError === 'string' ? data.processingError : null,
})

// 画像ファイルをアップロードして映画に追加する（Azure Blob に保存・即時保存）
export const uploadMovieImage = async (
  movieId: number,
  file: File,
  imageType?: string,
): Promise<MovieImageRegisterResult> => {
  const formData = new FormData()
  formData.append('file', file)
  if (imageType) {
    formData.append('description', imageType)
  }

  const data = await httpClient.postForm<Record<string, unknown>>(
    `/movies/${movieId}/images`,
    formData,
    true,
  )
  return toMovieImageRegisterResult(data)
}

// 外部サービスの画像 URL を映画に登録する（即時保存）
export const registerMovieExternalImage = async (
  movieId: number,
  url: string,
  imageType?: string,
): Promise<MovieImageRegisterResult> => {
  const data = await httpClient.post<Record<string, unknown>>(
    `/movies/${movieId}/images/external`,
    { url, description: imageType || null },
    true,
  )
  return toMovieImageRegisterResult(data)
}

// 映画画像の種別（description）を更新する（即時保存）
export const updateMovieImageType = async (
  movieId: number,
  imageId: number,
  imageType: string,
): Promise<MovieImageRegisterResult> => {
  const data = await httpClient.patch<Record<string, unknown>>(
    `/movies/${movieId}/images/${imageId}`,
    { description: imageType || null },
    true,
  )
  return toMovieImageRegisterResult(data)
}

// 映画の画像を1件削除する（ストレージ管理画像はファイルも削除される・即時保存）
export const deleteMovieImage = async (
  movieId: number,
  imageId: number,
): Promise<void> => {
  await httpClient.delete<null>(`/movies/${movieId}/images/${imageId}`, true)
}

const toMovieOwnership = (data: Record<string, unknown>): MovieOwnership => ({
  userId: toText(data.userId),
  movieId: Number(data.movieId ?? 0),
  updatedAt: typeof data.updatedAt === 'string' ? data.updatedAt : null,
})

export const getMovieOwnership = async (
  movieId: number,
): Promise<MovieOwnership | null> => {
  try {
    const data = await httpClient.get<Record<string, unknown>>(
      `/users/me/movies/${movieId}/ownership`,
      true,
    )
    return toMovieOwnership(data)
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) {
      return null
    }

    throw error
  }
}

export const upsertMovieOwnership = async (
  movieId: number,
): Promise<MovieOwnership> => {
  const data = await httpClient.put<Record<string, unknown>>(
    `/users/me/movies/${movieId}/ownership`,
    undefined,
    true,
  )
  return toMovieOwnership(data)
}

export const deleteMovieOwnership = async (movieId: number): Promise<void> => {
  await httpClient.delete<null>(`/users/me/movies/${movieId}/ownership`, true)
}

interface MovieMemo {
  memo: string
}

export const getMovieMemo = async (movieId: number): Promise<MovieMemo | null> => {
  try {
    return await httpClient.get<MovieMemo>(`/users/me/movies/${movieId}/memo`)
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) return null
    throw error
  }
}

export const saveMovieMemo = (movieId: number, memo: string) =>
  httpClient.put<MovieMemo>(`/users/me/movies/${movieId}/memo`, { memo })

export const deleteMovieMemo = (movieId: number) =>
  httpClient.delete<null>(`/users/me/movies/${movieId}/memo`)

const toMovieWishlist = (data: Record<string, unknown>): MovieWishlist => ({
  userId: toText(data.userId),
  movieId: Number(data.movieId ?? 0),
  createdAt: typeof data.createdAt === 'string' ? data.createdAt : null,
})

// 現在のユーザーの Wishlist 登録状態を取得する（未登録の場合は null）
export const getMovieWishlist = async (
  movieId: number,
): Promise<MovieWishlist | null> => {
  try {
    const data = await httpClient.get<Record<string, unknown>>(
      `/users/me/movies/${movieId}/wishlist`,
      true,
    )
    return toMovieWishlist(data)
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) {
      return null
    }

    throw error
  }
}

// 指定映画を Wishlist へ登録する（冪等）
export const upsertMovieWishlist = async (
  movieId: number,
): Promise<MovieWishlist> => {
  const data = await httpClient.put<Record<string, unknown>>(
    `/users/me/movies/${movieId}/wishlist`,
    {},
    true,
  )
  return toMovieWishlist(data)
}

// 指定映画の Wishlist 登録を解除する（冪等）
export const deleteMovieWishlist = async (movieId: number): Promise<void> => {
  await httpClient.delete<null>(`/users/me/movies/${movieId}/wishlist`, true)
}

const toMovieReview = (data: Record<string, unknown>): MovieReview => ({
  userId: toText(data.userId),
  movieId: Number(data.movieId ?? 0),
  rating: Number(data.rating ?? 0),
})

// 現在のユーザーのレビュースコアを取得する（未評価の場合は null）
export const getMyMovieReview = async (
  movieId: number,
): Promise<MovieReview | null> => {
  try {
    const data = await httpClient.get<Record<string, unknown>>(
      `/users/me/movies/${movieId}/review`,
      true,
    )
    return toMovieReview(data)
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) {
      return null
    }

    throw error
  }
}

// 現在のユーザーのレビュースコア（1〜10）を登録・更新する
export const upsertMyMovieReview = async (
  movieId: number,
  rating: number,
): Promise<MovieReview> => {
  const data = await httpClient.put<Record<string, unknown>>(
    `/users/me/movies/${movieId}/review`,
    { rating },
    true,
  )
  return toMovieReview(data)
}

// 現在のユーザーのレビュースコアを削除する
export const deleteMyMovieReview = async (movieId: number): Promise<void> => {
  await httpClient.delete<null>(`/users/me/movies/${movieId}/review`, true)
}
