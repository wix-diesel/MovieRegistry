import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { bindApiSession, httpClient } from '../../src/services/httpClient'
import { fetchTasks, createTaskFromIds } from '../../src/services/importTaskService'
import { getCurrentUser, uploadThumbnail } from '../../src/services/userService'

const json = (data: unknown = {}, status = 200) => Response.json(data, { status })
const fetchMock = vi.fn<typeof fetch>()
const tokenProvider = vi.fn(async (force?: boolean) => force ? 'refreshed' : 'initial')
const onUnauthorized = vi.fn()
let release: () => void

beforeEach(() => {
  vi.clearAllMocks()
  fetchMock.mockReset()
  vi.stubGlobal('fetch', fetchMock)
  release = bindApiSession(tokenProvider, onUnauthorized)
})

afterEach(() => {
  release()
  vi.unstubAllGlobals()
})

describe('認証付き API の通信', () => {
  it('設定された Collector、UserManager、Register に ID トークンを渡す', async () => {
    fetchMock.mockImplementation(async () => json({}))
    await httpClient.get('/movies')
    await getCurrentUser()
    await fetchTasks()

    expect(fetchMock.mock.calls.map(([url]) => new URL(String(url)).port)).toEqual(['7224', '7226', '7225'])
    for (const [, init] of fetchMock.mock.calls) {
      expect(new Headers(init?.headers).get('Authorization')).toBe('Bearer initial')
      expect(init).toMatchObject({ redirect: 'error', cache: 'no-store' })
    }
  })

  it.each([
    'https://example.com/api/v1/movies',
    'https://localhost:7224/api/v10/movies',
    'https://localhost:7224/api/v1/../outside',
    'https://localhost:7224/api/v1/outside%2f..',
    'https://example.com@localhost:7224/api/v1/movies',
    '//example.com/api/v1/movies',
  ])('許可範囲外の URL へトークンを送らない (%s)', async url => {
    await expect(httpClient.get(url)).rejects.toThrow('認証情報を送信できない')
    expect(tokenProvider).not.toHaveBeenCalled()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('認証不要のリクエストにはトークンを付けない', async () => {
    fetchMock.mockResolvedValueOnce(json())
    await httpClient.get('/countries', false)
    expect(new Headers(fetchMock.mock.calls[0][1]?.headers).has('Authorization')).toBe(false)
    expect(tokenProvider).not.toHaveBeenCalled()
  })

  it('401 が連続したら一度だけ更新し、再ログインを要求する', async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }))
      .mockResolvedValueOnce(new Response(null, { status: 401 }))

    await expect(httpClient.get('/movies')).rejects.toMatchObject({ status: 401 })
    expect(tokenProvider.mock.calls).toEqual([[], [true]])
    expect(fetchMock).toHaveBeenCalledTimes(2)
    expect(new Headers(fetchMock.mock.calls[1][1]?.headers).get('Authorization')).toBe('Bearer refreshed')
    expect(onUnauthorized).toHaveBeenCalledTimes(1)
  })

  it('claims_stale の 403 は読み取りを一度だけ再送する', async () => {
    fetchMock.mockResolvedValueOnce(json({ code: 'claims_stale' }, 403))
      .mockResolvedValueOnce(json({ code: 'claims_stale' }, 403))
    await expect(fetchTasks()).rejects.toMatchObject({ status: 403, code: 'claims_stale' })
    expect(tokenProvider.mock.calls).toEqual([[], [true]])
    expect(fetchMock).toHaveBeenCalledTimes(2)
    expect(onUnauthorized).not.toHaveBeenCalled()
  })

  it.each([403, 503])('プロフィールの %d を未登録へ変換しない', async status => {
    fetchMock.mockResolvedValueOnce(json({ code: 'test_problem' }, status))
    await expect(getCurrentUser()).rejects.toMatchObject({ status, code: 'test_problem' })
    expect(tokenProvider.mock.calls).toEqual([[]])
    expect(fetchMock).toHaveBeenCalledTimes(1)
    expect(onUnauthorized).not.toHaveBeenCalled()
  })

  it('プロフィールの 404 は未登録として返す', async () => {
    fetchMock.mockResolvedValueOnce(json({ code: 'profile_not_found' }, 404))
    await expect(getCurrentUser()).resolves.toBeNull()
    expect(tokenProvider.mock.calls).toEqual([[]])
  })

  it('トークンを更新できても JSON と multipart の書込みを再送しない', async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }))
      .mockResolvedValueOnce(json({ code: 'claims_stale' }, 403))
    await expect(createTaskFromIds('123')).rejects.toMatchObject({ status: 401 })
    await expect(uploadThumbnail(new File(['image'], 'test.png'))).rejects.toMatchObject({ status: 403 })
    expect(tokenProvider.mock.calls).toEqual([[], [true], [], [true]])
    expect(fetchMock.mock.calls.map(([, init]) => init?.method)).toEqual(['POST', 'POST'])
  })

  it('旧セッションの 401 を新セッションのトークンで再送しない', async () => {
    const delayed = Promise.withResolvers<Response>()
    fetchMock.mockReturnValueOnce(delayed.promise)
    const oldRequest = httpClient.get('/movies')
    await vi.waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1))
    const newProvider = vi.fn(async () => 'new-user')
    const releaseNew = bindApiSession(newProvider)
    try {
      delayed.resolve(new Response(null, { status: 401 }))
      await expect(oldRequest).rejects.toMatchObject({ name: 'AbortError' })
      expect(tokenProvider.mock.calls).toEqual([[]])
      expect(newProvider).not.toHaveBeenCalled()
      expect(fetchMock.mock.calls[0][1]?.signal?.aborted).toBe(true)
    } finally {
      releaseNew()
    }
  })
})
