import { useEffect, useRef } from 'react'
import { matchPath, useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '../../auth/AuthProvider'
import { clearInvitationToken, getInvitationToken, invitationPath } from '../../auth/invitationToken'
import { completeLoginFlowMetric } from '../../services/analyticsService'
import { documentVersionPath, safeReturnPath, takeLoginReturn } from '../routing/returnPath'

export const AuthCallbackHandler = () => {
  const { isAuthenticated, isLoading, roles } = useAuth()
  const location = useLocation()
  const navigate = useNavigate()
  const loggedRef = useRef(false)
  const loginLocation = useRef<string | null>(null)
  const canRead = roles.length > 0

  useEffect(() => {
    if (location.pathname !== invitationPath && location.pathname !== '/login') clearInvitationToken()
    if (isLoading || !isAuthenticated) return
    if (!loggedRef.current) {
      loggedRef.current = true
      completeLoginFlowMetric()
    }

    if (location.pathname === '/login' && loginLocation.current !== location.key) {
      loginLocation.current = location.key
      const remembered = takeLoginReturn()
      const path = safeReturnPath(getInvitationToken()
        ? invitationPath
        : location.state?.from ?? remembered)
      const target = !canRead && path !== invitationPath && !matchPath(documentVersionPath, path)
        ? '/registration-pending'
        : path
      void navigate(target, { replace: true })
    }
  }, [isAuthenticated, isLoading, canRead, location, navigate])

  return null
}
