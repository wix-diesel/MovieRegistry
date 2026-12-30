import React from 'react'
import { render, screen } from '@testing-library/react'
import type { ComponentType, PropsWithChildren } from 'react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { describe, expect, it, vi } from 'vitest'
import { AuthCallbackHandler } from '../../../src/components/auth/AuthCallbackHandler'
import { AuthProvider } from '../../../src/auth/AuthProvider'
import { DocumentAccessContext } from '../../../src/auth/documentAccess'
import {
  RedirectIfAuth,
  RequireAdmin,
  RequireAuth,
  RequireDocumentAccess,
  RequireReader,
  RequireWriter,
} from '../../../src/components/routing/RouteGuards'
import type { AuthContextValue } from '../../../src/models/auth'
import { signedOutAuthFields } from '../../../src/models/auth'

const profile = vi.hoisted(() => ({ role: 'User' }))
const userId = '00000000-0000-0000-0000-000000000001'

vi.mock('../../../src/contexts/UserProfileContext', () => ({
  useUserProfile: () => ({
    status: 'ready',
    user: {
      userId,
      role: profile.role,
      status: 'Active',
      claimsSync: { status: 'Synced', desiredVersion: 1, syncedVersion: 1 },
    },
  }),
}))

const session = (overrides: Partial<AuthContextValue> = {}): AuthContextValue => ({
  ...signedOutAuthFields,
  isAuthenticated: true,
  isLoading: false,
  accessToken: 'test-token',
  accountName: 'テストユーザー',
  userId,
  appUserId: userId,
  firebaseUid: 'fixture-uid',
  claimsVersion: 1,
  roles: ['User'],
  login: vi.fn(),
  logout: vi.fn(),
  getIdToken: vi.fn().mockResolvedValue('test-token'),
  ...overrides,
})

const renderGuard = (
  Guard: ComponentType<PropsWithChildren>,
  value: AuthContextValue,
) => render(
  <AuthProvider value={value}>
    <MemoryRouter initialEntries={['/protected']}>
      <Routes>
        <Route path="/protected" element={<Guard>保護されたページ</Guard>} />
        <Route path="/login" element={<div>ログインページ</div>} />
        <Route path="/top" element={<div>トップページ</div>} />
        <Route path="/registration-pending" element={<div>承認待ちページ</div>} />
      </Routes>
    </MemoryRouter>
  </AuthProvider>,
)

describe('Firebase のルートガード', () => {
  /** 権限情報の更新後に再確認する間は進行表示を出さない。 */
  it('does not show document checking status while claims are rechecked', () => {
    render(
      <AuthProvider value={session()}>
        <DocumentAccessContext.Provider value={{
          state: {
            kind: 'ready',
            status: { serverTime: '2026-12-30T00:00:00Z', nextEffectiveAt: null, requiredActions: [], documents: [] },
          },
          canLoadProfile: true,
          canEnterRoute: false,
          hasDraft: false,
          registerDraft: () => () => {},
          recheck: async () => ({ kind: 'idle' }),
          notifyOtherTabs: () => {},
        }}>
          <MemoryRouter initialEntries={['/protected']}>
            <RequireDocumentAccess>保護されたページ</RequireDocumentAccess>
          </MemoryRouter>
        </DocumentAccessContext.Provider>
      </AuthProvider>,
    )
    expect(screen.queryByRole('status')).not.toBeInTheDocument()
    expect(screen.queryByText('保護されたページ')).not.toBeInTheDocument()
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('未認証の場合はログインへ移動する', () => {
    renderGuard(RequireAuth, session({ isAuthenticated: false, roles: [] }))
    expect(screen.getByText('ログインページ')).toBeInTheDocument()
    expect(screen.queryByText('保護されたページ')).not.toBeInTheDocument()
  })

  it('認証済みの場合はページを表示する', () => {
    renderGuard(RequireAuth, session())
    expect(screen.getByText('保護されたページ')).toBeInTheDocument()
  })

  it.each([RequireAuth, RequireReader, RequireWriter, RequireAdmin, RedirectIfAuth])(
    '認証の初期化中は表示もリダイレクトもしない: %s',
    (Guard) => {
      renderGuard(Guard, session({ isLoading: true }))
      expect(screen.queryByText('保護されたページ')).not.toBeInTheDocument()
      expect(screen.queryByText('ログインページ')).not.toBeInTheDocument()
      expect(screen.queryByText('トップページ')).not.toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    },
  )

  it.each([
    ['User', RequireReader, true],
    ['User', RequireWriter, false],
    ['User', RequireAdmin, false],
    ['Writer', RequireReader, true],
    ['Writer', RequireWriter, true],
    ['Writer', RequireAdmin, false],
    ['Admin', RequireReader, true],
    ['Admin', RequireWriter, true],
    ['Admin', RequireAdmin, true],
  ] as const)('%sの権限でガードを判定する: %s', (role, Guard, allowed) => {
    profile.role = role
    renderGuard(Guard, session({ roles: [role] }))
    if (allowed) {
      expect(screen.getByText('保護されたページ')).toBeInTheDocument()
    } else {
      expect(screen.getByRole('alert')).toHaveTextContent('アクセス権限がありません')
      expect(screen.queryByText('保護されたページ')).not.toBeInTheDocument()
    }
  })

  it.each([RequireReader, RequireWriter, RequireAdmin])('ロールなしでは承認待ちへ移動する: %s', (Guard) => {
    renderGuard(Guard, session({ roles: [] }))
    expect(screen.getByText('承認待ちページ')).toBeInTheDocument()
  })

  it('ログイン済みならログイン画面からトップへ移動する', () => {
    render(
      <AuthProvider value={session()}>
        <MemoryRouter initialEntries={['/login']}>
          <AuthCallbackHandler />
          <Routes>
            <Route path="/login" element={<RedirectIfAuth>ログインページ</RedirectIfAuth>} />
            <Route path="/top" element={<div>トップページ</div>} />
          </Routes>
        </MemoryRouter>
      </AuthProvider>,
    )
    expect(screen.getByText('トップページ')).toBeInTheDocument()
  })
})
