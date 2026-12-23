import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { DocumentVersion, UserDocumentStatus } from '../../src/models/document'
import { userManagerApiBase } from '../../src/services/apiUrls'
import { getCurrentUserDocumentStatus, getDocumentVersion } from '../../src/services/documentService'
import { ApiError, bindApiSession } from '../../src/services/httpClient'

const fetchApi = vi.fn<typeof fetch>()
const now = '2026-12-20T00:00:00Z'
const status: UserDocumentStatus = {
  serverTime: now,
  nextEffectiveAt: '2027-01-01T00:00:00Z',
  requiredActions: [{ kind: 'Privacy', version: 2, action: 'Acknowledge' }],
  documents: [
    { kind: 'Terms', status: 'NotRequired', currentVersion: 1, lastAction: null, initialExemptionVersion: 1, changes: [] },
    {
      kind: 'Privacy', status: 'Required', currentVersion: 2, lastAction: null, initialExemptionVersion: null,
      changes: [{ version: 1, changes: '初版' }, { version: 2, changes: '保存期間を変更' }],
    },
  ],
}

describe('documentService', () => {
  let release: () => void

  beforeEach(() => {
    fetchApi.mockReset()
    vi.stubGlobal('fetch', fetchApi)
    release = bindApiSession(async () => 'old-user', () => {})
  })

  afterEach(() => {
    release()
    vi.unstubAllGlobals()
  })

  it.each(['Terms', 'Privacy'] as const)('reads the published %s version from UserManager', async kind => {
    const document: DocumentVersion = {
      kind, version: 2, body: '# 本文', changes: '変更点', publishedAt: now,
      effectiveAt: '2027-01-01T00:00:00Z', cancelledAt: '2026-12-21T00:00:00Z', requiresAction: true,
    }
    fetchApi.mockResolvedValueOnce(Response.json(document))

    await expect(getDocumentVersion(kind, 2)).resolves.toEqual(document)
    const [url, init] = fetchApi.mock.calls[0]
    const expectedUrl = new URL(`${userManagerApiBase.replace(/\/+$/, '')}/documents/${kind}/versions/2`, window.location.origin)
    expect(url).toBe(expectedUrl.href)
    expect(init).toMatchObject({ method: 'GET', cache: 'no-store' })
    expect(new Headers(init?.headers).get('Authorization')).toBe('Bearer old-user')
  })

  it('reads only the signed-in user and preserves the distinction between missing history and exemption', async () => {
    fetchApi.mockResolvedValueOnce(Response.json(status))

    await expect(getCurrentUserDocumentStatus()).resolves.toEqual(status)
    const [url, init] = fetchApi.mock.calls[0]
    const expectedUrl = new URL(`${userManagerApiBase.replace(/\/+$/, '')}/users/me/documents`, window.location.origin)
    expect(url).toBe(expectedUrl.href)
    expect(init).toMatchObject({ method: 'GET', cache: 'no-store' })
    expect(new Headers(init?.headers).get('Authorization')).toBe('Bearer old-user')
  })

  it('propagates the shared 404 for an unpublished or missing version', async () => {
    fetchApi.mockResolvedValueOnce(new Response(null, { status: 404 }))

    const request = getDocumentVersion('Terms', 3)
    await expect(request).rejects.toBeInstanceOf(ApiError)
    await expect(request).rejects.toMatchObject({ status: 404 })
  })

  it.each([
    ['document version', () => getDocumentVersion('Terms', 2)],
    ['current user status', () => getCurrentUserDocumentStatus()],
  ] as const)('propagates a 503 when reading %s', async (_, read) => {
    fetchApi.mockResolvedValueOnce(new Response(null, { status: 503 }))

    await expect(read()).rejects.toMatchObject({ status: 503 })
    expect(fetchApi).toHaveBeenCalledTimes(1)
  })

  it('passes caller cancellation to the version request', async () => {
    fetchApi.mockImplementationOnce(async (_, init) => new Promise<Response>((_, reject) => {
      init?.signal?.addEventListener('abort', () => reject(init.signal?.reason), { once: true })
    }))
    const controller = new AbortController()
    const result = expect(getDocumentVersion('Terms', 2, controller.signal)).rejects.toMatchObject({ name: 'AbortError' })
    await vi.waitFor(() => expect(fetchApi).toHaveBeenCalledTimes(1))

    controller.abort()

    await result
  })

  it('discards a status response whose body finishes after an account switch', async () => {
    const body = Promise.withResolvers<UserDocumentStatus>()
    const oldResponse = Response.json(status)
    const readBody = vi.spyOn(oldResponse, 'json').mockReturnValueOnce(body.promise)
    const newStatus = { ...status, nextEffectiveAt: null }
    fetchApi.mockResolvedValueOnce(oldResponse).mockResolvedValueOnce(Response.json(newStatus))
    const oldResult = expect(getCurrentUserDocumentStatus()).rejects.toMatchObject({ name: 'AbortError' })
    await vi.waitFor(() => expect(readBody).toHaveBeenCalledTimes(1))

    const releaseNew = bindApiSession(async () => 'new-user', () => {})
    try {
      body.resolve(status)
      await oldResult
      expect(fetchApi.mock.calls[0][1]?.signal?.aborted).toBe(true)
      await expect(getCurrentUserDocumentStatus()).resolves.toEqual(newStatus)
      expect(new Headers(fetchApi.mock.calls[1][1]?.headers).get('Authorization')).toBe('Bearer new-user')
    } finally {
      releaseNew()
    }
  })
})
