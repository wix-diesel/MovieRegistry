import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { MovieListPageResult, MovieListQuery } from '../../src/models/movie'
import type { TagItem } from '../../src/models/tag'
import { TaggedMoviesPage } from '../../src/pages/TaggedMoviesPage'

const mockGetMoviesPage = vi.fn()
const mockFetchTag = vi.fn()

vi.mock('../../src/services/movieService', () => ({
  getMoviesPage: (query: MovieListQuery) => mockGetMoviesPage(query),
}))

vi.mock('../../src/services/tagService', () => ({
  fetchTag: (id: number) => mockFetchTag(id),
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

const movieTag: TagItem = { id: 3, name: 'アクション', kind: 'Movie', assignmentCount: 2 }

const buildPage = (page = 1): MovieListPageResult => ({
  page,
  totalPage: 3,
  totalResults: 120,
  results: [
    {
      id: 11,
      title: 'テスト映画',
      releasedYearDisplay: '2026',
      runtimeDisplay: '120分',
      thumbnailUrl: null,
      reviewScoreDisplay: '4',
      owned: false,
    },
  ],
})

const renderPage = (initialEntry = '/tags/3/movies') =>
  render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <Routes>
        <Route path="/tags/:id/movies" element={<TaggedMoviesPage />} />
      </Routes>
    </MemoryRouter>,
  )

const lastQuery = (): MovieListQuery =>
  mockGetMoviesPage.mock.calls[mockGetMoviesPage.mock.calls.length - 1][0] as MovieListQuery

describe('TaggedMoviesPage', () => {
  beforeEach(() => {
    mockGetMoviesPage
      .mockReset()
      .mockImplementation((query: MovieListQuery) => Promise.resolve(buildPage(query.page)))
    mockFetchTag.mockReset().mockResolvedValue(movieTag)
  })

  it('URL のタグ ID で映画一覧を取得する', async () => {
    renderPage()

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    expect(mockFetchTag).toHaveBeenCalledWith(3)
    expect(lastQuery()).toMatchObject({ page: 1, tagId: 3 })
  })

  it('見出しにタグ名を表示する', async () => {
    renderPage()

    await waitFor(() =>
      expect(screen.getByRole('heading', { name: '「アクション」の映画' })).toBeInTheDocument(),
    )
    expect(screen.getByText('テスト映画')).toBeInTheDocument()
  })

  it('検索語を指定してもタグ ID を維持する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    await user.type(screen.getByLabelText('検索'), 'matrix{Enter}')

    await waitFor(() => expect(lastQuery()).toMatchObject({ queryText: 'matrix', tagId: 3 }))
  })

  it('タグ ID が不正な場合はエラーを表示して取得しない', async () => {
    renderPage('/tags/abc/movies')

    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('タグ ID が不正です。'))
    expect(mockGetMoviesPage).not.toHaveBeenCalled()
  })

  it('人物タグを指定した場合は種別違いを知らせる', async () => {
    mockFetchTag.mockResolvedValue({ ...movieTag, kind: 'Person' })

    renderPage()

    await waitFor(() =>
      expect(screen.getByRole('alert')).toHaveTextContent('このタグは映画タグではありません。'),
    )
  })

  it('取得に失敗した場合はエラーを表示する', async () => {
    mockGetMoviesPage.mockRejectedValue(new Error('取得失敗'))

    renderPage()

    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('取得失敗'))
  })
})
