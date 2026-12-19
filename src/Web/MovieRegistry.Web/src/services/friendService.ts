import { httpClient } from './httpClient'
import { userManagerClient } from './userManagerClient'

export interface Friend {
  userId: string
  displayName: string
}

interface SharedMovie {
  id: number
  title: string
  originalTitle?: string
  releasedDate?: string
  posterUrl: string | null
  owned: boolean
}

export interface SharedMovies {
  items: SharedMovie[]
  totalCount: number
  page: number
  pageSize: number
}

const friends = '/users/me/friends'
const code = '/users/me/friend-code'
const sharing = '/users/me/movie-sharing'

export const getFriendCode = (signal: AbortSignal) =>
  userManagerClient.get<{ code: string }>(code, signal)

export const regenerateFriendCode = () =>
  userManagerClient.post<{ code: string }>(code + '/regenerate', undefined)

export const addFriend = (value: string) =>
  userManagerClient.post<{ mutual: boolean }>(friends, { code: value })

export const listFriends = (signal: AbortSignal) =>
  userManagerClient.get<Friend[]>(friends, signal)

export const removeFriend = (userId: string) =>
  userManagerClient.delete<void>(friends + '/' + encodeURIComponent(userId))

export const getSharing = (signal: AbortSignal) =>
  httpClient.get<{ enabled: boolean }>(sharing, true, signal)

export const setSharing = (enabled: boolean) =>
  httpClient.put<{ enabled: boolean }>(sharing, { enabled })

export const getSharedMovies = (friendId: string, page: number, unownedOnly: boolean, signal: AbortSignal) => {
  const query = new URLSearchParams({ page: String(page), pageSize: '20', unownedOnly: String(unownedOnly) })
  return httpClient.get<SharedMovies>(friends + '/' + encodeURIComponent(friendId) + '/movies?' + query, true, signal)
}
