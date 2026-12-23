// @vitest-environment-options {"url":"https://ui.staging.example.invalid"}
import React, { StrictMode } from 'react'
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import type { ParsedToken, User } from 'firebase/auth'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AuthContextValue } from '../../src/models/auth'

type TestUser = Pick<User, 'uid' | 'displayName' | 'getIdToken' | 'getIdTokenResult'>
type TokenListener = (user: TestUser | null) => void

const sdk = vi.hoisted(() => ({
  client: { currentUser: null as TestUser | null },
  listeners: new Set<TokenListener>(),
  initializeApp: vi.fn(),
  initializeAuth: vi.fn(),
  localPersistence: Symbol(),
  redirectResolver: Symbol(),
  getRedirectResult: vi.fn(),
  onIdTokenChanged: vi.fn(),
  signInWithEmailAndPassword: vi.fn(),
  signInWithPopup: vi.fn(),
  signInWithRedirect: vi.fn(),
  signOut: vi.fn(),
}))

vi.mock('firebase/app', () => ({ initializeApp: sdk.initializeApp }))
vi.mock('firebase/auth', () => ({
  initializeAuth: sdk.initializeAuth,
  browserLocalPersistence: sdk.localPersistence,
  browserPopupRedirectResolver: sdk.redirectResolver,
  getRedirectResult: sdk.getRedirectResult,
  onIdTokenChanged: sdk.onIdTokenChanged,
  signInWithEmailAndPassword: sdk.signInWithEmailAndPassword,
  signInWithPopup: sdk.signInWithPopup,
  signInWithRedirect: sdk.signInWithRedirect,
  signOut: sdk.signOut,
  GoogleAuthProvider: class { providerId = 'google.com' },
}))


const appUserId = '00000000-0000-0000-0000-000000000001'
const approved = { app_user_id: appUserId, role: 'Writer', claims_version: 1 }
const tokenResult = (claims: ParsedToken): Awaited<ReturnType<User['getIdTokenResult']>> => ({
  claims,
  token: 'test-id-token',
  authTime: '',
  issuedAtTime: '',
  expirationTime: '',
  signInProvider: 'google.com',
  signInSecondFactor: null,
})
const createUser = (uid: string, claims: ParsedToken = approved) => ({
  uid,
  displayName: 'テストユーザー',
  getIdToken: vi.fn<User['getIdToken']>().mockResolvedValue('test-id-token'),
  getIdTokenResult: vi.fn<User['getIdTokenResult']>().mockResolvedValue(tokenResult(claims)),
})

const changeUser = (user: TestUser | null) => {
  sdk.client.currentUser = user
  sdk.listeners.forEach((observe) => observe(user))
}

let authState: AuthContextValue

const mountProvider = async ({ withApp = false } = {}) => {
  const { default: FirebaseAuthProvider } = await import('../../src/auth/FirebaseAuthProvider')
  const { useAuth } = await import('../../src/auth/AuthProvider')
  const App = withApp ? (await import('../../src/App')).default : null
  const Probe = () => {
    authState = useAuth()
    return null
  }
  return render(
    <StrictMode>
      <FirebaseAuthProvider>
        <Probe />
        {App && <MemoryRouter initialEntries={['/movies']}><App /></MemoryRouter>}
      </FirebaseAuthProvider>
    </StrictMode>,
  )
}

beforeEach(() => {
  vi.resetModules()
  vi.resetAllMocks()
  sdk.client.currentUser = null
  sdk.listeners.clear()
  sdk.initializeApp.mockReturnValue({})
  sdk.initializeAuth.mockReturnValue(sdk.client)
  sdk.getRedirectResult.mockResolvedValue(null)
  sdk.signInWithRedirect.mockResolvedValue(undefined)
  sdk.onIdTokenChanged.mockImplementation((_, observe: TokenListener) => {
    sdk.listeners.add(observe)
    void Promise.resolve().then(() => {
      if (sdk.listeners.has(observe)) observe(sdk.client.currentUser)
    })
    return () => sdk.listeners.delete(observe)
  })
  sdk.signOut.mockImplementation(async () => changeUser(null))
  vi.stubEnv('VITE_FIREBASE_API_KEY', 'development-fixture')
  vi.stubEnv('VITE_FIREBASE_APP_ID', 'development-fixture')
  vi.stubEnv('VITE_FIREBASE_PROJECT_ID', 'development-fixture')
  vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'development-fixture.firebaseapp.com')
  vi.stubEnv('VITE_FIREBASE_SIGN_IN_METHOD', '')
})

afterEach(() => {
  vi.unstubAllEnvs()
  vi.unstubAllGlobals()
})

describe('Firebase 認証', () => {
  it.each([false, undefined, 'true'])('hides password login for invalid or disabled runtime config (%s)', async (flag) => {
    vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'runtime')
    vi.stubEnv('VITE_ENABLE_PASSWORD_LOGIN', 'true')
    vi.stubGlobal('movieRegistryDeployment', {
      firebaseAuthDomain: 'ui.staging.example.invalid', passwordLoginEnabled: flag,
    })
    await mountProvider({ withApp: true })
    expect(await screen.findByRole('button', { name: 'Sign in with Google' })).toBeEnabled()
    expect(screen.queryByLabelText('メールアドレス')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Microsoft でログイン' })).toBeNull()
    await expect(authState.login({ email: 'fixture@example.test', password: 'fixture' })).rejects.toThrow()
    expect(sdk.signInWithEmailAndPassword).not.toHaveBeenCalled()
  })

  it('uses the shared Firebase session and prevents overlapping submissions', async () => {
    vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'runtime')
    vi.stubGlobal('movieRegistryDeployment', {
      firebaseAuthDomain: 'ui.staging.example.invalid', passwordLoginEnabled: true,
    })
    const pending = Promise.withResolvers<void>()
    const user = createUser('password-uid')
    sdk.signInWithEmailAndPassword.mockImplementationOnce(async () => {
      await pending.promise
      changeUser(user)
    })
    await mountProvider({ withApp: true })
    const submit = await screen.findByRole('button', { name: 'ログイン', exact: true })
    const password = screen.getByLabelText('パスワード')
    fireEvent.change(screen.getByLabelText('メールアドレス'), { target: { value: 'fixture@example.test' } })
    fireEvent.change(password, { target: { value: 'fixture' } })
    const form = submit.closest('form')!
    fireEvent.submit(form)
    fireEvent.submit(form)
    expect(password).toHaveValue('')
    expect(submit).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Sign in with Google' })).toBeDisabled()
    expect(sdk.signInWithEmailAndPassword).toHaveBeenCalledExactlyOnceWith(sdk.client, 'fixture@example.test', 'fixture')

    await act(async () => pending.resolve())
    await waitFor(() => expect(authState).toMatchObject({
      isAuthenticated: true, firebaseUid: 'password-uid', appUserId, role: 'Writer',
    }))
    expect(await authState.getIdToken(true)).toBe('test-id-token')
    expect(user.getIdToken).toHaveBeenCalledWith(true)
    await act(async () => authState.logout())
    await waitFor(() => expect(authState.isAuthenticated).toBe(false))
    expect(await authState.getIdToken()).toBeNull()
  })

  it.each(['auth/invalid-email', 'auth/user-not-found', 'auth/wrong-password', 'auth/user-disabled'])(
    'uses the same redacted error for password failure %s', async (code) => {
      vi.stubEnv('DEV', true)
      vi.stubEnv('VITE_ENABLE_PASSWORD_LOGIN', 'true')
      sdk.signInWithEmailAndPassword.mockRejectedValue({ code, message: 'private fixture details' })
      await mountProvider({ withApp: true })
      await screen.findByRole('button', { name: 'ログイン', exact: true })
      fireEvent.change(screen.getByLabelText('メールアドレス'), { target: { value: 'fixture@example.test' } })
      fireEvent.change(screen.getByLabelText('パスワード'), { target: { value: 'fixture' } })
      fireEvent.submit(screen.getByRole('button', { name: 'ログイン', exact: true }).closest('form')!)
      expect(await screen.findByText('サインインできませんでした。入力内容を確認して再度お試しください。')).toBeVisible()
      expect(screen.queryByText('private fixture details')).toBeNull()
    },
  )

  it('復元結果と初回の認証通知を待ち、StrictMode でも SDK を一度だけ初期化する', async () => {
    const redirect = Promise.withResolvers<null>()
    sdk.getRedirectResult.mockReturnValue(redirect.promise)
    const { unmount } = await mountProvider({ withApp: true })

    expect(authState.isLoading).toBe(true)
    expect(screen.getByRole('status')).toHaveTextContent('認証状態を復元')
    expect(screen.queryByRole('button', { name: 'Microsoft でログイン' })).toBeNull()
    expect(sdk.onIdTokenChanged).not.toHaveBeenCalled()
    expect(await authState.getIdToken?.()).toBeNull()

    await act(async () => redirect.resolve(null))
    await waitFor(() => expect(authState.isLoading).toBe(false))
    expect(screen.getByRole('button', { name: 'Sign in with Google' })).toBeInTheDocument()
    expect(sdk.initializeApp).toHaveBeenCalledExactlyOnceWith({
      apiKey: 'development-fixture', appId: 'development-fixture',
      projectId: 'development-fixture', authDomain: 'development-fixture.firebaseapp.com',
    })
    expect(sdk.initializeAuth).toHaveBeenCalledExactlyOnceWith(expect.anything(), {
      persistence: sdk.localPersistence, popupRedirectResolver: sdk.redirectResolver,
    })
    expect(sdk.getRedirectResult).toHaveBeenCalledExactlyOnceWith(sdk.client)
    expect(sdk.listeners.size).toBe(1)
    unmount()
    expect(sdk.listeners.size).toBe(0)
  }, 15_000)

  it('開発用ポップアップで Google の認証状態を反映する', async () => {
    vi.stubEnv('DEV', true)
    vi.stubEnv('VITE_FIREBASE_SIGN_IN_METHOD', 'popup')
    sdk.signInWithPopup.mockImplementation(async () => changeUser(createUser('popup-user')))
    await act(async () => {
      await mountProvider()
    })

    await waitFor(() => expect(authState.isLoading).toBe(false))
    await act(async () => {
      await authState.login('google')
    })
    await waitFor(() => expect(authState).toMatchObject({ isAuthenticated: true, firebaseUid: 'popup-user' }))
    expect(sdk.signInWithPopup).toHaveBeenCalledExactlyOnceWith(
      sdk.client, expect.objectContaining({ providerId: 'google.com' }),
    )
    expect(sdk.getRedirectResult).not.toHaveBeenCalled()
    expect(sdk.signInWithRedirect).not.toHaveBeenCalled()
  })

  it('Google のログイン開始とリダイレクト後の認証状態を反映する', async () => {
    const name = 'Sign in with Google'
    const providerId = 'google.com'
    const { unmount } = await mountProvider({ withApp: true })
    fireEvent.click(await screen.findByRole('button', { name }))
    await waitFor(() => expect(sdk.signInWithRedirect).toHaveBeenCalledWith(
      sdk.client, expect.objectContaining({ providerId }),
    ))
    unmount()

    vi.resetModules()
    sdk.getRedirectResult.mockImplementationOnce(async () => {
      const user = createUser('firebase-uid')
      user.getIdTokenResult.mockResolvedValue(tokenResult({ ...approved, firebase: { sign_in_provider: providerId } }))
      sdk.client.currentUser = user
      return { user, providerId, accessToken: 'oauth-test-fixture' }
    })
    await mountProvider()
    await waitFor(() => expect(authState.isAuthenticated).toBe(true))

    expect(authState).toMatchObject({
      firebaseUid: 'firebase-uid', appUserId,
      role: 'Writer', claimsVersion: 1, userId: appUserId, roles: ['Writer'], accessToken: null,
    })
    expect(await authState.getIdToken?.()).toBe('test-id-token')
    const { httpClient } = await import('../../src/services/httpClient')
    const { userManagerClient } = await import('../../src/services/userManagerClient')
    const fetchMock = vi.fn<typeof fetch>().mockImplementation(async () => new Response('{}'))
    vi.stubGlobal('fetch', fetchMock)
    await httpClient.get('/countries')
    expect(new Headers(fetchMock.mock.calls[0][1]?.headers).get('Authorization')).toBe('Bearer test-id-token')
    await userManagerClient.get('/users/me')
    expect(new Headers(fetchMock.mock.calls[1][1]?.headers).get('Authorization')).toBe('Bearer test-id-token')
    for (const storage of [localStorage, sessionStorage]) {
      expect(Object.values(storage).join(' ')).not.toMatch(/test-id-token|oauth-test-fixture/)
    }
  })

  it.each([
    [{}, null],
    [{ role: 'Admin', app_user_id: 'invalid', claims_version: '1' }, 'Admin'],
  ])('ロールなし・不完全な Claims では招待前として扱い、ログアウトできる (%j)', async (claims, role) => {
    sdk.client.currentUser = createUser('uninvited-uid', claims)
    vi.stubGlobal('fetch', vi.fn<typeof fetch>(async input => String(input).endsWith('/users/me/registration')
      ? Response.json({ status: 'NotRegistered', invitationId: null, mailboxVerified: false })
      : Response.json({ code: 'profile_not_found' }, { status: 404 })))
    await mountProvider({ withApp: true })
    expect(await screen.findByRole('link', { name: '招待を確認' })).toBeInTheDocument()
    expect(authState).toMatchObject({
      isAuthenticated: true, firebaseUid: 'uninvited-uid', appUserId: null,
      role, roles: [], claimsVersion: null,
    })
    expect(await authState.getIdToken?.()).toBe('test-id-token')
    fireEvent.click(screen.getByRole('button', { name: 'ログアウト' }))
    expect(await screen.findByRole('button', { name: 'Sign in with Google' })).toBeInTheDocument()
    expect(sdk.signOut).toHaveBeenCalledExactlyOnceWith(sdk.client)
    expect(await authState.getIdToken?.()).toBeNull()
    expect(authState.firebaseUid).toBeNull()
  })

  it('トークン更新通知で Claims を更新し、API 用トークンは毎回 SDK から取得する', async () => {
    const user = createUser('first-uid')
    sdk.client.currentUser = user
    await mountProvider()
    await waitFor(() => expect(authState.role).toBe('Writer'))

    user.getIdToken.mockResolvedValue('refreshed-test-token')
    user.getIdTokenResult.mockResolvedValue(tokenResult({ ...approved, role: 'User', claims_version: 2 }))
    await act(async () => changeUser(user))
    expect(authState).toMatchObject({ isLoading: false, role: 'User', claimsVersion: 2, roles: ['User'] })
    expect(await authState.getIdToken?.(true)).toBe('refreshed-test-token')
    expect(user.getIdToken).toHaveBeenLastCalledWith(true)
    expect(await authState.getIdToken()).toBe('refreshed-test-token')
  })

  it('保存済みの Microsoft セッションから権限やトークンを復元しない', async () => {
    const user = createUser('old-uid')
    user.getIdTokenResult.mockResolvedValue({ ...tokenResult(approved), signInProvider: 'microsoft.com' })
    sdk.client.currentUser = user
    await mountProvider()
    await waitFor(() => expect(authState.authError).toContain('Microsoft'))
    expect(authState).toMatchObject({ isAuthenticated: false, firebaseUid: null, roles: [] })
    expect(await authState.getIdToken()).toBeNull()
  })

  it('別タブからアカウントが変わると、処理中の旧 Claims と旧トークンを破棄する', async () => {
    const first = createUser('first-uid')
    sdk.client.currentUser = first
    await mountProvider()
    await waitFor(() => expect(authState.firebaseUid).toBe(first.uid))

    const pendingClaims = Promise.withResolvers<ReturnType<typeof tokenResult>>()
    const pendingToken = Promise.withResolvers<string>()
    first.getIdTokenResult.mockReturnValueOnce(pendingClaims.promise)
    first.getIdToken.mockReturnValueOnce(pendingToken.promise)
    await act(async () => changeUser(first))
    const oldToken = authState.getIdToken()

    const nextClaims = Promise.withResolvers<ReturnType<typeof tokenResult>>()
    const next = createUser('second-uid', {})
    next.getIdTokenResult.mockReturnValueOnce(nextClaims.promise)
    await act(async () => changeUser(next))
    expect(authState).toMatchObject({ isLoading: true, firebaseUid: null, roles: [] })
    expect(await authState.getIdToken()).toBeNull()

    await act(async () => nextClaims.resolve(tokenResult({})))
    await act(async () => pendingClaims.resolve(tokenResult({ ...approved, role: 'Admin' })))
    pendingToken.resolve('old-test-token')
    expect(await oldToken).toBeNull()
    expect(authState).toMatchObject({ firebaseUid: next.uid, appUserId: null, roles: [] })

    await act(async () => changeUser(null))
    expect(authState).toMatchObject({ isAuthenticated: false, firebaseUid: null, roles: [] })
    expect(await authState.getIdToken()).toBeNull()
  })

  it('リダイレクト失敗とログイン開始エラーには SDK の内部詳細を表示しない', async () => {
    sdk.getRedirectResult.mockRejectedValueOnce({ code: 'auth/redirect-cancelled-by-user', message: '内部詳細' })
    sdk.signInWithRedirect.mockRejectedValueOnce({ code: 'auth/network-request-failed', message: '内部詳細' })
    await mountProvider({ withApp: true })
    expect(await screen.findByRole('alert')).toHaveTextContent('キャンセルしました')
    fireEvent.click(screen.getByRole('button', { name: 'Sign in with Google' }))
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('通信状況'))
    expect(screen.queryByText('内部詳細')).toBeNull()
  })

  it('無効な設定の場合に Firebase を初期化せずログインを停止する', async () => {
    vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'https://invalid.example/path')
    await mountProvider({ withApp: true })
    expect(await screen.findByRole('alert')).toHaveTextContent('ログインを停止')
    expect(sdk.initializeApp).not.toHaveBeenCalled()
  })
})

describe('Firebase の実行環境', () => {
  it('開発環境で Firebase を起動する', async () => {
    vi.stubEnv('DEV', true)
    vi.stubEnv('PROD', false)
    const { ApplicationAuthProvider } = await import('../../src/auth/ApplicationAuthProvider')
    render(<ApplicationAuthProvider />)
    await waitFor(() => expect(sdk.initializeAuth).toHaveBeenCalledTimes(1))
  })

  it('配布ビルドで設定済みの HTTPS オリジンから Firebase を起動する', async () => {
    vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'ui.staging.example.invalid')
    vi.stubEnv('DEV', false)
    vi.stubEnv('PROD', true)
    const { ApplicationAuthProvider } = await import('../../src/auth/ApplicationAuthProvider')
    render(<ApplicationAuthProvider />)
    await waitFor(() => expect(sdk.initializeAuth).toHaveBeenCalledTimes(1))
  })

  it('TST ビルドで配置時の Firebase ドメインと API URL を使う', async () => {
    vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'runtime')
    vi.stubEnv('DEV', false)
    vi.stubEnv('PROD', true)
    const config = {
      firebaseAuthDomain: 'ui.staging.example.invalid',
      firebaseProjectId: 'runtime-fixture',
      firebaseApiKey: 'runtime-api-key',
      firebaseAppId: '1:123456:web:runtime',
      collectorUrl: 'https://collector.staging.example.invalid/api/v1',
      registerUrl: 'https://register.staging.example.invalid/api/v1',
      userManagerUrl: 'https://users.staging.example.invalid/api/v1',
    }
    vi.stubGlobal('movieRegistryDeployment', config)
    const { ApplicationAuthProvider } = await import('../../src/auth/ApplicationAuthProvider')
    const { collectorApiBase, registerApiBase, userManagerApiBase, isTrustedApiUrl } = await import('../../src/services/apiUrls')

    render(<ApplicationAuthProvider />)

    await waitFor(() => expect(sdk.initializeApp).toHaveBeenCalledWith({
      authDomain: config.firebaseAuthDomain,
      projectId: config.firebaseProjectId,
      apiKey: config.firebaseApiKey,
      appId: config.firebaseAppId,
    }))
    expect([collectorApiBase, registerApiBase, userManagerApiBase]).toEqual([config.collectorUrl, config.registerUrl, config.userManagerUrl])
    expect(isTrustedApiUrl(new URL(`${config.collectorUrl}/movies`))).toBe(true)
    expect(isTrustedApiUrl(new URL('https://localhost:7224/api/v1/movies'))).toBe(false)
  })

  it('配布ビルドを別オリジンで開くと認証を停止する', async () => {
    vi.stubEnv('VITE_FIREBASE_AUTH_DOMAIN', 'other.staging.example.invalid')
    vi.stubEnv('DEV', false)
    vi.stubEnv('PROD', true)
    const { ApplicationAuthProvider } = await import('../../src/auth/ApplicationAuthProvider')
    render(<ApplicationAuthProvider />)
    expect(await screen.findByRole('alert')).toHaveTextContent('Firebase の設定')
    expect(sdk.initializeApp).not.toHaveBeenCalled()
  })
})
