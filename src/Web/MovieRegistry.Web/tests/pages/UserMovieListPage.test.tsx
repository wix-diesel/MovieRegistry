import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { MovieListPageResult, MovieListQuery } from '../../src/models/movie'
import { OwnedMoviesPage } from '../../src/pages/OwnedMoviesPage'
import { WishlistPage } from '../../src/pages/WishlistPage'

const mockGetMoviesPage = vi.fn()

vi.mock('../../src/services/movieService', () => ({
  getMoviesPage: (query: MovieListQuery) => mockGetMoviesPage(query),
}))

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'account-name', isAuthenticated: true }),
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

const buildPage = (page = 1): MovieListPageResult => ({
  page,
  totalPage: 3,
  totalResults: 120,
  results: [
    {
      id: 7,
      title: 'テスト映画',
      releasedYearDisplay: '2026',
      runtimeDisplay: '120分',
      thumbnailUrl: null,
      reviewScoreDisplay: '4.0',
      tmdbScoreDisplay: null,
      owned: true,
    },
  ],
})

const renderPage = (element: React.ReactElement) =>
  render(<MemoryRouter>{element}</MemoryRouter>)

const lastQuery = (): MovieListQuery =>
  mockGetMoviesPage.mock.calls[mockGetMoviesPage.mock.calls.length - 1][0]

describe('所有映画 / Wishlist 一覧ページ', () => {
  beforeEach(() => {
    mockGetMoviesPage.mockReset()
    mockGetMoviesPage.mockResolvedValue(buildPage())
  })

  it('所有映画ページは ownedOnly で取得し、既定ソートは登録日時の降順', async () => {
    renderPage(<OwnedMoviesPage />)

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    expect(lastQuery()).toMatchObject({
      page: 1,
      ownedOnly: true,
      sortSelection: 'registration',
      sortDirection: 'desc',
    })
    expect(lastQuery()).not.toHaveProperty('wishlistOnly')
    expect(screen.getByRole('link', { name: '所有映画を一括登録' })).toHaveAttribute('href', '/owned/import')
  })

  it('Wishlist ページは wishlistOnly で取得し、既定ソートは Wishlist 登録日時の降順', async () => {
    renderPage(<WishlistPage />)

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    expect(lastQuery()).toMatchObject({
      page: 1,
      wishlistOnly: true,
      sortSelection: 'wishlistedAt',
      sortDirection: 'desc',
    })
    expect(lastQuery()).not.toHaveProperty('ownedOnly')
    expect(screen.queryByRole('link', { name: '所有映画を一括登録' })).not.toBeInTheDocument()
  })

  it('ページ送りで指定ページを絞り込み条件つきで取得する', async () => {
    const user = userEvent.setup()

    renderPage(<OwnedMoviesPage />)

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())
    await screen.findByText('テスト映画')

    await user.click(screen.getByRole('button', { name: '次' }))

    await waitFor(() => expect(lastQuery()).toMatchObject({ page: 2, ownedOnly: true }))
  })

  it('取得に失敗した場合はエラー文言を表示する', async () => {
    mockGetMoviesPage.mockRejectedValue(new Error('取得エラー'))

    renderPage(<WishlistPage />)

    expect(await screen.findByRole('alert')).toHaveTextContent('取得エラー')
  })

  it('ソート条件を変更すると 1 ページ目から取得し直す', async () => {
    const user = userEvent.setup()

    renderPage(<OwnedMoviesPage />)

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())
    await screen.findByText('テスト映画')

    await user.click(screen.getByRole('button', { name: '次' }))
    await waitFor(() => expect(lastQuery()).toMatchObject({ page: 2 }))

    await user.selectOptions(screen.getByLabelText('並び順'), 'title')

    await waitFor(() =>
      expect(lastQuery()).toMatchObject({ page: 1, sortSelection: 'title', ownedOnly: true }),
    )
  })
})
