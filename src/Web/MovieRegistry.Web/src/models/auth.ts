import type { AppRole } from '../auth/roles'

export type FirebaseLoginProvider = 'google' | 'microsoft'
export type FirebaseLogin = FirebaseLoginProvider | { email: string; password: string }

export interface AuthSession {
  isAuthenticated: boolean
  isLoading: boolean
  accessToken: string | null
  accountName: string | null
  userId: string | null
  roles: string[]
  firebaseUid: string | null
  appUserId: string | null
  role: AppRole | null
  claimsVersion: number | null
  authError: string | null
}

export interface AuthContextValue extends AuthSession {
  reauthenticationRequired?: boolean
  login: (method?: FirebaseLogin) => Promise<void>
  logout: () => Promise<void>
  getIdToken: (forceRefresh?: boolean) => Promise<string | null>
}

export const signedOutAuthFields = {
  firebaseUid: null,
  appUserId: null,
  role: null,
  claimsVersion: null,
  authError: null,
  getIdToken: async () => null,
} as const
