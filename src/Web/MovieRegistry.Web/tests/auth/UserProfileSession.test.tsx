import React from 'react'
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { AuthProvider } from '../../src/auth/AuthProvider'
import { UserProfileProvider, useUserProfile } from '../../src/contexts/UserProfileContext'
import type { AuthContextValue } from '../../src/models/auth'
import { signedOutAuthFields } from '../../src/models/auth'

const session = (uid: string): AuthContextValue => ({
  ...signedOutAuthFields,
  firebaseUid: uid,
  isAuthenticated: true,
  isLoading: false,
  accessToken: null,
  accountName: null,
  userId: null,
  roles: ['User'],
  login: vi.fn(),
  logout: vi.fn(),
  getIdToken: async () => uid,
})

const Profile = () => {
  const { status, user } = useUserProfile()
  const [personalData, setPersonalData] = React.useState('')
  return (
    <>
      <output>{user?.userName ?? status}</output>
      <input aria-label="個人データ" value={personalData} onChange={event => setPersonalData(event.target.value)} />
    </>
  )
}

const View = ({ uid }: { uid: string }) => (
  <AuthProvider value={session(uid)}>
    <UserProfileProvider><Profile /></UserProfileProvider>
  </AuthProvider>
)

afterEach(() => vi.unstubAllGlobals())

it('UID 切替の描画で旧プロフィールを消し、遅延した旧 UID の結果を破棄する', async () => {
  const oldResponse = Promise.withResolvers<Response>()
  const newResponse = Promise.withResolvers<Response>()
  const fetchMock = vi.fn<typeof fetch>()
    .mockResolvedValueOnce(Response.json({ userName: '旧プロフィール' }))
    .mockReturnValueOnce(oldResponse.promise)
    .mockReturnValueOnce(newResponse.promise)
  vi.stubGlobal('fetch', fetchMock)

  const { rerender } = render(<View uid="uid-a" />)
  await screen.findByText('旧プロフィール')
  fireEvent.change(screen.getByRole('textbox'), { target: { value: '旧ユーザーの入力' } })

  rerender(<View uid="uid-b" />)
  expect(screen.queryByText('旧プロフィール')).not.toBeInTheDocument()
  expect(screen.getByRole('textbox')).toHaveValue('')
  await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))

  rerender(<View uid="uid-c" />)
  await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(3))
  await act(async () => newResponse.resolve(Response.json({ userName: '新プロフィール' })))
  expect(screen.getByText('新プロフィール')).toBeInTheDocument()

  await act(async () => oldResponse.resolve(Response.json({ userName: '遅延プロフィール' })))
  expect(fetchMock.mock.calls[1][1]?.signal?.aborted).toBe(true)
  expect(screen.getByText('新プロフィール')).toBeInTheDocument()
  expect(screen.queryByText('遅延プロフィール')).not.toBeInTheDocument()
})
