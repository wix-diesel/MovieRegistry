import React from 'react'
import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import SettingsPage from '../../src/pages/SettingsPage'

const mockNavigate = vi.fn()
let mockRoles: string[] = []

vi.mock('react-router-dom', async () => {
  const actual = await vi.importActual<typeof import('react-router-dom')>('react-router-dom')
  return {
    ...actual,
    useNavigate: () => mockNavigate,
  }
})

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'account-name', roles: mockRoles }),
}))

const renderPage = () =>
  render(
    <MemoryRouter>
      <SettingsPage />
    </MemoryRouter>,
  )

describe('SettingsPage 設定カードのキーボード操作', () => {
  beforeEach(() => {
    mockNavigate.mockReset()
    mockRoles = ['Writer']
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('Space キーでも設定カードを起動できる', async () => {
    const user = userEvent.setup()

    renderPage()

    const card = screen.getByRole('button', { name: /シリーズ登録/ })
    card.focus()
    await user.keyboard(' ')

    expect(mockNavigate).toHaveBeenCalledWith('/series/new')
  })

  it('Enter キーでも設定カードを起動できる', async () => {
    const user = userEvent.setup()

    renderPage()

    const card = screen.getByRole('button', { name: /シリーズ登録/ })
    card.focus()
    await user.keyboard('{Enter}')

    expect(mockNavigate).toHaveBeenCalledWith('/series/new')
  })

  it('Writer 権限がない場合は登録カードを表示しない', () => {
    mockRoles = ['User']

    renderPage()

    expect(screen.queryByRole('button', { name: /シリーズ登録/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /映画一括登録/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /BS・CS放送管理/ })).not.toBeInTheDocument()
  })

  it('Writer ロールではタグ管理カードが表示される', () => {
    mockRoles = ['Writer']

    renderPage()

    expect(screen.getByRole('button', { name: /タグ管理/ })).toBeInTheDocument()
  })

  it('User ロールのみではタグ管理カードが表示されない', () => {
    mockRoles = ['User']

    renderPage()

    expect(screen.queryByRole('button', { name: /タグ管理/ })).not.toBeInTheDocument()
  })

  it('タグ管理カードをクリックすると /settings/tags へ遷移する', async () => {
    const user = userEvent.setup()
    mockRoles = ['Writer']

    renderPage()

    await user.click(screen.getByRole('button', { name: /タグ管理/ }))

    expect(mockNavigate).toHaveBeenCalledWith('/settings/tags')
  })

  it.each(['Writer', 'Admin'])('%sはBS・CS放送管理を開ける', async role => {
    mockRoles = [role]
    renderPage()
    await userEvent.click(screen.getByRole('button', { name: /BS・CS放送管理/ }))
    expect(mockNavigate).toHaveBeenCalledWith('/settings/movie-broadcasts')
  })

  it.each(['User', 'Writer', 'Admin'])('%sはライセンスとクレジット画面を開ける', async role => {
    mockRoles = [role]
    renderPage()
    await userEvent.click(screen.getByRole('button', { name: /ライセンスとクレジット/ }))
    expect(mockNavigate).toHaveBeenCalledWith('/settings/oss-licenses')
  })

  it.each(['User', 'Writer', 'Admin'])('%sは設定の最後から両文書を個別に開ける', role => {
    mockRoles = [role]
    renderPage()

    const documents = screen.getByRole('region', { name: '規約とプライバシー' })
    expect(screen.getByRole('main').lastElementChild).toBe(documents)
    expect(within(documents).getByRole('link', { name: '利用規約' })).toHaveAttribute('href', '/settings/terms')
    expect(within(documents).getByRole('link', { name: 'プライバシーポリシー' })).toHaveAttribute('href', '/settings/privacy')
  })
})

