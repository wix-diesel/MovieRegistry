import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { PersonListPageResult, PersonListQuery } from '../../src/models/person'
import type { TagItem } from '../../src/models/tag'
import { TaggedPersonsPage } from '../../src/pages/TaggedPersonsPage'

const mockGetPersonsPage = vi.fn()
const mockFetchTag = vi.fn()

vi.mock('../../src/services/personService', () => ({
  getPersonsPage: (query: PersonListQuery) => mockGetPersonsPage(query),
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

const personTag: TagItem = { id: 5, name: 'ベテラン', kind: 'Person', assignmentCount: 4 }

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

const renderPage = (initialEntry = '/tags/5/persons') =>
  render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <Routes>
        <Route path="/tags/:id/persons" element={<TaggedPersonsPage />} />
      </Routes>
    </MemoryRouter>,
  )

const lastQuery = (): PersonListQuery =>
  mockGetPersonsPage.mock.calls[mockGetPersonsPage.mock.calls.length - 1][0] as PersonListQuery

describe('TaggedPersonsPage', () => {
  beforeEach(() => {
    mockGetPersonsPage
      .mockReset()
      .mockImplementation((query: PersonListQuery) => Promise.resolve(buildPage(query.page)))
    mockFetchTag.mockReset().mockResolvedValue(personTag)
  })

  it('URL のタグ ID で人物一覧を取得する', async () => {
    renderPage()

    await waitFor(() => expect(mockGetPersonsPage).toHaveBeenCalled())

    expect(mockFetchTag).toHaveBeenCalledWith(5)
    expect(lastQuery()).toMatchObject({ page: 1, tagId: 5 })
  })

  it('見出しにタグ名を表示する', async () => {
    renderPage()

    await waitFor(() =>
      expect(screen.getByRole('heading', { name: '「ベテラン」の人物' })).toBeInTheDocument(),
    )
    expect(screen.getByText('テスト人物')).toBeInTheDocument()
  })

  it('ページ送りしてもタグ ID を維持する', async () => {
    const user = userEvent.setup()
    renderPage()

    await waitFor(() => expect(mockGetPersonsPage).toHaveBeenCalled())

    await user.click(screen.getByRole('button', { name: '次' }))

    await waitFor(() => expect(lastQuery()).toMatchObject({ page: 2, tagId: 5 }))
  })

  it('タグ ID が不正な場合はエラーを表示して取得しない', async () => {
    renderPage('/tags/abc/persons')

    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('タグ ID が不正です。'))
    expect(mockGetPersonsPage).not.toHaveBeenCalled()
  })

  it('映画タグを指定した場合は種別違いを知らせる', async () => {
    mockFetchTag.mockResolvedValue({ ...personTag, kind: 'Movie' })

    renderPage()

    await waitFor(() =>
      expect(screen.getByRole('alert')).toHaveTextContent('このタグは人物タグではありません。'),
    )
  })
})
