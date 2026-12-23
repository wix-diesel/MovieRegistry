import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { PersonDetail } from '../../src/models/personDetail'
import { PersonEditPage } from '../../src/pages/PersonEditPage'

const mockGetPersonDetail = vi.fn()
const mockDeletePerson = vi.fn()
const mockCreatePerson = vi.fn()
const mockUpdatePerson = vi.fn()
const mockNavigate = vi.fn()

vi.mock('react-router-dom', async () => {
  const actual = await vi.importActual<typeof import('react-router-dom')>('react-router-dom')
  return {
    ...actual,
    useNavigate: () => mockNavigate,
    // ナビゲーションガードはテスト対象外のため無効化する
    useBlocker: () => ({ state: 'unblocked', proceed: vi.fn(), reset: vi.fn() }),
  }
})

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'account-name' }),
}))

vi.mock('../../src/services/personService', () => ({
  getPersonDetail: (id: number) => mockGetPersonDetail(id),
  deletePerson: (id: number) => mockDeletePerson(id),
  createPerson: (request: unknown) => mockCreatePerson(request),
  updatePerson: (id: number, request: unknown) => mockUpdatePerson(id, request),
  uploadPersonImage: vi.fn(),
  registerExternalImage: vi.fn(),
}))

const mockFetchTags = vi.fn()

vi.mock('../../src/services/tagService', () => ({
  fetchTags: (kind: string) => mockFetchTags(kind),
}))

const buildDetail = (): PersonDetail => ({
  id: 7,
  name: 'テスト人物',
  englishName: 'Test Person',
  gender: 'Man',
  birthday: '1980-01-01',
  deathDate: null,
  biography: '',
  primaryImageUrl: null,
  imageUrls: [],
  tags: [],
})

const renderPage = () =>
  render(
    <MemoryRouter initialEntries={['/persons/7/edit']}>
      <Routes>
        <Route path="/persons/:id/edit" element={<PersonEditPage />} />
      </Routes>
    </MemoryRouter>,
  )

const renderCreatePage = () =>
  render(
    <MemoryRouter initialEntries={['/persons/new']}>
      <Routes>
        <Route path="/persons/new" element={<PersonEditPage mode="create" />} />
      </Routes>
    </MemoryRouter>,
  )

describe('PersonEditPage 削除機能', () => {
  beforeEach(() => {
    mockGetPersonDetail.mockReset().mockResolvedValue(buildDetail())
    mockDeletePerson.mockReset().mockResolvedValue(undefined)
    mockFetchTags.mockReset().mockResolvedValue([])
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('確認ダイアログで承諾すると削除APIを呼び人物一覧へ遷移する', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    const user = userEvent.setup()

    renderPage()

    const deleteButton = await screen.findByRole('button', { name: /削除の確認/ })
    await user.click(deleteButton)

    await waitFor(() => expect(mockDeletePerson).toHaveBeenCalledWith(7))
    expect(mockNavigate).toHaveBeenCalledWith('/people')
  })

  it('確認ダイアログでキャンセルすると削除APIを呼ばない', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    const user = userEvent.setup()

    renderPage()

    const deleteButton = await screen.findByRole('button', { name: /削除の確認/ })
    await user.click(deleteButton)

    expect(mockDeletePerson).not.toHaveBeenCalled()
    expect(mockNavigate).not.toHaveBeenCalled()
  })

  it('削除に失敗した場合はエラーメッセージを表示し遷移しない', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    mockDeletePerson.mockRejectedValue(new Error('削除できませんでした'))
    const user = userEvent.setup()

    renderPage()

    const deleteButton = await screen.findByRole('button', { name: /削除の確認/ })
    await user.click(deleteButton)

    expect(await screen.findByRole('alert')).toHaveTextContent('削除できませんでした')
    expect(mockNavigate).not.toHaveBeenCalled()
  })
})

describe('PersonEditPage 作成モード', () => {
  beforeEach(() => {
    mockGetPersonDetail.mockReset()
    mockCreatePerson.mockReset().mockResolvedValue({ ...buildDetail(), id: 42 })
    mockUpdatePerson.mockReset().mockResolvedValue(buildDetail())
    mockFetchTags.mockReset().mockResolvedValue([])
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('人物取得APIを呼ばず、削除ボタンを表示しない', async () => {
    renderCreatePage()

    expect(await screen.findByRole('button', { name: /人物を登録/ })).toBeInTheDocument()
    expect(mockGetPersonDetail).not.toHaveBeenCalled()
    expect(screen.queryByRole('button', { name: /削除の確認/ })).not.toBeInTheDocument()
  })

  it('日本語名を入力して保存すると作成APIを呼び詳細ページへ遷移する', async () => {
    const user = userEvent.setup()

    renderCreatePage()

    await user.type(await screen.findByLabelText('日本語名'), '新規人物')
    await user.type(screen.getByLabelText('名前（現地）'), 'New Person')
    await user.click(screen.getByRole('button', { name: /人物を登録/ }))

    await waitFor(() =>
      expect(mockCreatePerson).toHaveBeenCalledWith({
        name: '新規人物',
        englishName: 'New Person',
        birthday: null,
        gender: 'Unknown',
        biography: '',
        imageUrls: [],
      }),
    )
    // 画像が無い場合は追加の更新を行わない
    expect(mockUpdatePerson).not.toHaveBeenCalled()
    expect(mockNavigate).toHaveBeenCalledWith('/persons/42')
  })

  it('日本語名が未入力の場合は作成APIを呼ばずエラーを表示する', async () => {
    const user = userEvent.setup()

    renderCreatePage()

    await user.click(await screen.findByRole('button', { name: /人物を登録/ }))

    expect(await screen.findByText('日本語名は必須です。')).toBeInTheDocument()
    expect(mockCreatePerson).not.toHaveBeenCalled()
    expect(mockNavigate).not.toHaveBeenCalled()
  })

  it('作成に失敗した場合はエラーメッセージを表示し遷移しない', async () => {
    mockCreatePerson.mockRejectedValue(new Error('作成できませんでした'))
    const user = userEvent.setup()

    renderCreatePage()

    await user.type(await screen.findByLabelText('日本語名'), '新規人物')
    await user.click(screen.getByRole('button', { name: /人物を登録/ }))

    expect(await screen.findByRole('alert')).toHaveTextContent('作成できませんでした')
    expect(mockNavigate).not.toHaveBeenCalled()
  })
})

describe('PersonEditPage タグ付与', () => {
  beforeEach(() => {
    mockGetPersonDetail.mockReset().mockResolvedValue(buildDetail())
    mockCreatePerson.mockReset().mockResolvedValue({ ...buildDetail(), id: 42 })
    mockUpdatePerson.mockReset().mockResolvedValue(buildDetail())
    mockFetchTags.mockReset().mockImplementation((kind: string) =>
      Promise.resolve(
        kind === 'Person'
          ? [
              { id: 1, name: 'ベテラン', kind: 'Person', assignmentCount: 2 },
              { id: 2, name: '新人', kind: 'Person', assignmentCount: 0 },
            ]
          : [],
      ),
    )
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('人物タグのみが候補に出て映画タグは出ない（kind=Person で取得する）', async () => {
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('タグ'), 'ベ')

    expect(await screen.findByRole('button', { name: 'ベテラン' })).toBeInTheDocument()
    expect(mockFetchTags).toHaveBeenCalledWith('Person')
  })

  it('候補を選択するとチップが追加され入力欄がクリアされる', async () => {
    const user = userEvent.setup()
    renderPage()

    const input = await screen.findByLabelText('タグ')
    expect(screen.queryByText('未保存の変更があります')).not.toBeInTheDocument()
    await user.type(input, 'ベテラン')
    expect(screen.getByText('未保存の変更があります')).toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: 'ベテラン' }))

    expect(screen.getByRole('button', { name: 'ベテラン を削除' })).toBeInTheDocument()
    expect(input).toHaveValue('')
    expect(screen.getByText('未保存の変更があります')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'ベテラン を削除' }))
    expect(screen.queryByText('未保存の変更があります')).not.toBeInTheDocument()
  })

  it('付与済みタグは候補に出ない', async () => {
    mockGetPersonDetail.mockResolvedValue({
      ...buildDetail(),
      tags: [{ id: 1, name: 'ベテラン' }],
    })
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('タグ'), 'ベ')

    expect(screen.queryByRole('button', { name: 'ベテラン' })).not.toBeInTheDocument()
  })

  it('候補にない名称は Enter を押しても付与されない', async () => {
    const user = userEvent.setup()
    renderPage()

    const input = await screen.findByLabelText('タグ')
    await user.type(input, '存在しないタグ')
    await user.keyboard('{Enter}')

    expect(screen.queryByRole('button', { name: '存在しないタグ を削除' })).not.toBeInTheDocument()
  })

  it('個別の取り外しができる', async () => {
    mockGetPersonDetail.mockResolvedValue({
      ...buildDetail(),
      tags: [{ id: 1, name: 'ベテラン' }],
    })
    const user = userEvent.setup()
    renderPage()

    const removeButton = await screen.findByRole('button', { name: 'ベテラン を削除' })
    await user.click(removeButton)

    expect(screen.queryByRole('button', { name: 'ベテラン を削除' })).not.toBeInTheDocument()
  })

  it('保存時に付与したタグが tagIds として送信される', async () => {
    const user = userEvent.setup()
    renderPage()

    const input = await screen.findByLabelText('タグ')
    await user.type(input, 'ベテラン')
    await user.click(await screen.findByRole('button', { name: 'ベテラン' }))
    await user.click(screen.getByRole('button', { name: /変更を保存/ }))

    await waitFor(() => expect(mockUpdatePerson).toHaveBeenCalledTimes(1))
    expect(mockUpdatePerson).toHaveBeenCalledWith(
      7,
      expect.objectContaining({ tagIds: [1] }),
    )
  })
})

