import type { MovieBroadcast, MovieBroadcastImportItem, MovieBroadcastImportResult, MovieBroadcastInput, MovieBroadcastList } from '../models/movieBroadcast'
import { httpClient } from './httpClient'

const path = (movieId: number) => `/movies/${movieId}/broadcasts`

export const getMovieBroadcasts = (movieId: number): Promise<MovieBroadcastList> =>
  httpClient.get<MovieBroadcastList>(path(movieId))

export const createMovieBroadcast = (movieId: number, input: MovieBroadcastInput): Promise<MovieBroadcast> =>
  httpClient.post<MovieBroadcast>(path(movieId), input)

export const updateMovieBroadcast = (movieId: number, id: number, input: MovieBroadcastInput): Promise<MovieBroadcast> =>
  httpClient.put<MovieBroadcast>(`${path(movieId)}/${id}`, input)

export const deleteMovieBroadcast = (movieId: number, id: number): Promise<null> =>
  httpClient.delete<null>(`${path(movieId)}/${id}`)

export const getManagedMovieBroadcasts = (movieId: number): Promise<MovieBroadcast[]> =>
  httpClient.get<MovieBroadcast[]>(`${path(movieId)}/management`)

export const importMovieBroadcasts = (items: MovieBroadcastImportItem[]): Promise<MovieBroadcastImportResult> =>
  httpClient.post<MovieBroadcastImportResult>('/movie-broadcasts/import', { items })

