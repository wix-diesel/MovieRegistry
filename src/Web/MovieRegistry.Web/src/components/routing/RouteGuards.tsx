import { Navigate, useLocation } from 'react-router-dom'
import { useRef, useState } from 'react'
import type { PropsWithChildren } from 'react'
import { useAuth } from '../../auth/AuthProvider'
import { useDocumentAccess } from '../../auth/documentAccess'
import { ADMIN_ROLES, READER_ROLES, WRITER_ROLES, hasAnyRole } from '../../auth/roles'
import { useUserProfile } from '../../contexts/UserProfileContext'
import { ForbiddenPanel, ProfileAccessNotice } from './ProfileAccessNotice'
import { safeReturnPath } from './returnPath'
import { DocumentRecoveryDialog } from '../documents/DocumentRecoveryDialog'

export const RequireAuth = ({ children, documentExempt = false }: PropsWithChildren<{ documentExempt?: boolean }>) => {
  const { isAuthenticated, isLoading } = useAuth()
  const location = useLocation()

  if (isLoading) {
    return null
  }

  if (!isAuthenticated) {
    return <Navigate to="/login" replace state={{ from: safeReturnPath(location.pathname) }} />
  }

  return documentExempt ? <>{children}</> : <RequireDocumentAccess>{children}</RequireDocumentAccess>
}

export const RedirectIfAuth = ({ children }: PropsWithChildren) => {
  const { isAuthenticated, isLoading } = useAuth()

  if (isLoading) {
    return null
  }

  return isAuthenticated ? null : <>{children}</>
}

export const RequireDocumentAccess = ({ children }: PropsWithChildren) => {
  const { roles } = useAuth()
  const { pathname, search } = useLocation()
  const { canEnterRoute, state } = useDocumentAccess()
  const route = pathname + search
  const [admitted, setAdmitted] = useState<string | null>(null)
  const returnFocus = useRef<HTMLElement | null>(null)

  if (canEnterRoute && admitted !== route) setAdmitted(route)

  if (roles.length === 0) return <>{children}</>
  if (state.kind === 'ready' && state.status.requiredActions.length === 0 &&
      !canEnterRoute && admitted !== route) {
    return <p role="status">文書の対応状況を確認しています…</p>
  }

  return (
    <>
      {(canEnterRoute || admitted === route) && (
        <div onFocusCapture={event => {
          if (event.target instanceof HTMLElement) returnFocus.current = event.target
        }}>{children}</div>
      )}
      {!canEnterRoute && <DocumentRecoveryDialog returnFocus={returnFocus} />}
    </>
  )
}

/** 指定したロールのいずれかを保持する場合のみ children を表示するガード */
const RequireRole = ({ allowed, current = false, children }: PropsWithChildren<{
  allowed: readonly string[]
  current?: boolean
}>) => {
  const { roles, isLoading, appUserId, claimsVersion } = useAuth()
  const { user, status } = useUserProfile()

  if (isLoading) {
    return null
  }

  if (roles.length === 0) {
    return <Navigate to="/registration-pending" replace />
  }

  if (!hasAnyRole(roles, allowed)) {
    return <ForbiddenPanel />
  }

  if (current) {
    if (status === 'missing') return <Navigate to="/invite/accept" replace />
    if (status !== 'ready') return <ProfileAccessNotice />
    if (user?.userId.toLowerCase() !== appUserId?.toLowerCase() ||
        user?.status !== 'Active' || !hasAnyRole(user.role ? [user.role] : [], allowed) ||
        user.claimsSync?.status !== 'Synced' ||
        user.claimsSync.desiredVersion !== claimsVersion || user.claimsSync.syncedVersion !== claimsVersion) {
      return <ForbiddenPanel />
    }
  }

  return <>{children}</>
}

/** 参照権限（User / Writer / Admin）を要求するガード */
export const RequireReader = ({ children }: PropsWithChildren) => (
  <RequireRole allowed={READER_ROLES}>{children}</RequireRole>
)

/** 編集権限（Writer / Admin）を要求するガード */
export const RequireWriter = ({ children }: PropsWithChildren) => (
  <RequireRole allowed={WRITER_ROLES} current>{children}</RequireRole>
)

/** 管理者権限（Admin）を要求するガード */
export const RequireAdmin = ({ children }: PropsWithChildren) => (
  <RequireRole allowed={ADMIN_ROLES} current>{children}</RequireRole>
)
