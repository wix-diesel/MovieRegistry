import { httpClient } from './httpClient'

export interface MovieSharing {
  enabled: boolean
  excluded: boolean
}

export interface FriendOwner {
  displayName: string
}

export const getFriendOwners = (movieId: number, signal: AbortSignal) =>
  httpClient.get<FriendOwner[]>(`/users/me/movies/${movieId}/friend-owners`, true, signal)

export const getMovieSharing = (movieId: number, signal: AbortSignal) =>
  httpClient.get<MovieSharing>(`/users/me/movies/${movieId}/sharing`, true, signal)

export const setMovieExcluded = (movieId: number, excluded: boolean) =>
  httpClient.put<MovieSharing>(`/users/me/movies/${movieId}/sharing`, { excluded })
