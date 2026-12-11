import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  approveInvitation, invitationError, isUnconfirmedInvitationWrite, issueMailboxChallenge,
  listInvitations, reissueInvitation, revokeInvitation,
} from '../../src/services/adminInvitationService'
import type { AdminInvitation } from '../../src/services/adminInvitationService'
import { ApiError, bindApiSession } from '../../src/services/httpClient'

const fetchApi = vi.fn<typeof fetch>()
const invitation: AdminInvitation = {
  invitationId: 'test-invitation',
  email: 't***@example.test',
  eTag: '"AAAAAAAAAAE="',
  initialRole: 'User',
  expiresAt: '2099-01-01T00:00:00Z',
  status: 'PendingApproval',
  targetUserId: null,
  candidateUid: 'test-uid',
}
const signal = () => new AbortController().signal

describe('adminInvitationService', () => {
  let release: () => void
  beforeEach(() => {
    fetchApi.mockReset()
    vi.stubGlobal('fetch', fetchApi)
    release = bindApiSession(async () => 'fixture', () => {})
  })
  afterEach(() => {
    release()
    vi.unstubAllGlobals()
  })

  it('uses the UserManager list query and sends authenticated requests without caching', async () => {
    fetchApi.mockResolvedValueOnce(Response.json({ items: [invitation], totalItems: 1 }))
    expect(await listInvitations(2, 20, 'PendingApproval', signal())).toEqual({ items: [invitation], totalItems: 1 })
    const [url, init] = fetchApi.mock.calls[0]
    expect(new URL(String(url)).pathname).toBe('/api/v1/admin/invitations')
    expect(new URL(String(url)).search).toBe('?page=2&pageSize=20&status=PendingApproval')
    expect(new Headers(init?.headers).get('authorization')).toBe('Bearer fixture')
    expect(init?.cache).toBe('no-store')
  })

  it('sends the original ETag and operation key and leaves bodyless operations empty', async () => {
    fetchApi.mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(Response.json({ invitationId: 'replacement' }))
      .mockResolvedValueOnce(Response.json({ email: 'fixture@example.test' }))
    await revokeInvitation(invitation, 'revoke-fixture', signal())
    await reissueInvitation(invitation, 'reissue-fixture', signal())
    await issueMailboxChallenge(invitation, 'mailbox-fixture', signal())

    const sends = fetchApi.mock.calls.map(([url, init]) => ({
      path: new URL(String(url)).pathname,
      method: init?.method,
      body: init?.body,
      key: new Headers(init?.headers).get('Idempotency-Key'),
      etag: new Headers(init?.headers).get('If-Match'),
    }))
    const target = '/api/v1/admin/invitations/test-invitation'
    expect(sends).toEqual([
      { path: target, method: 'DELETE', body: undefined, key: 'revoke-fixture', etag: invitation.eTag },
      { path: `${target}/reissue`, method: 'POST', body: undefined, key: 'reissue-fixture', etag: invitation.eTag },
      { path: `${target}/mailbox-challenge`, method: 'POST', body: undefined, key: 'mailbox-fixture', etag: invitation.eTag },
    ])
  })

  it('binds approval to the candidate and keeps failures distinct from a pending response', async () => {
    const proof = {
      verificationMethod: 'MailboxChallengeConfirmed',
      verificationBasis: 'InvitationMailbox',
    } as const
    fetchApi.mockResolvedValueOnce(Response.json({ code: 'authorization_unavailable' }, { status: 503 }))
      .mockResolvedValueOnce(Response.json({ status: 'PendingActivation' }, { status: 202 }))

    await expect(approveInvitation(invitation, proof, 'approve-fixture', signal())).rejects.toMatchObject({ status: 503 })
    expect(fetchApi).toHaveBeenCalledTimes(1)
    expect(await approveInvitation(invitation, proof, 'approve-fixture', signal())).toEqual({ status: 'PendingActivation' })
    expect(fetchApi.mock.calls[0][1]?.body).toBe(JSON.stringify({ candidateUid: 'test-uid', ...proof }))
    expect(new Headers(fetchApi.mock.calls[1][1]?.headers).get('If-Match')).toBe(invitation.eTag)
  })

  it('only treats ambiguous failures as eligible for retry with the same key', () => {
    expect(isUnconfirmedInvitationWrite(new TypeError())).toBe(true)
    expect(isUnconfirmedInvitationWrite(new ApiError('', 503))).toBe(true)
    expect(isUnconfirmedInvitationWrite(new ApiError('', 403, 'claims_stale'))).toBe(true)
    for (const status of [403, 410, 412]) {
      const error = new ApiError('fixture-private-response', status)
      expect(isUnconfirmedInvitationWrite(error)).toBe(false)
      expect(invitationError(error)).not.toContain(error.message)
    }
  })
})
