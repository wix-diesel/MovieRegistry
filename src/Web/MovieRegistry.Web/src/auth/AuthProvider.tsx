/* eslint-disable react-refresh/only-export-components */
import { createContext, useContext, useLayoutEffect, useRef, useState } from 'react'
import type { PropsWithChildren } from 'react'
import type { AuthContextValue } from '../models/auth'
import { signedOutAuthFields } from '../models/auth'
import { bindApiSession } from '../services/httpClient'

const AuthContext = createContext<AuthContextValue>({
  ...signedOutAuthFields,
  isAuthenticated: false,
  isLoading: false,
  accessToken: null,
  accountName: null,
  userId: null,
  roles: [],
  login: async () => {},
  logout: async () => {},
})

const AuthSessionProvider = ({ children, value }: PropsWithChildren<{ value: AuthContextValue }>) => {
  const [reauthenticationRequired, setReauthenticationRequired] = useState(false)
  const { getIdToken, isAuthenticated, isLoading } = value
  const tokenProvider = useRef(getIdToken)

  useLayoutEffect(() => {
    tokenProvider.current = getIdToken
  }, [getIdToken])

  useLayoutEffect(() => {
    if (isLoading || !isAuthenticated || reauthenticationRequired) return
    return bindApiSession(
      forceRefresh => tokenProvider.current(forceRefresh),
      () => setReauthenticationRequired(true),
    )
  }, [isAuthenticated, isLoading, reauthenticationRequired])

  return <AuthContext.Provider value={{ ...value, reauthenticationRequired }}>{children}</AuthContext.Provider>
}

export const AuthProvider = ({ children, value }: PropsWithChildren<{ value: AuthContextValue }>) => {
  const key = JSON.stringify([value.isAuthenticated, value.firebaseUid, value.appUserId])
  return <AuthSessionProvider key={key} value={value}>{children}</AuthSessionProvider>
}

export const useAuth = (): AuthContextValue => useContext(AuthContext)
