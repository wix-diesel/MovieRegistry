import { matchPath } from 'react-router-dom'

export const documentVersionPath = '/documents/:kind/:version'
export const settingsDocumentPaths = { Terms: '/settings/terms', Privacy: '/settings/privacy' } as const

const allowedPaths = [
  '/top', '/dashboard', '/movies', '/movies/new', '/movies/:id', '/movies/:id/edit',
  '/series', '/series/new', '/series/:id', '/series/:id/edit',
  '/people', '/persons/new', '/persons/:id', '/persons/:id/edit', '/persons/:id/cast', '/persons/:id/crew',
  '/owned', '/owned/import', '/wishlist', '/tags/:id/movies', '/tags/:id/persons',
  '/settings', ...Object.values(settingsDocumentPaths), '/settings/oss-licenses', '/settings/tags',
  '/settings/movie-broadcasts', '/settings/movie-broadcasts/:taskId',
  '/settings/movie-registration', '/settings/movie-registration/:taskId', '/settings/user-management',
  '/announcements', '/announcements/:id',
  '/invite/accept', '/registration-pending', documentVersionPath,
]

export const safeReturnPath = (value: unknown): string => {
  if (typeof value !== 'string' || !/^\/[a-z0-9/_-]+$/i.test(value) || value.includes('//')) return '/top'
  return allowedPaths.some(path => matchPath(path, value)) ? value : '/top'
}

const loginReturnKey = 'movie-registry-login-return'

export const rememberLoginReturn = (value: unknown) => {
  try {
    sessionStorage.setItem(loginReturnKey, safeReturnPath(value))
  } catch {
    // ストレージを使えない場合もログインを続ける。
  }
}

export const takeLoginReturn = (): string | null => {
  try {
    const stored = sessionStorage.getItem(loginReturnKey)
    sessionStorage.removeItem(loginReturnKey)
    return stored === null ? null : safeReturnPath(stored)
  } catch {
    return null
  }
}
