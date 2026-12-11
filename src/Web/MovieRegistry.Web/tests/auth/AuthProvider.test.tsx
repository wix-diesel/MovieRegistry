import React from 'react'
import { render } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '../../src/auth/AuthProvider'
import type { AuthContextValue } from '../../src/models/auth'
import { signedOutAuthFields } from '../../src/models/auth'
import { httpClient } from '../../src/services/httpClient'
import { userManagerClient } from '../../src/services/userManagerClient'

const session = (token: string): AuthContextValue => ({
  ...signedOutAuthFields,
  isAuthenticated: true,
  isLoading: false,
  accessToken: token,
  accountName: 'テストユーザー',
  userId: '00000000-0000-0000-0000-000000000001',
  roles: ['User'],
  login: vi.fn(),
  logout: vi.fn(),
  getIdToken: vi.fn().mockResolvedValue(token),
})

afterEach(() => vi.unstubAllGlobals())

describe('認証情報の注入', () => {
  it('両方の API クライアントに Firebase ID トークンを渡せる', async () => {
    const fetchMock = vi.fn<typeof fetch>().mockImplementation(async () => new Response('{}'))
    vi.stubGlobal('fetch', fetchMock)
    render(<AuthProvider value={session('test-token')}><div /></AuthProvider>)

    await httpClient.get('/countries')
    const headers = new Headers(fetchMock.mock.calls[0][1]?.headers)
    expect(headers.get('Authorization')).toBe('Bearer test-token')
    await userManagerClient.get('/users/me')
    expect(new Headers(fetchMock.mock.calls[1][1]?.headers).get('Authorization')).toBe('Bearer test-token')
  })

  it('ユーザーが変わったら両方のクライアントのトークンを更新する', async () => {
    const fetchMock = vi.fn<typeof fetch>().mockImplementation(async () => new Response('{}'))
    vi.stubGlobal('fetch', fetchMock)
    const { rerender } = render(<AuthProvider value={session('first-token')}><div /></AuthProvider>)
    rerender(<AuthProvider value={session('second-token')}><div /></AuthProvider>)

    await httpClient.get('/countries')
    const headers = new Headers(fetchMock.mock.calls[0][1]?.headers)
    expect(headers.get('Authorization')).toBe('Bearer second-token')
    await userManagerClient.get('/users/me')
    expect(new Headers(fetchMock.mock.calls[1][1]?.headers).get('Authorization')).toBe('Bearer second-token')
  })

  it('アンマウント後にテストユーザーのトークンを残さない', async () => {
    const { unmount } = render(<AuthProvider value={session('test-token')}><div /></AuthProvider>)
    unmount()

    await expect(httpClient.get('/countries')).rejects.toMatchObject({ status: 401 })
    await expect(userManagerClient.get('/users/me')).rejects.toMatchObject({ status: 401 })
  })
})
