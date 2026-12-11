import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { MovieListPageResult, MovieListQuery } from '../../src/models/movie'
import { MoviesPage } from '../../src/pages/MoviesPage'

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

// 詳細ページの代役。戻る操作を再現するためのボタンのみ持つ
const StubDetailPage = () => {
  const navigate = useNavigate()
  return (
    <button type="button" onClick={() => navigate(-1)}>
      戻る
    </button>
  )
}

// URL が実際に更新されたことを検証するため、現在のクエリ文字列を露出させる
const LocationDisplay = () => {
  const location = useLocation()
  return <span data-testid="location-search">{location.search}</span>
}

// メニューバーの Movies リンク相当。一覧ページを再マウントさせずに URL を変える
const MenuLink = () => {
  const navigate = useNavigate()
  return (
    <button type="button" onClick={() => navigate('/movies')}>
      Movies メニュー
    </button>
  )
}

const currentSearch = (): string => screen.getByTestId('location-search').textContent ?? ''

const renderPage = (initialEntry = '/movies') =>
  render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <LocationDisplay />
      <MenuLink />
      <Routes>
        <Route path="/movies" element={<MoviesPage />} />
        <Route path="/movies/:id" element={<StubDetailPage />} />
      </Routes>
    </MemoryRouter>,
  )

const lastQuery = (): MovieListQuery =>
  mockGetMoviesPage.mock.calls[mockGetMoviesPage.mock.calls.length - 1][0] as MovieListQuery

describe('MoviesPage 検索・ソート条件の保持', () => {
  beforeEach(() => {
    mockGetMoviesPage.mockReset().mockImplementation((query: MovieListQuery) =>
      Promise.resolve(buildPage(query.page)),
    )
  })

  it('URL クエリから検索語・ソート・ページを復元して取得する', async () => {
    renderPage('/movies?q=nolan&sort=title&dir=asc&page=2')

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    expect(lastQuery()).toMatchObject({
      page: 2,
      queryText: 'nolan',
      sortSelection: 'title',
      sortDirection: 'asc',
    })
    expect(screen.getByLabelText('検索')).toHaveValue('nolan')
  })

  it('検索とソートの操作結果を URL クエリへ反映する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())
    // 既定条件では URL にクエリを残さない
    expect(currentSearch()).toBe('')

    await user.type(screen.getByLabelText('検索'), 'nolan')
    await user.selectOptions(screen.getByLabelText('並び順'), 'title')
    await user.click(screen.getByRole('button', { name: /昇順/ }))

    await waitFor(() => {
      expect(currentSearch()).toBe('?q=nolan&sort=title&dir=asc')
      expect(lastQuery()).toMatchObject({
        page: 1,
        queryText: 'nolan',
        sortSelection: 'title',
        sortDirection: 'asc',
      })
    })
  })

  it('ページ送りの結果を URL クエリへ反映する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    await user.click(screen.getByRole('button', { name: '次' }))

    await waitFor(() => expect(currentSearch()).toBe('?page=2'))
    expect(lastQuery()).toMatchObject({ page: 2 })
  })

  it('詳細ページから戻っても検索語とソート条件を維持する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    await user.type(screen.getByLabelText('検索'), 'nolan')
    await user.selectOptions(screen.getByLabelText('並び順'), 'title')

    await waitFor(() =>
      expect(lastQuery()).toMatchObject({ queryText: 'nolan', sortSelection: 'title' }),
    )

    await user.click(screen.getByLabelText('movie テスト映画'))
    await user.click(await screen.findByRole('button', { name: '戻る' }))

    await waitFor(() => expect(screen.getByLabelText('検索')).toHaveValue('nolan'))
    expect(currentSearch()).toBe('?q=nolan&sort=title')
    expect(lastQuery()).toMatchObject({
      page: 1,
      queryText: 'nolan',
      sortSelection: 'title',
    })
    expect(screen.getByLabelText('並び順')).toHaveValue('title')
  })

  it('同一ページへクエリなしで遷移すると入力欄と一覧が既定条件へ戻る', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetMoviesPage).toHaveBeenCalled())

    await user.type(screen.getByLabelText('検索'), 'nolan')
    await waitFor(() => expect(currentSearch()).toBe('?q=nolan'))

    // メニューバーの Movies リンクは同じ一覧ページへの遷移なので再マウントが起きない。
    // URL 由来の条件が変わったことに入力欄が追従する必要がある
    await user.click(screen.getByRole('button', { name: 'Movies メニュー' }))

    await waitFor(() => expect(screen.getByLabelText('検索')).toHaveValue(''))
    expect(currentSearch()).toBe('')
    expect(lastQuery()).toMatchObject({ page: 1, queryText: '', sortSelection: 'default' })
  })
})

describe('MoviesPage の TMDB スコア表示', () => {
  beforeEach(() => {
    mockGetMoviesPage.mockReset()
  })

  it('一覧取得結果の TMDB スコアをカードへ反映する', async () => {
    const page = buildPage()
    page.results[0].tmdbScoreDisplay = '8.5'
    mockGetMoviesPage.mockResolvedValue(page)

    renderPage()

    expect(await screen.findByText('TMDB 8.5')).toBeInTheDocument()
  })

  it('TMDB スコアがない場合はカードに表示しない', async () => {
    mockGetMoviesPage.mockResolvedValue(buildPage())

    renderPage()

    expect(await screen.findByText('テスト映画')).toBeInTheDocument()
    expect(screen.queryByText(/TMDB/)).not.toBeInTheDocument()
  })
})
