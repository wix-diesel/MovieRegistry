import { useEffect } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useDocumentAccess } from '../auth/documentAccess'
import { AuthLayout } from '../components/auth/AuthLayout'
import { DocumentRecoveryContent } from '../components/documents/DocumentRecoveryDialog'
import { documentRecoveryTitle } from '../components/documents/documentRecoveryTitle'
import { safeReturnPath } from '../components/routing/returnPath'

export function DocumentActionPage() {
  const { state, canLoadProfile } = useDocumentAccess()
  const location = useLocation()
  const navigate = useNavigate()
  const from = safeReturnPath(location.state?.from)

  useEffect(() => {
    if (canLoadProfile) void navigate(from, { replace: true })
  }, [canLoadProfile, from, navigate])

  return (
    <AuthLayout title={documentRecoveryTitle(state)}>
      <DocumentRecoveryContent />
    </AuthLayout>
  )
}
