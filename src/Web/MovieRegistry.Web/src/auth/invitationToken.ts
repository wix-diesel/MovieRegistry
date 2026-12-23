export const invitationPath = '/invite/accept'
const storageKey = 'movie-registry-invitation-redirect'
const redirectLifetimeMs = 10 * 60 * 1000
const tokenPattern = /^[a-zA-Z0-9_-]{43}$/

let token: string | null = null
let owner: string | null = null
let invalidLink = false

export const clearInvitationRedirect = () => {
  try {
    sessionStorage.removeItem(storageKey)
  } catch {
    // ストレージを利用できない場合はメモリ内の招待だけを扱う。
  }
}

export const clearInvitationToken = () => {
  token = null
  owner = null
  invalidLink = false
  clearInvitationRedirect()
}

export const captureInvitationToken = () => {
  const { pathname, search, hash } = window.location
  const isInvite = /^\/invite\/accept\/?$/i.test(pathname)
  let restored: unknown
  if (pathname === '/login') {
    try {
      restored = JSON.parse(sessionStorage.getItem(storageKey) ?? 'null') as unknown
    } catch {
      // 破損した値は破棄する。
    }
  }
  clearInvitationToken()

  if (isInvite && (hash || search || pathname !== invitationPath)) {
    window.history.replaceState(window.history.state, '', invitationPath)
    const values = new URLSearchParams(hash.slice(1)).getAll('token')
    if (values.length === 1 && tokenPattern.test(values[0])) token = values[0]
    else invalidLink = Boolean(hash || search)
  } else if (restored && typeof restored === 'object' &&
      'token' in restored && typeof restored.token === 'string' && tokenPattern.test(restored.token) &&
      'expiresAt' in restored && typeof restored.expiresAt === 'number' &&
      restored.expiresAt > Date.now() && restored.expiresAt <= Date.now() + redirectLifetimeMs) {
    token = restored.token
  }
}

export const getInvitationToken = (uid?: string | null) => owner === null || owner === uid ? token : null

export const getInvitationTokenIssue = (uid: string | null) => {
  if (invalidLink) return '招待リンクが無効です。管理者から届いたリンクを確認してください。'
  if (owner !== null && owner !== uid) return 'この招待を開いたアカウントでログインし直してください。'
  return null
}

export const claimInvitationToken = (uid: string) => {
  const current = getInvitationToken(uid)
  if (current) owner = uid
  return current
}

export const rememberInvitationRedirect = () => {
  const current = getInvitationToken()
  if (current) {
    sessionStorage.setItem(storageKey, JSON.stringify({ token: current, expiresAt: Date.now() + redirectLifetimeMs }))
  }
}

export const initializeInvitationLocation = () => {
  captureInvitationToken()
  window.addEventListener('hashchange', () => {
    if (window.location.pathname === invitationPath && window.location.hash) {
      // 同じページで招待リンクを開いた場合も、初期化時に URL を消去する。
      window.location.reload()
    }
  })
}
