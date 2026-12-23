import { buildApiUrl, collectorApiBase, isTrustedApiUrl, userManagerApiBase } from './apiUrls'

type TokenProvider = (forceRefresh?: boolean) => Promise<string | null>

interface AuthSession {
  getToken: TokenProvider
  onUnauthorized?: () => void
  controller: AbortController
  refreshing?: Promise<string | null>
}

let authSession: AuthSession | undefined

export type DocumentApiBlock = 'required' | 'unavailable'

interface DocumentAccess {
  isPaused: () => boolean
  onBlocked: (reason: DocumentApiBlock) => void
}

let documentAccess: DocumentAccess | undefined

export const bindDocumentAccess = (access: DocumentAccess) => {
  documentAccess = access
  return () => {
    if (documentAccess === access) documentAccess = undefined
  }
}

const isDocumentRecoveryRequest = (url: URL, method?: string) => {
  const base = new URL(userManagerApiBase, window.location.origin)
  const prefix = base.pathname.replace(/\/+$/, '') + '/'
  if (url.origin !== base.origin || !url.pathname.startsWith(prefix)) return false
  const path = url.pathname.slice(prefix.length)
  return (method === 'GET' && (path === 'users/me/documents' || path === 'users/me/registration' ||
    /^documents\/(Terms|Privacy)\/versions\/\d+$/i.test(path))) ||
    (method === 'POST' && (path === 'users/me/document-actions' ||
      /^invitations\/(preview|accept|[\da-f-]+\/verify)$/i.test(path)))
}

export const bindApiSession = (getToken: TokenProvider, onUnauthorized?: () => void) => {
  const session = { getToken, onUnauthorized, controller: new AbortController() }
  authSession?.controller.abort()
  authSession = session
  return () => {
    session.controller.abort()
    if (authSession === session) authSession = undefined
  }
}

export class ApiError extends Error {
  readonly status: number
  readonly code?: string

  constructor(message: string, status: number, code?: string) {
    super(message)
    this.status = status
    this.code = code
  }
}

const requireRelogin = (session: AuthSession) => {
  if (!session.onUnauthorized) return
  session.controller.abort()
  session.onUnauthorized()
}

const authRequired = () => new ApiError('セッションを確認できません。再ログインしてください。', 401)

export const getDocumentApiBlock = (status: number, code?: string): DocumentApiBlock | null => {
  if (status === 403 && code === 'document_action_required') return 'required'
  if (status === 503 && code === 'documents_unavailable') return 'unavailable'
  return null
}

const responseError = async (response: Response, firebase: boolean): Promise<ApiError> => {
  const message = await response.text()
  const { status } = response
  let code: string | undefined
  if (response.headers.get('Content-Type')?.includes('json')) {
    try {
      const problem = JSON.parse(message) as { code?: unknown; detail?: unknown } | null
      if ((status === 400 || status === 413) && problem?.code === 'broadcast_input' && typeof problem.detail === 'string') {
        return new ApiError(problem.detail, status, problem.code)
      }
      if (typeof problem?.code === 'string') code = problem.code
    } catch {
      // JSON 形式でない応答も HTTP ステータスで扱う。
    }
  }
  if (!firebase && message) return new ApiError(message, status, code)
  if (status === 401) return authRequired()
  const blocked = getDocumentApiBlock(status, code)
  if (blocked) return new ApiError(blocked === 'required'
    ? '文書の確認が必要です。確認後に操作をやり直してください。'
    : '文書の対応状況を確認できませんでした。再試行してください。', status, code)
  if (status === 403) {
    return new ApiError(code === 'claims_stale'
      ? '権限情報が更新されています。権限を確認してからもう一度操作してください。'
      : 'この操作を行う権限がありません。', status, code)
  }
  if (status === 503) return new ApiError('サービスを一時的に利用できません。時間をおいて再試行してください。', status, code)
  return new ApiError('API リクエストに失敗しました。', status, code)
}

const refreshToken = (session: AuthSession) => {
  session.refreshing ??= session.getToken(true).catch(() => null).finally(() => {
    session.refreshing = undefined
  })
  return session.refreshing
}

const requestWithStatus = async <T>(
  path: string,
  init: RequestInit,
  requireAuth: boolean,
): Promise<{ status: number; data: T }> => {
  const target = /^[a-z][a-z\d+.-]*:|^\/\//i.test(path) ? path : buildApiUrl(collectorApiBase, path)
  const url = new URL(target, window.location.origin)
  const headers = new Headers(init.headers)
  headers.set('Accept', 'application/json')
  const session = requireAuth ? authSession : undefined
  const access = session ? documentAccess : undefined
  const recoveryRequest = access && isDocumentRecoveryRequest(url, init.method)
  const ensureDocumentAccess = () => {
    if (!recoveryRequest && access?.isPaused()) {
      throw new ApiError('文書の対応状況を確認してから操作してください。', 503, 'documents_unavailable')
    }
  }
  const sessionSignal = session?.controller.signal
  const signal = sessionSignal && init.signal ? AbortSignal.any([sessionSignal, init.signal]) : sessionSignal ?? init.signal
  const firebase = Boolean(session?.onUnauthorized)
  let token: string | null = null

  if (requireAuth) {
    if (!isTrustedApiUrl(url)) throw new Error('認証情報を送信できない API URL です。')
    if (!session) throw authRequired()
    signal?.throwIfAborted()
    ensureDocumentAccess()
    token = await session.getToken()
    signal?.throwIfAborted()
    if (!token) {
      requireRelogin(session)
      throw authRequired()
    }
  }

  const send = async () => {
    ensureDocumentAccess()
    if (token) headers.set('Authorization', `Bearer ${token}`)
    try {
      return await fetch(url.href, {
        ...init,
        headers: new Headers(headers),
        ...(session && { signal, cache: 'no-store', redirect: 'error' }),
      })
    } catch (error) {
      if (!session) throw error
      signal?.throwIfAborted()
      throw new ApiError('サービスに接続できません。時間をおいて再試行してください。', 503)
    }
  }

  let response = await send()
  let error = response.ok ? null : await responseError(response, firebase)
  signal?.throwIfAborted()

  if (session?.onUnauthorized && error &&
      (error.status === 401 || (error.status === 403 && error.code === 'claims_stale'))) {
    token = await refreshToken(session)
    signal?.throwIfAborted()
    if (!token && error.status === 401) requireRelogin(session)
    // 書き込みの再実行は、呼び出し側が結果を確認してから判断する。
    if (token && init.method === 'GET') {
      response = await send()
      error = response.ok ? null : await responseError(response, firebase)
      signal?.throwIfAborted()
      if (error?.status === 401) requireRelogin(session)
    } else if (token && error.status === 401 && !(recoveryRequest && error.code === 'authentication_required')) {
      error = new ApiError('認証情報を更新しました。処理状況を確認してから、必要に応じて再度操作してください。', 401)
    }
  }

  if (error) {
    const blocked = getDocumentApiBlock(error.status, error.code)
    if (blocked && !recoveryRequest && access && access === documentAccess) access.onBlocked(blocked)
    if (session?.onUnauthorized && recoveryRequest && error.status === 401 &&
        error.code === 'authentication_required') requireRelogin(session)
    throw error
  }
  const result = response.status === 204 ? null : await response.json() as T
  signal?.throwIfAborted()
  return { status: response.status, data: result as T }
}

const request = async <T>(path: string, init: RequestInit, requireAuth: boolean): Promise<T> =>
  (await requestWithStatus<T>(path, init, requireAuth)).data

export const httpClient = {
  requestWithStatus,

  get: <T>(path: string, requireAuth = true, signal?: AbortSignal) =>
    request<T>(path, { method: 'GET', signal }, requireAuth),

  post: <T>(path: string, body: unknown, requireAuth = true, options?: { headers?: Record<string, string>; signal?: AbortSignal }) =>
    request<T>(
      path,
      {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          ...options?.headers,
        },
        body: JSON.stringify(body),
        signal: options?.signal,
      },
      requireAuth,
    ),

  put: <T>(path: string, body: unknown, requireAuth = true) =>
    request<T>(
      path,
      {
        method: 'PUT',
        headers: {
          'Content-Type': 'application/json',
        },
        body: JSON.stringify(body),
      },
      requireAuth,
    ),

  patch: <T>(path: string, body: unknown, requireAuth = true) =>
    request<T>(
      path,
      {
        method: 'PATCH',
        headers: {
          'Content-Type': 'application/json',
        },
        body: JSON.stringify(body),
      },
      requireAuth,
    ),

  delete: <T>(path: string, requireAuth = true, options?: { headers?: Record<string, string>; signal?: AbortSignal }) =>
    request<T>(path, { method: 'DELETE', ...options }, requireAuth),

  /** multipart/form-data を送信する（Content-Type はブラウザが自動付与） */
  postForm: <T>(path: string, formData: FormData, requireAuth = true) =>
    request<T>(path, { method: 'POST', body: formData }, requireAuth),
}
