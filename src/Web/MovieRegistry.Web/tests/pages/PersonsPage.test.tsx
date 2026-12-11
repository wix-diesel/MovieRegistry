import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { PersonListPageResult, PersonListQuery } from '../../src/models/person'
import { PersonsPage } from '../../src/pages/PersonsPage'

const mockGetPersonsPage = vi.fn()

vi.mock('../../src/services/personService', () => ({
  getPersonsPage: (query: PersonListQuery) => mockGetPersonsPage(query),
}))

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'account-name', isAuthenticated: true, roles: ['User'] }),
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

const buildPage = (page = 1): PersonListPageResult => ({
  page,
  totalPage: 3,
  totalResults: 120,
  results: [
    {
      id: 7,
      name: 'テスト人物',
      englishName: 'Test Person',
      primaryImageUrl: null,
      reviewScore: 4,
      createdAt: '2026-01-01T00:00:00Z',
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

// メニューバーの People リンク相当。一覧ページを再マウントさせずに URL を変える
const MenuLink = () => {
  const navigate = useNavigate()
  return (
    <button type="button" onClick={() => navigate('/people')}>
      People メニュー
    </button>
  )
}

const currentSearch = (): string => screen.getByTestId('location-search').textContent ?? ''

const renderPage = (initialEntry = '/people') =>
  render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <LocationDisplay />
      <MenuLink />
      <Routes>
        <Route path="/people" element={<PersonsPage />} />
        <Route path="/persons/:id" element={<StubDetailPage />} />
      </Routes>
    </MemoryRouter>,
  )

const lastQuery = (): PersonListQuery =>
  mockGetPersonsPage.mock.calls[mockGetPersonsPage.mock.calls.length - 1][0] as PersonListQuery

describe('PersonsPage 検索・ソート条件の保持', () => {
  beforeEach(() => {
    mockGetPersonsPage.mockReset().mockImplementation((query: PersonListQuery) =>
      Promise.resolve(buildPage(query.page)),
    )
  })

  it('URL クエリから検索語・ソート・ページを復元して取得する', async () => {
    renderPage('/people?q=nolan&sort=name&dir=asc&page=2')

    await waitFor(() => expect(mockGetPersonsPage).toHaveBeenCalled())

    expect(lastQuery()).toMatchObject({
      page: 2,
      queryText: 'nolan',
      sortSelection: 'name',
      sortDirection: 'asc',
    })
    expect(screen.getByLabelText('人物を検索')).toHaveValue('nolan')
  })

  it('検索とソートの操作結果を URL クエリへ反映する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetPersonsPage).toHaveBeenCalled())
    // 既定条件では URL にクエリを残さない
    expect(currentSearch()).toBe('')

    await user.type(screen.getByLabelText('人物を検索'), 'nolan{Enter}')
    await user.selectOptions(screen.getByLabelText('並び順'), 'name')
    await user.click(screen.getByRole('button', { name: '昇順' }))

    await waitFor(() => expect(currentSearch()).toBe('?q=nolan&sort=name&dir=asc'))
    expect(lastQuery()).toMatchObject({
      page: 1,
      queryText: 'nolan',
      sortSelection: 'name',
      sortDirection: 'asc',
    })
  })

  it('ページ送りの結果を URL クエリへ反映する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetPersonsPage).toHaveBeenCalled())

    await user.click(screen.getByRole('button', { name: '次' }))

    await waitFor(() => expect(currentSearch()).toBe('?page=2'))
    expect(lastQuery()).toMatchObject({ page: 2 })
  })

  it('詳細ページから戻っても検索語とソート条件を維持する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetPersonsPage).toHaveBeenCalled())

    await user.type(screen.getByLabelText('人物を検索'), 'nolan{Enter}')
    await user.selectOptions(screen.getByLabelText('並び順'), 'name')

    await waitFor(() =>
      expect(lastQuery()).toMatchObject({ queryText: 'nolan', sortSelection: 'name' }),
    )

    await user.click(screen.getByRole('link', { name: /テスト人物/ }))
    await user.click(await screen.findByRole('button', { name: '戻る' }))

    await waitFor(() => expect(screen.getByLabelText('人物を検索')).toHaveValue('nolan'))
    expect(currentSearch()).toBe('?q=nolan&sort=name')
    expect(lastQuery()).toMatchObject({
      page: 1,
      queryText: 'nolan',
      sortSelection: 'name',
    })
    expect(screen.getByLabelText('並び順')).toHaveValue('name')
  })

  it('同一ページへクエリなしで遷移すると入力欄と一覧が既定条件へ戻る', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetPersonsPage).toHaveBeenCalled())

    await user.type(screen.getByLabelText('人物を検索'), 'nolan{Enter}')
    await waitFor(() => expect(currentSearch()).toBe('?q=nolan'))

    // メニューバーの People リンクは同じ一覧ページへの遷移なので再マウントが起きない。
    // URL 由来の条件が変わったことに入力欄が追従する必要がある
    await user.click(screen.getByRole('button', { name: 'People メニュー' }))

    await waitFor(() => expect(screen.getByLabelText('人物を検索')).toHaveValue(''))
    expect(currentSearch()).toBe('')
    expect(lastQuery()).toMatchObject({ page: 1, queryText: '', sortSelection: 'createdAt' })
  })
})
