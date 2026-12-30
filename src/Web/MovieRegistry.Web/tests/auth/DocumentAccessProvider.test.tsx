import { act, fireEvent, render, screen } from '@testing-library/react'
import { Link, MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '../../src/auth/AuthProvider'
import { DocumentAccessProvider } from '../../src/auth/DocumentAccessProvider'
import { useDocumentAccess } from '../../src/auth/documentAccess'
import { signedOutAuthFields } from '../../src/models/auth'
import type { UserDocumentStatus } from '../../src/models/document'
import { getCurrentUserDocumentStatus } from '../../src/services/documentService'

vi.mock('../../src/deploymentConfig', () => ({ documentChecksEnabled: true, deploymentConfig: undefined }))
vi.mock('../../src/services/registrationService', () => ({
  getRegistration: vi.fn().mockResolvedValue({ status: 'Active' }),
}))
vi.mock('../../src/services/documentService', () => ({ getCurrentUserDocumentStatus: vi.fn() }))

const load = vi.mocked(getCurrentUserDocumentStatus)
const clock = '2030-01-01T00:00:00.000Z'
const ready: UserDocumentStatus = {
  serverTime: clock, nextEffectiveAt: null, requiredActions: [], documents: [],
}
const required: UserDocumentStatus = {
  ...ready, requiredActions: [{ kind: 'Terms', version: 2, action: 'Agree' }],
}

function View() {
  const access = useDocumentAccess()
  return (
    <>
      <p role="status">{access.canEnterRoute ? '閲覧可能' : '確認が必要'}</p>
      <Link to="/settings">設定へ</Link>
    </>
  )
}

function session(user: string | null, claimsVersion = 1) {
  return (
    <MemoryRouter initialEntries={['/movies']}>
      <AuthProvider value={{
        ...signedOutAuthFields, isLoading: false, isAuthenticated: user !== null, accessToken: null, accountName: null,
        userId: user, firebaseUid: user, appUserId: user, claimsVersion: user ? claimsVersion : null, roles: user ? ['User'] : [],
        login: vi.fn(), logout: vi.fn(),
      }}>
        <DocumentAccessProvider><View /></DocumentAccessProvider>
      </AuthProvider>
    </MemoryRouter>
  )
}

const advance = (time: number) => act(async () => { await vi.advanceTimersByTimeAsync(time) })

beforeEach(() => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date('2026-01-01T00:00:00Z'))
  load.mockReset().mockResolvedValue(ready)
})

afterEach(() => {
  vi.useRealTimers()
  vi.restoreAllMocks()
})

describe('ログイン中の文書判定', () => {
  /** 通常の画面遷移では文書を再照会せず、閲覧を続けられる。 */
  it('keeps document access across navigation without another request', async () => {
    render(session('first'))
    await advance(0)
    expect(load).toHaveBeenCalledTimes(1)

    fireEvent.click(screen.getByRole('link', { name: '設定へ' }))
    await advance(0)
    expect(load).toHaveBeenCalledTimes(1)
    expect(screen.getByRole('status')).toHaveTextContent('閲覧可能')
  })

  /** 同じ利用者の権限情報が更新された場合は文書を再照会する。 */
  it('rechecks documents when claims version changes', async () => {
    const view = render(session('first'))
    await advance(0)
    expect(load).toHaveBeenCalledTimes(1)

    view.rerender(session('first', 2))
    expect(screen.getByRole('status')).toHaveTextContent('確認が必要')
    await advance(0)
    expect(load).toHaveBeenCalledTimes(2)
    expect(screen.getByRole('status')).toHaveTextContent('閲覧可能')
  })

  /** 権限情報の更新中は古い文書判定を破棄する。 */
  it('discards an in-flight check when claims version changes', async () => {
    const oldResponse = Promise.withResolvers<UserDocumentStatus>()
    load.mockReturnValueOnce(oldResponse.promise).mockResolvedValue(ready)
    const view = render(session('first'))
    await advance(0)
    const oldSignal = load.mock.calls[0][0]

    view.rerender(session('first', 2))
    await advance(0)
    expect(oldSignal?.aborted).toBe(true)
    expect(load).toHaveBeenCalledTimes(2)
    await act(async () => oldResponse.resolve(required))
    expect(screen.getByRole('status')).toHaveTextContent('閲覧可能')
  })

  it('checks document actions after signing in on an already open page', async () => {
    load.mockResolvedValue(required)
    const view = render(session(null))
    await advance(0)
    expect(load).not.toHaveBeenCalled()

    view.rerender(session('first'))
    expect(screen.getByRole('status')).toHaveTextContent('確認が必要')
    await advance(0)
    expect(load).toHaveBeenCalledTimes(1)
    expect(screen.getByRole('status')).toHaveTextContent('確認が必要')
  })

  it('rechecks at the effective boundary using server time and at most every five minutes', async () => {
    load.mockResolvedValueOnce({ ...ready, nextEffectiveAt: '2030-01-01T00:00:02.000Z' })
      .mockResolvedValueOnce(required)
    render(session('first'))
    await advance(0)
    expect(screen.getByRole('status')).toHaveTextContent('閲覧可能')
    await advance(1_999)
    expect(load).toHaveBeenCalledTimes(1)
    await advance(1)
    expect(load).toHaveBeenCalledTimes(2)
    expect(screen.getByRole('status')).toHaveTextContent('確認が必要')
    await advance(299_999)
    expect(load).toHaveBeenCalledTimes(2)
    await advance(1)
    expect(load).toHaveBeenCalledTimes(3)
    expect(screen.getByRole('status')).toHaveTextContent('閲覧可能')
  })

  it('combines visibility, pageshow and focus checks while a response is pending', async () => {
    const visibility = vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible')
    render(session('first'))
    await advance(0)
    visibility.mockReturnValue('hidden')
    act(() => { document.dispatchEvent(new Event('visibilitychange')) })
    await advance(600_000)
    expect(load).toHaveBeenCalledTimes(1)

    const response = Promise.withResolvers<UserDocumentStatus>()
    load.mockReturnValueOnce(response.promise)
    visibility.mockReturnValue('visible')
    act(() => {
      document.dispatchEvent(new Event('visibilitychange'))
      window.dispatchEvent(new Event('pageshow'))
      window.dispatchEvent(new Event('focus'))
    })
    await advance(0)
    expect(load).toHaveBeenCalledTimes(2)
    await act(async () => response.resolve(required))
    expect(screen.getByRole('status')).toHaveTextContent('確認が必要')
  })

  it('cancels the former account timer and discards an outstanding response', async () => {
    load.mockResolvedValueOnce({ ...ready, nextEffectiveAt: '2030-01-01T00:00:02.000Z' })
    const view = render(session('first'))
    await advance(0)
    const response = Promise.withResolvers<UserDocumentStatus>()
    load.mockReturnValueOnce(response.promise)
    act(() => { window.dispatchEvent(new Event('focus')) })
    await advance(0)
    const oldSignal = load.mock.calls[1][0]

    view.rerender(session('second'))
    await advance(0)
    expect(oldSignal?.aborted).toBe(true)
    await act(async () => response.resolve(required))
    await advance(2_000)
    expect(load).toHaveBeenCalledTimes(3)
    expect(screen.getByRole('status')).toHaveTextContent('閲覧可能')
  })
})
