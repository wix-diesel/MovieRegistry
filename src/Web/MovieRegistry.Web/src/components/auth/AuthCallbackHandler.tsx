import { useEffect, useRef } from 'react'
import { matchPath, useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '../../auth/AuthProvider'
import { useDocumentAccess } from '../../auth/documentAccess'
import { documentChecksEnabled } from '../../deploymentConfig'
import { clearInvitationToken, getInvitationToken, invitationPath } from '../../auth/invitationToken'
import { completeLoginFlowMetric } from '../../services/analyticsService'
import { documentVersionPath, safeReturnPath, takeLoginReturn } from '../routing/returnPath'

export const AuthCallbackHandler = () => {
  const { isAuthenticated, isLoading, appUserId, roles } = useAuth()
  const { state: documentState } = useDocumentAccess()
  const location = useLocation()
  const navigate = useNavigate()
  const loggedRef = useRef(false)
  const loginTarget = useRef<{ key: string; path: string } | null>(null)
  const canRead = roles.length > 0

  useEffect(() => {
    if (location.pathname !== invitationPath && location.pathname !== '/login') clearInvitationToken()
    if (isLoading || !isAuthenticated) return
    if (!loggedRef.current) {
      loggedRef.current = true
      completeLoginFlowMetric()
    }

    if (location.pathname === '/login') {
      if (loginTarget.current?.key !== location.key) {
        const remembered = takeLoginReturn()
        const path = safeReturnPath(getInvitationToken()
          ? invitationPath
          : location.state?.from ?? remembered)
        loginTarget.current = {
          key: location.key,
          path: !canRead && path !== invitationPath && !matchPath(documentVersionPath, path)
            ? '/registration-pending'
            : path,
        }
      }
      const target = loginTarget.current.path
      if (documentChecksEnabled && appUserId && target !== invitationPath && target !== '/registration-pending') {
        if (documentState.kind === 'idle' || documentState.kind === 'checking') {
          return
        }
        if (documentState.kind !== 'ready' || documentState.status.requiredActions.length > 0) {
          void navigate('/document-actions', { replace: true, state: { from: target } })
          return
        }
      }
      void navigate(target, { replace: true })
    }
  }, [isAuthenticated, isLoading, appUserId, canRead, documentState, location, navigate])

  return null
}
