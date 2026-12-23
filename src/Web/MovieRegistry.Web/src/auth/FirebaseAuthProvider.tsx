import { useCallback, useEffect, useState } from 'react'
import type { PropsWithChildren } from 'react'
import {
  GoogleAuthProvider,
  onIdTokenChanged,
  signInWithEmailAndPassword,
  signInWithPopup,
  signInWithRedirect,
  signOut,
} from 'firebase/auth'
import type { Auth, ParsedToken, User } from 'firebase/auth'
import type { AuthSession, FirebaseLogin } from '../models/auth'
import { passwordLoginEnabled } from '../deploymentConfig'
import { AuthProvider } from './AuthProvider'
import { firebaseSignInError, firebaseUsesPopup, startFirebaseAuth } from './firebaseAuth'
import { clearInvitationToken } from './invitationToken'
import { APP_ROLES } from './roles'

const readClaims = ({ app_user_id, claims_version, role }: ParsedToken = {}) => ({
  appUserId: typeof app_user_id === 'string' &&
    /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(app_user_id) &&
    app_user_id !== '00000000-0000-0000-0000-000000000000' ? app_user_id : null,
  claimsVersion: typeof claims_version === 'number' &&
    Number.isSafeInteger(claims_version) && claims_version > 0 ? claims_version : null,
  role: role === APP_ROLES.user || role === APP_ROLES.writer || role === APP_ROLES.admin
    ? role : null,
})

type Session = { user: User | null; claims: ReturnType<typeof readClaims> }

export default function FirebaseAuthProvider({ children }: PropsWithChildren) {
  const [auth, setAuth] = useState<Auth | null>(null)
  const [session, setSession] = useState<Session | null>(null)
  const [authError, setAuthError] = useState<string | null>(null)
  const [unavailable, setUnavailable] = useState(false)

  useEffect(() => {
    let active = true
    let eventVersion = 0
    let unsubscribe: (() => void) | undefined
    void startFirebaseAuth().then(({ auth: client, redirectError }) => {
      if (!active) return
      setAuth(client)
      setAuthError(redirectError)

      unsubscribe = onIdTokenChanged(client, async (user) => {
        const version = ++eventVersion
        if (!user) {
          setSession({ user: null, claims: readClaims() })
          return
        }

        setSession((previous) => previous?.user === user ? previous : null)

        try {
          const result = await user.getIdTokenResult()
          if (active && version === eventVersion && client.currentUser === user) {
            if (result.signInProvider === 'microsoft.com') {
              setSession({ user: null, claims: readClaims() })
              setAuthError('Microsoft ログインは終了しました。別の方法でログインしてください。')
              return
            }
            setSession({ user, claims: readClaims(result.claims) })
            setAuthError(null)
          }
        } catch {
          if (active && version === eventVersion && client.currentUser === user) {
            setSession({ user, claims: readClaims() })
            setAuthError('認証情報を取得できませんでした。サインインし直してください。')
          }
        }
      })
    }).catch(() => {
      if (active) setUnavailable(true)
    })

    return () => {
      active = false
      unsubscribe?.()
    }
  }, [])

  const user = session?.user ?? null
  const { appUserId, claimsVersion, role } = session?.claims ?? readClaims()

  const getIdToken = useCallback(async (forceRefresh?: boolean): Promise<string | null> => {
    if (!auth || !user || auth.currentUser !== user) return null

    try {
      const token = await user.getIdToken(forceRefresh)
      return auth.currentUser === user ? token : null
    } catch {
      return null
    }
  }, [auth, user])

  const login = useCallback(async (method?: FirebaseLogin) => {
    if (!auth || !method) throw new Error('サインイン方法を選択してください。')

    setAuthError(null)
    if (typeof method === 'object') {
      if (!passwordLoginEnabled) throw new Error('このサインイン方法は利用できません。')
      try {
        await signInWithEmailAndPassword(auth, method.email, method.password)
      } catch {
        throw new Error('サインインできませんでした。入力内容を確認して再度お試しください。')
      }
      return
    }

    const identityProvider = new GoogleAuthProvider()
    try {
      if (firebaseUsesPopup) {
        await signInWithPopup(auth, identityProvider)
      } else {
        await signInWithRedirect(auth, identityProvider)
      }
    } catch (error) {
      // eslint-disable-next-line preserve-caught-error -- SDK の例外に含まれる認証情報を呼び出し元へ渡さない。
      throw new Error(firebaseSignInError(error))
    }
  }, [auth])

  const logout = useCallback(async () => {
    if (!auth) return

    clearInvitationToken()
    setAuthError(null)
    try {
      await signOut(auth)
    } catch {
      setAuthError('ログアウトできませんでした。再度お試しください。')
    }
  }, [auth])

  if (unavailable) {
    return <p role="alert">Firebase の設定を確認してください。ログインを停止しています。</p>
  }

  const state: AuthSession = {
    isAuthenticated: user !== null,
    isLoading: session === null,
    accessToken: null,
    accountName: user?.displayName ?? null,
    userId: appUserId,
    roles: role && appUserId && claimsVersion ? [role] : [],
    firebaseUid: user?.uid ?? null,
    appUserId,
    role,
    claimsVersion,
    authError,
  }

  return (
    <AuthProvider value={{ ...state, login, logout, getIdToken }}>
      {children}
    </AuthProvider>
  )
}
