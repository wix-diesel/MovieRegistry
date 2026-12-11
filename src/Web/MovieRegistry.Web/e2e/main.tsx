import { StrictMode, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter, RouterProvider } from 'react-router-dom'
import App from '../src/App'
import { AuthProvider } from '../src/auth/AuthProvider'
import { clearInvitationToken, initializeInvitationLocation } from '../src/auth/invitationToken'
import '../src/index.css'
import type { TestIdentity } from './support/types'

const identityKey = 'movie-registry-e2e-user'
const loginKey = 'movie-registry-e2e-login-user'
const refreshKey = 'movie-registry-e2e-refresh-user'

const parseIdentity = (raw: string | null) => raw ? JSON.parse(raw) as TestIdentity | null : null
const tokenFor = (user: TestIdentity | null) => user ? `${user.scenarioId}:${user.id}:${user.role}` : null

initializeInvitationLocation()
const router = createBrowserRouter([{ path: '*', element: <App /> }])

export function TestApp() {
  const [user, setUser] = useState(() => parseIdentity(localStorage.getItem(identityKey)))
  const role = user && user.role !== 'None' ? user.role : null
  const token = tokenFor(user)

  return (
    <AuthProvider value={{
      isAuthenticated: user !== null,
      isLoading: false,
      accessToken: token,
      accountName: user?.name ?? null,
      userId: user?.id ?? null,
      roles: role ? [role] : [],
      authError: null,
      firebaseUid: user?.id ?? null,
      appUserId: role ? user?.id ?? null : null,
      role,
      claimsVersion: role ? 1 : null,
      getIdToken: async (forceRefresh) => {
          const raw = forceRefresh ? sessionStorage.getItem(refreshKey) : null
          if (raw === null) return token
          sessionStorage.removeItem(refreshKey)
          const updated = parseIdentity(raw)
          if (!updated || updated.id !== user?.id) return null
          localStorage.setItem(identityKey, JSON.stringify(updated))
          setUser(updated)
          return tokenFor(updated)
      },
      login: async () => {
        const raw = sessionStorage.getItem(loginKey)
        if (!raw) throw new Error('この E2E にはログイン用のテスト設定がありません。')
        sessionStorage.removeItem(loginKey)
        localStorage.setItem(identityKey, raw)
        location.assign('/login')
        await new Promise(() => {})
      },
      logout: async () => {
        clearInvitationToken()
        localStorage.removeItem(identityKey)
        location.assign('/login')
      },
    }}>
      <RouterProvider router={router} />
    </AuthProvider>
  )
}

createRoot(document.getElementById('root')!).render(<StrictMode><TestApp /></StrictMode>)
