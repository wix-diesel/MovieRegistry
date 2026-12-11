import React from 'react'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { TagManagementPage } from '../../src/pages/TagManagementPage'
import type { TagItem } from '../../src/models/tag'
import { ApiError } from '../../src/services/httpClient'

const mockFetchTags = vi.fn()
const mockCreateTag = vi.fn()
const mockUpdateTag = vi.fn()
const mockDeleteTag = vi.fn()
const mockNavigate = vi.fn()

vi.mock('react-router-dom', async () => {
  const actual = await vi.importActual<typeof import('react-router-dom')>('react-router-dom')
  return {
    ...actual,
    useNavigate: () => mockNavigate,
  }
})

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'account-name' }),
}))

vi.mock('../../src/services/tagService', () => ({
  fetchTags: (...args: unknown[]) => mockFetchTags(...args),
  createTag: (...args: unknown[]) => mockCreateTag(...args),
  updateTag: (...args: unknown[]) => mockUpdateTag(...args),
  deleteTag: (...args: unknown[]) => mockDeleteTag(...args),
}))

const movieTags: TagItem[] = [
  { id: 1, name: 'Action', kind: 'Movie', assignmentCount: 3 },
  { id: 2, name: 'Drama', kind: 'Movie', assignmentCount: 0 },
]
const personTags: TagItem[] = [{ id: 3, name: 'Veteran', kind: 'Person', assignmentCount: 1 }]

const renderPage = () =>
  render(
    <MemoryRouter>
      <TagManagementPage />
    </MemoryRouter>,
  )

describe('TagManagementPage', () => {
  beforeEach(() => {
    mockFetchTags.mockReset()
    mockCreateTag.mockReset()
    mockUpdateTag.mockReset()
    mockDeleteTag.mockReset()
    mockNavigate.mockReset()

    mockFetchTags.mockImplementation(async (kind: string) =>
      kind === 'Movie' ? movieTags : personTags,
    )
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('初期表示では映画タグの一覧を取得する', async () => {
    renderPage()

    await screen.findByText('Action')
    expect(mockFetchTags).toHaveBeenCalledWith('Movie')
    expect(screen.getByText('Drama')).toBeInTheDocument()
  })

  it('種別タブを切り替えると一覧が入れ替わる', async () => {
    const user = userEvent.setup()
    renderPage()

    await screen.findByText('Action')

    await user.click(screen.getByRole('button', { name: '人物タグ' }))

    await screen.findByText('Veteran')
    expect(screen.queryByText('Action')).not.toBeInTheDocument()
    expect(mockFetchTags).toHaveBeenCalledWith('Person')
  })

  it('タグを追加すると一覧に反映される', async () => {
    const user = userEvent.setup()
    mockCreateTag.mockResolvedValue({ id: 4, name: 'Comedy', kind: 'Movie', assignmentCount: 0 })

    renderPage()
    await screen.findByText('Action')

    await user.type(screen.getByLabelText('新しいタグ名'), 'Comedy')
    await user.click(screen.getByRole('button', { name: 'タグを追加' }))

    await screen.findByText('Comedy')
    expect(mockCreateTag).toHaveBeenCalledWith('Comedy', 'Movie')
  })

  it('名称変更するとレスポンスの assignmentCount で上書きせず名称のみ差し替える', async () => {
    const user = userEvent.setup()
    // PUT レスポンスは assignmentCount が常に 0 で返る想定
    mockUpdateTag.mockResolvedValue({ id: 1, name: 'Action Movies', kind: 'Movie', assignmentCount: 0 })

    renderPage()
    await screen.findByText('Action')

    await user.click(screen.getByLabelText('Action を編集'))
    const dialog = await screen.findByRole('dialog')
    const input = within(dialog).getByLabelText('タグ名')
    expect(input).toHaveFocus()
    await user.clear(input)
    await user.type(input, 'Action Movies')
    await user.click(within(dialog).getByRole('button', { name: '変更を保存' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

    const row = screen.getByText('Action Movies').closest('tr')
    expect(row).not.toBeNull()
    // 更新前の割り当て件数（3）が保たれ、レスポンスの 0 で上書きされていないこと
    expect(within(row as HTMLElement).getByText('3件')).toBeInTheDocument()
  })

  it('削除確認ダイアログに割り当て件数を表示する', async () => {
    const user = userEvent.setup()
    renderPage()
    await screen.findByText('Action')

    await user.click(screen.getByLabelText('Action を削除'))

    expect(await screen.findByText(/3 件の割り当てが解除されます/)).toBeInTheDocument()
  })

  it('削除を確定すると一覧から取り除かれる', async () => {
    const user = userEvent.setup()
    mockDeleteTag.mockResolvedValue(undefined)

    renderPage()
    await screen.findByText('Action')

    await user.click(screen.getByLabelText('Action を削除'))
    const dialog = await screen.findByRole('dialog')
    await user.click(within(dialog).getByRole('button', { name: '削除する' }))

    await waitFor(() => expect(screen.queryByText('Action')).not.toBeInTheDocument())
    expect(mockDeleteTag).toHaveBeenCalledWith(1)
  })

  it('追加に失敗した場合は一覧を変更前のまま保つ', async () => {
    const user = userEvent.setup()
    mockCreateTag.mockRejectedValue(new ApiError('同じ名称のタグが既に存在します。', 400))

    renderPage()
    await screen.findByText('Action')

    await user.type(screen.getByLabelText('新しいタグ名'), 'Action')
    await user.click(screen.getByRole('button', { name: 'タグを追加' }))

    expect(await screen.findByText('同じ名称のタグが既に存在します。')).toBeInTheDocument()
    // 一覧は変更前のまま（Action は1件のみ）
    expect(screen.getAllByText('Action')).toHaveLength(1)
  })
})
