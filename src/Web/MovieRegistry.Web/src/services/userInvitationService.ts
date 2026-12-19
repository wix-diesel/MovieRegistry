import type { IssuedInvitation } from './adminInvitationService'
import { userManagerClient } from './userManagerClient'

export const getInvitationPermission = (signal: AbortSignal) =>
  userManagerClient.get<{ canInvite: boolean }>('/users/me/invitation-permission', signal)

export const issueUserInvitation = (email: string, key: string, signal: AbortSignal) =>
  userManagerClient.post<IssuedInvitation>('/users/me/invitations', { email }, {
    headers: { 'Idempotency-Key': key },
    signal: AbortSignal.any([signal, AbortSignal.timeout(15_000)]),
  })
