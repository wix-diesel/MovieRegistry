import { ApiError } from './httpClient'
import { userManagerClient, userManagerOrigin } from './userManagerClient'
import type { CurrentUser, UserSettingsInput } from '../models/user'

const normalizeProfile = (user: CurrentUser): CurrentUser => ({
  ...user,
  thumbnailUrl: user.thumbnailUrl && !user.thumbnailUrl.startsWith('http')
    ? `${userManagerOrigin}${user.thumbnailUrl}`
    : user.thumbnailUrl ?? null,
})

/** GET /api/v1/users/me の 404 はプロフィールがないことを示す。 */
export const getCurrentUser = async (): Promise<CurrentUser | null> => {
  try {
    return normalizeProfile(await userManagerClient.get<CurrentUser>('/users/me'))
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) return null
    throw error
  }
}

export const updateUser = async ({ userName, email }: UserSettingsInput): Promise<CurrentUser> =>
  normalizeProfile(await userManagerClient.put<CurrentUser>('/users/me', { userName, email }))

export const uploadThumbnail = async (file: File): Promise<CurrentUser> => {
  const formData = new FormData()
  formData.append('thumbnail', file)
  return normalizeProfile(await userManagerClient.postForm<CurrentUser>('/users/me/thumbnail', formData))
}
