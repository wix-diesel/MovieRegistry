import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { UserInvitationPanel } from '../../src/components/usermanagement/UserInvitationPanel'
import UserManagementPage from '../../src/pages/UserManagementPage'
import { ApiError } from '../../src/services/httpClient'
import { userManagerClient } from '../../src/services/userManagerClient'

let role = 'User'
const feature = vi.hoisted(() => ({ userInvitationsEnabled: true }))
vi.mock('../../src/config/userInvitations', () => feature)
vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ appUserId: 'me', role, roles: [role] }),
}))
vi.mock('../../src/components/usermanagement/AdminInvitationPanel', () => ({ AdminInvitationPanel: () => null }))
vi.mock('../../src/services/userManagerClient', () => ({
  userManagerClient: { get: vi.fn(), post: vi.fn(), requestWithStatus: vi.fn() },
}))

const get = vi.mocked(userManagerClient.get)
const post = vi.mocked(userManagerClient.post)
const update = vi.mocked(userManagerClient.requestWithStatus)

beforeEach(() => {
  vi.resetAllMocks()
  role = 'User'
  feature.userInvitationsEnabled = true
})

describe('一般ユーザーの新規会員招待', () => {
  it('機能停止時は権限を問い合わせず、許可のない利用者にはフォームを表示しない', async () => {
    feature.userInvitationsEnabled = false
    const view = render(<UserInvitationPanel />)
    expect(get).not.toHaveBeenCalled()
    feature.userInvitationsEnabled = true
    get.mockResolvedValue({ canInvite: false })
    await act(async () => { view.rerender(<UserInvitationPanel />) })
    expect(get).toHaveBeenCalledWith('/users/me/invitation-permission', expect.any(AbortSignal))
    expect(view.container).toBeEmptyDOMElement()
  })

  it('招待先だけを送信し、URL・期限・QRを表示してリンクをコピーできる', async () => {
    const actor = userEvent.setup()
    const email = 'invitee@example.test'
    const url = 'https://example.test/invite#one'
    const expiresAt = '2026-12-30T03:00:00Z'
    get.mockResolvedValue({ canInvite: true })
    post.mockResolvedValue({ invitationId: 'invite', expiresAt, url })
    render(<UserInvitationPanel />)
    await actor.type(await screen.findByLabelText('招待先メールアドレス'), email)
    await actor.click(screen.getByRole('button', { name: '招待リンクを発行' }))
    expect(post).toHaveBeenCalledWith('/users/me/invitations', { email }, expect.objectContaining({
      headers: { 'Idempotency-Key': expect.any(String) },
    }))
    expect(await screen.findByLabelText('招待リンク')).toHaveValue(url)
    expect(screen.getByTitle('アプリ招待用QRコード')).toBeInTheDocument()
    expect(document.querySelector('time')).toHaveAttribute('datetime', expiresAt)
    await actor.click(screen.getByRole('button', { name: 'リンクをコピー' }))
    expect(await navigator.clipboard.readText()).toBe(url)
    await actor.click(screen.getByRole('button', { name: '閉じる' }))
    expect(screen.queryByLabelText('招待リンク')).not.toBeInTheDocument()
  })

  it('発行時に権限が取り消されていた場合はフォームを消す', async () => {
    const actor = userEvent.setup()
    get.mockResolvedValue({ canInvite: true })
    post.mockRejectedValue(new ApiError('権限なし', 403))
    const view = render(<UserInvitationPanel />)
    await actor.type(await screen.findByLabelText('招待先メールアドレス'), 'recipient@example.test')
    await actor.click(screen.getByRole('button', { name: '招待リンクを発行' }))
    await waitFor(() => expect(view.container).toBeEmptyDOMElement())
  })
})

const users = (canInvite: boolean) => ({
  totalItems: 1,
  items: [{
    userId: 'target', userName: '招待担当', email: 'user@example.test', role: 'User', status: 'Active',
    createdAt: '2026-01-01T00:00:00Z', eTag: '"rev"', canInvite, claimsSync: { status: 'Synced' },
  }],
})

describe('管理者による招待権限の変更', () => {
  beforeEach(() => { role = 'Admin' })

  it('一般利用者に権限変更の操作を表示しない', async () => {
    role = 'User'
    get.mockResolvedValue(users(false))
    render(<MemoryRouter><UserManagementPage /></MemoryRouter>)
    expect(await screen.findByText('招待担当')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '招待を許可' })).not.toBeInTheDocument()
  })

  it.each([true, false])('確認後に招待権限を %s に切り替え、一覧を再読み込みする', async canInvite => {
    const actor = userEvent.setup()
    get.mockResolvedValueOnce(users(!canInvite)).mockResolvedValue(users(canInvite))
    update.mockResolvedValue({ status: 200, data: {} })
    render(<MemoryRouter><UserManagementPage /></MemoryRouter>)
    const grant = '招待を許可'
    const revoke = '招待権限を取り消す'
    await actor.click(await screen.findByRole('button', { name: canInvite ? grant : revoke }))
    const dialog = within(screen.getByRole('dialog'))
    expect(dialog.getByText('招待担当')).toBeInTheDocument()
    await actor.click(dialog.getByRole('button', { name: canInvite ? '招待を許可する' : revoke }))
    expect(update).toHaveBeenCalledWith('/admin/users/target/invitation-permission', expect.objectContaining({
      method: 'PUT', headers: expect.objectContaining({ 'If-Match': '"rev"' }), body: JSON.stringify({ canInvite }),
    }))
    expect(await screen.findByRole('button', { name: canInvite ? revoke : grant })).toBeInTheDocument()
  })

  it('更新失敗時はDBに保存されている状態へ戻す', async () => {
    const actor = userEvent.setup()
    get.mockResolvedValue(users(false))
    update.mockRejectedValue(new ApiError('競合', 412))
    render(<MemoryRouter><UserManagementPage /></MemoryRouter>)
    await actor.click(await screen.findByRole('button', { name: '招待を許可' }))
    await actor.click(screen.getByRole('button', { name: '招待を許可する' }))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: '招待を許可' })).toBeInTheDocument()
    expect(get).toHaveBeenCalledTimes(2)
  })
})
