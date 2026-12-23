/* eslint-disable react-refresh/only-export-components */
import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react'
import type { PropsWithChildren } from 'react'
import type { CurrentUser, UserSettingsInput } from '../models/user'
import { getCurrentUser, updateUser as updateUserApi, uploadThumbnail as uploadThumbnailApi } from '../services/userService'
import { ApiError, getDocumentApiBlock } from '../services/httpClient'
import { useAuth } from '../auth/AuthProvider'

type ProfileState =
  | { status: 'loading' | 'missing' | 'forbidden' | 'unavailable' | 'error'; user: null }
  | { status: 'ready'; user: CurrentUser }

type UserProfileContextValue = ProfileState & {
  refetch: () => Promise<void>
  updateUser: (input: UserSettingsInput) => Promise<void>
  uploadThumbnail: (file: File) => Promise<void>
}

const UserProfileContext = createContext<UserProfileContextValue>({
  status: 'loading',
  user: null,
  refetch: async () => {},
  updateUser: async () => {},
  uploadThumbnail: async () => {},
})

export const UserProfileProvider = ({ children, enabled = true }: PropsWithChildren<{ enabled?: boolean }>) => {
  const { isAuthenticated, claimsVersion } = useAuth()
  const [profile, setProfile] = useState<ProfileState>({ status: 'loading', user: null })
  const readVersion = useRef(0)

  const refetch = useCallback(() => {
    const version = ++readVersion.current
    return getCurrentUser().then(result => {
      if (version === readVersion.current) {
        setProfile(result ? { status: 'ready', user: result } : { status: 'missing', user: null })
      }
    }, error => {
      if (version !== readVersion.current) return
      if (error instanceof ApiError && getDocumentApiBlock(error.status, error.code)) return
      const status = error instanceof ApiError ? error.status : 0
      setProfile({ status: status === 403 ? 'forbidden' : status === 503 ? 'unavailable' : 'error', user: null })
    })
  }, [])

  useEffect(() => {
    if (!isAuthenticated || !enabled) return
    void refetch()
    return () => { readVersion.current += 1 }
  }, [isAuthenticated, claimsVersion, enabled, refetch])

  const updateUser = async (input: UserSettingsInput) => {
    const result = await updateUserApi(input)
    readVersion.current += 1
    setProfile({ status: 'ready', user: result })
  }

  const uploadThumbnail = async (file: File) => {
    const result = await uploadThumbnailApi(file)
    readVersion.current += 1
    setProfile({ status: 'ready', user: result })
  }

  return (
    <UserProfileContext.Provider value={{ ...profile, refetch, updateUser, uploadThumbnail }}>
      {children}
    </UserProfileContext.Provider>
  )
}

export const useUserProfile = (): UserProfileContextValue => useContext(UserProfileContext)
