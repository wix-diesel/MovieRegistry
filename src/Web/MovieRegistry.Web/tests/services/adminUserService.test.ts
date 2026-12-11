import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { adminUserErrorMessage } from '../../src/components/usermanagement/adminUserFeedback'
import { changeFirebaseUser, getClaimsSync, getUsers, resyncClaims } from '../../src/services/adminUserService'
import { ApiError, bindApiSession } from '../../src/services/httpClient'

const fetchApi = vi.fn<typeof fetch>()
const eTag = '"AAAAAAAAAAE="'
const sync = { desiredVersion: 3, syncedVersion: 2, status: 'Unknown', pendingActions: 9, lastError: 'ReadBack_Claims' }
const user = { userId: 'target-user', role: 'User', eTag, claimsSync: sync, thumbnailUrl: null }

describe('Firebase admin user service', () => {
  let release: () => void

  beforeEach(() => {
    fetchApi.mockReset()
    vi.stubGlobal('fetch', fetchApi)
    release = bindApiSession(async () => 'fixture-only', () => {})
  })

  afterEach(() => {
    release()
    vi.unstubAllGlobals()
  })

  it('keeps the user version and sync data from the paged list', async () => {
    fetchApi.mockResolvedValueOnce(Response.json({ items: [user], totalItems: 1 }))
    await expect(getUsers(2, 20)).resolves.toMatchObject({ items: [user], totalItems: 1 })
    const [url, init] = fetchApi.mock.calls[0]
    expect(new URL(String(url)).pathname + new URL(String(url)).search).toBe('/api/v1/admin/users?page=2&pageSize=20')
    expect(new Headers(init?.headers).has('Authorization')).toBe(true)
    expect(init?.cache).toBe('no-store')
  })

  it('preserves acceptance and empty-delete statuses and sends the original ETag with each write', async () => {
    fetchApi.mockResolvedValueOnce(Response.json(user, { status: 202 }))
      .mockResolvedValueOnce(Response.json(user))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))

    await expect(changeFirebaseUser(user.userId, eTag, { kind: 'role', role: 'User' }))
      .resolves.toEqual({ status: 202, data: user })
    await expect(changeFirebaseUser(user.userId, eTag, { kind: 'status', status: 'Suspended' }))
      .resolves.toEqual({ status: 200, data: user })
    await expect(changeFirebaseUser(user.userId, eTag, { kind: 'delete' }))
      .resolves.toEqual({ status: 204, data: null })

    const path = '/api/v1/admin/users/target-user'
    expect(fetchApi.mock.calls.map(([url, init]) => [
      new URL(String(url)).pathname, init?.method, init?.body, new Headers(init?.headers).get('If-Match'),
    ])).toEqual([
      [path + '/role', 'PUT', '{"role":"User"}', eTag],
      [path + '/status', 'PUT', '{"status":"Suspended"}', eTag],
      [path, 'DELETE', undefined, eTag],
    ])
    const keys = fetchApi.mock.calls.map(([, init]) => new Headers(init?.headers).get('Idempotency-Key'))
    expect(keys.every(Boolean)).toBe(true)
    expect(new Set(keys).size).toBe(3)
  })

  it('reads sync details and requests a bodyless resync with a fresh operation key', async () => {
    fetchApi.mockResolvedValueOnce(Response.json(sync)).mockResolvedValueOnce(Response.json(sync, { status: 202 }))
      .mockResolvedValueOnce(Response.json(sync, { status: 202 }))

    await expect(getClaimsSync(user.userId)).resolves.toEqual(sync)
    await expect(resyncClaims(user.userId)).resolves.toEqual({ status: 202, data: sync })
    await resyncClaims(user.userId)
    const keys = fetchApi.mock.calls.map(([url, init], index) => {
      expect(new URL(String(url)).pathname).toBe('/api/v1/admin/users/target-user/claims-sync')
      expect(new URL(String(url)).search).toBe('')
      expect(init?.method).toBe(index ? 'POST' : 'GET')
      expect(init?.body).toBeUndefined()
      const headers = new Headers(init?.headers)
      expect(headers.has('If-Match')).toBe(false)
      return headers.get('Idempotency-Key')
    })
    expect(keys[0]).toBeNull()
    expect(keys.slice(1).every(Boolean)).toBe(true)
    expect(keys[1]).not.toBe(keys[2])
  })

  it.each([401, 403, 409, 412, 503, 500])('does not resend a write or render its raw error for HTTP %i', async status => {
    fetchApi.mockResolvedValueOnce(Response.json({ code: 'claims_stale', detail: 'private-fixture-text' }, { status }))
    await expect(changeFirebaseUser(user.userId, eTag, { kind: 'delete' })).rejects.toMatchObject({ status })
    expect(fetchApi).toHaveBeenCalledTimes(1)
    expect(adminUserErrorMessage(new ApiError('private-fixture-text', status, 'private-fixture-code'), true))
      .not.toMatch(/private-fixture/)
  })
})
