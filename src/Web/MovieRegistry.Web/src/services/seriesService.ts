import type { MovieCardItem } from '../models/movie'
import type {
  SeriesDetail,
  SeriesImageType,
  SeriesListItem,
  SeriesSaveInput,
} from '../models/series'
import { getMovieEditDetail, updateMovieBasicInfo } from './movieService'
import { ApiError, httpClient } from './httpClient'

const toText = (value: unknown): string => (typeof value === 'string' ? value : '')

const toNullableText = (value: unknown): string | null => {
  const text = toText(value).trim()
  return text.length > 0 ? text : null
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

const toReleasedYear = (value: unknown): number | null => {
  const numeric = toNumber(value)
  if (numeric !== null) {
    return numeric
  }

  const text = toText(value)
  if (text.length >= 4) {
    const parsed = Number(text.slice(0, 4))
    return Number.isFinite(parsed) ? parsed : null
  }

  return null
}

const toSeriesListItem = (raw: Record<string, unknown>): SeriesListItem => {
  const name = toText(raw.name ?? raw.Name).trim()
  const backdropPath = toNullableText(raw.backdropPath ?? raw.BackdropPath)
  const posterPath = toNullableText(raw.posterPath ?? raw.PosterPath)

  return {
    id: Number(raw.id ?? raw.Id ?? 0),
    name: name || 'Untitled Series',
    thumbnailUrl: posterPath ?? backdropPath,
  }
}

const toSeriesDetail = (raw: Record<string, unknown>, movieCountFallback: number): SeriesDetail => {
  const name = toText(raw.name ?? raw.Name).trim()
  const movieCount =
    toNumber(raw.movieCount ?? raw.MovieCount) ?? movieCountFallback

  return {
    id: Number(raw.id ?? raw.Id ?? 0),
    name: name || 'Untitled Series',
    description: toNullableText(raw.description ?? raw.Description),
    posterUrl: toNullableText(raw.posterPath ?? raw.PosterPath),
    backdropUrl: toNullableText(raw.backdropPath ?? raw.BackdropPath),
    movieCount,
  }
}

const toMovieCardItem = (raw: Record<string, unknown>): MovieCardItem => {
  const posterUrl = toText(
    raw.posterUrl ?? raw.PosterUrl ?? raw.mainImageUrl ?? raw.MainImageUrl ?? raw.posterPath ?? raw.PosterPath,
  ).trim()
  const runtime =
    toNumber(raw.runtime ?? raw.Runtime ?? raw.runtimeMinutes ?? raw.RuntimeMinutes) ?? null
  const ownedValue = raw.isOwned ?? raw.IsOwned ?? raw.owned ?? raw.Owned

  return {
    id: Number(raw.id ?? raw.Id ?? 0),
    title: toText(raw.title ?? raw.Title).trim() || 'Untitled Movie',
    posterUrl: posterUrl ? posterUrl : null,
    releasedYear: toReleasedYear(raw.releasedYear ?? raw.ReleasedYear ?? raw.releasedDate ?? raw.ReleasedDate),
    runtime,
    isOwned: typeof ownedValue === 'boolean' ? ownedValue : false,
  }
}

export const fetchSeries = async (): Promise<SeriesListItem[]> => {
  const data = await httpClient.get<Record<string, unknown>[]>('/series', true)

  if (!Array.isArray(data)) {
    return []
  }

  return data.map(toSeriesListItem)
}

export const getSeriesDetail = async (
  seriesId: number,
  includeAllMovies = false,
): Promise<{ series: SeriesDetail; movies: MovieCardItem[] }> => {
  const data = await httpClient.get<Record<string, unknown>>(`/series/${seriesId}`, true)
  if (!data || typeof data !== 'object') {
    throw new Error('シリーズ詳細の取得に失敗しました。')
  }

  const rawMovies = Array.isArray(data.movies)
    ? (data.movies as Record<string, unknown>[])
    : Array.isArray(data.Movies)
      ? (data.Movies as Record<string, unknown>[])
      : []

  const movies = rawMovies.map(toMovieCardItem)
  const series = toSeriesDetail(data, movies.length)

  if (!includeAllMovies || movies.length >= series.movieCount) return { series, movies }

  const pageSize = 1000
  const allMovies = new Map(movies.map((movie) => [movie.id, movie]))
  for (let skip = movies.length; skip < series.movieCount; skip += pageSize) {
    const page = await httpClient.get<{ results: Record<string, unknown>[] }>(
      `/series/${seriesId}/movies?skip=${skip}&take=${pageSize}&seriesOrder=true`, true,
    )
    for (const item of page.results.map(toMovieCardItem)) allMovies.set(item.id, item)
    if (page.results.length < pageSize) break
  }
  return { series, movies: [...allMovies.values()] }
}

const toSeriesRequestBody = (input: SeriesSaveInput, id = 0) => ({
  id,
  name: input.name,
  description: input.description,
  posterPath: input.posterUrl,
  backdropPath: input.backdropUrl,
})

/** シリーズを新規作成する */
export const createSeries = async (input: SeriesSaveInput): Promise<SeriesDetail> => {
  const data = await httpClient.post<Record<string, unknown>>(
    '/series',
    { ...toSeriesRequestBody(input), movieIds: input.movieIds },
    true,
  )
  return toSeriesDetail(data, 0)
}

/** シリーズの名称・説明を更新する */
export const updateSeries = async (
  seriesId: number,
  input: SeriesSaveInput,
): Promise<SeriesDetail> => {
  const data = await httpClient.put<Record<string, unknown>>(
    `/series/${seriesId}`,
    toSeriesRequestBody(input, seriesId),
    true,
  )
  return toSeriesDetail(data, 0)
}

/** シリーズのポスター画像・背景画像をアップロードする */
export const uploadSeriesImage = async (
  seriesId: number,
  file: File,
  imageType: SeriesImageType,
): Promise<SeriesDetail> => {
  const formData = new FormData()
  formData.append('file', file)
  formData.append('imageType', imageType)

  const data = await httpClient.postForm<Record<string, unknown>>(
    `/series/${seriesId}/image`,
    formData,
    true,
  )
  return toSeriesDetail(data, 0)
}

// 映画のシリーズ紐付けは映画側の基本情報更新 API を再利用する。
// 既存値を取り直してから seriesIds のみ差し替えることで他項目への影響を避ける。
const updateMovieSeriesIds = async (
  movieId: number,
  buildNextIds: (currentIds: number[]) => number[],
): Promise<void> => {
  const detail = await getMovieEditDetail(movieId)
  const currentIds = detail.series.map((series) => series.id)
  const nextIds = buildNextIds(currentIds)

  if (
    nextIds.length === currentIds.length &&
    nextIds.every((id) => currentIds.includes(id))
  ) {
    return
  }

  await updateMovieBasicInfo(movieId, {
    title: detail.title,
    originalTitle: detail.originalTitle,
    releasedDate: detail.releasedDate.trim() || null,
    runtime: detail.runtime,
    countries: detail.countries,
    languages: detail.languages,
    genreIds: detail.genres.map((genre) => genre.id),
    seriesIds: nextIds,
    overview: detail.overview,
  })
}

/** 指定した映画をシリーズに追加する */
export const addMovieToSeries = async (
  seriesId: number,
  movieId: number,
): Promise<void> => {
  await updateMovieSeriesIds(movieId, (currentIds) =>
    currentIds.includes(seriesId) ? currentIds : [...currentIds, seriesId],
  )
}

/** 指定した映画をシリーズから外す */
export const removeMovieFromSeries = async (
  seriesId: number,
  movieId: number,
): Promise<void> => {
  await updateMovieSeriesIds(movieId, (currentIds) =>
    currentIds.filter((id) => id !== seriesId),
  )
}

/** シリーズの収録作品の並び順を保存する */
export const saveSeriesMovieOrder = async (seriesId: number, movieIds: number[]): Promise<void> => {
  try {
    await httpClient.put<void>(`/series/${seriesId}/movie-order`, movieIds, true)
  } catch (error) {
    if (error instanceof ApiError && error.status === 409) {
      throw new Error('収録作品が変更されました。再読み込みしてから並べ替えてください。', { cause: error })
    }
    throw error
  }
}
