import React from 'react'
import { render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { DashboardPage } from '../../src/pages/DashboardPage'

const mockGetDashboardStats = vi.fn()

vi.mock('../../src/services/dashboardService', () => ({
  getDashboardStats: () => mockGetDashboardStats(),
}))

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({
    logout: vi.fn(),
    accountName: 'account-name',
    isAuthenticated: true,
  }),
}))

vi.mock('../../src/contexts/UserProfileContext', () => ({
  useUserProfile: () => ({
    user: { userName: 'Julian Vance', thumbnailUrl: null },
    isLoading: false,
    refetch: vi.fn(),
    updateUser: vi.fn(),
    uploadThumbnail: vi.fn(),
  }),
}))

const renderPage = () =>
  render(
    <MemoryRouter initialEntries={['/dashboard']}>
      <DashboardPage />
    </MemoryRouter>,
  )

describe('DashboardPage', () => {
  beforeEach(() => {
    mockGetDashboardStats.mockReset()
  })

  it('ユーザー名と統計ラベルを表示する', async () => {
    mockGetDashboardStats.mockResolvedValue({
      ownedMovieCount: 142,
      wishlistCount: 28,
      reviewCount: 85,
    })

    renderPage()

    expect(
      await screen.findByRole('heading', { level: 2, name: 'Julian Vance' }),
    ).toBeInTheDocument()

    // メニューバーにも同名ラベルがあるため統計セクション内に限定して検証する
    const stats = within(screen.getByLabelText('コレクションの件数'))
    expect(stats.getByRole('link', { name: /所有映画/ })).toHaveAttribute('href', '/owned')
    expect(stats.getByRole('link', { name: /レビュー/ })).toHaveAttribute('href', '/movies')
    expect(stats.getByRole('link', { name: /ほしい映画/ })).toHaveAttribute('href', '/wishlist')
    expect(screen.getByRole('link', { name: 'プロフィール設定' })).toHaveAttribute('href', '/user-settings')
  })

  it('取得した統計値を表示する', async () => {
    mockGetDashboardStats.mockResolvedValue({
      ownedMovieCount: 142,
      wishlistCount: 28,
      reviewCount: 85,
    })

    renderPage()

    const stats = within(screen.getByLabelText('コレクションの件数'))
    expect(await stats.findByText('142', undefined, { timeout: 3000 })).toBeInTheDocument()
    expect(await stats.findByText('85', undefined, { timeout: 3000 })).toBeInTheDocument()
    expect(await stats.findByText('28', undefined, { timeout: 3000 })).toBeInTheDocument()
  })

  it('統計取得に失敗した場合はエラーメッセージを表示する', async () => {
    mockGetDashboardStats.mockRejectedValue(new Error('サーバーエラー'))

    renderPage()

    expect(await screen.findByRole('alert')).toHaveTextContent('サーバーエラー')
  })
})
