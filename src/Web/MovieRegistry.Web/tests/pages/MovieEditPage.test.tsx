import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { MovieEditDetail } from '../../src/models/movie'
import { MovieEditPage } from '../../src/pages/MovieEditPage'

const mockGetMovieEditDetail = vi.fn()
const mockDeleteMovie = vi.fn()
const mockUpdateMovieBasicInfo = vi.fn()
const mockFetchTags = vi.fn()
const mockNavigate = vi.fn()
const mockCreateMovie = vi.fn()
const mockUploadMovieImage = vi.fn()
const mockRegisterMovieExternalImage = vi.fn()
const mockUpdateMovieImageType = vi.fn()
const mockDeleteMovieImage = vi.fn()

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

vi.mock('../../src/services/genreService', () => ({
  searchGenres: () => Promise.resolve([]),
  createGenresBulk: () => Promise.resolve([]),
}))

vi.mock('../../src/services/seriesService', () => ({
  fetchSeries: () =>
    Promise.resolve([
      { id: 7, name: 'スター・ウォーズ', thumbnailUrl: null },
      { id: 8, name: 'ロード・オブ・ザ・リング', thumbnailUrl: null },
    ]),
}))

vi.mock('../../src/services/tagService', () => ({
  fetchTags: (kind: string) => mockFetchTags(kind),
}))

vi.mock('../../src/services/movieService', () => ({
  getMovieEditDetail: (id: number) => mockGetMovieEditDetail(id),
  deleteMovie: (id: number) => mockDeleteMovie(id),
  updateMovieBasicInfo: (id: number, request: unknown) =>
    mockUpdateMovieBasicInfo(id, request),
  addMovieCredit: vi.fn(),
  removeMovieCredit: vi.fn(),
  addMovieExternalId: vi.fn(),
  removeMovieExternalId: vi.fn(),
  createMovie: (request: unknown) => mockCreateMovie(request),
  uploadMovieImage: (id: number, file: File, type: string) =>
    mockUploadMovieImage(id, file, type),
  registerMovieExternalImage: (id: number, url: string, type: string) =>
    mockRegisterMovieExternalImage(id, url, type),
  updateMovieImageType: (id: number, imageId: number, type: string) =>
    mockUpdateMovieImageType(id, imageId, type),
  deleteMovieImage: (id: number, imageId: number) => mockDeleteMovieImage(id, imageId),
}))

const buildDetail = (): MovieEditDetail => ({
  id: 42,
  title: 'テスト映画',
  originalTitle: 'Test Movie',
  releasedDate: '2020-01-01',
  runtime: 120,
  countries: [],
  languages: [],
  genres: [],
  series: [],
  overview: '',
  images: [],
  tags: [],
  castCredits: [],
  crewCredits: [],
  externalIds: [],
})

const renderPage = (mode: 'edit' | 'create' = 'edit') =>
  render(
    <MemoryRouter initialEntries={[mode === 'create' ? '/movies/new' : '/movies/42/edit']}>
      <Routes>
        <Route path="/movies/new" element={<MovieEditPage mode="create" />} />
        <Route path="/movies/:id/edit" element={<MovieEditPage />} />
      </Routes>
    </MemoryRouter>,
  )

describe('MovieEditPage 削除機能', () => {
  beforeEach(() => {
    mockGetMovieEditDetail.mockReset().mockResolvedValue(buildDetail())
    mockDeleteMovie.mockReset().mockResolvedValue(undefined)
    mockFetchTags.mockReset().mockResolvedValue([])
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('確認ダイアログで承諾すると削除APIを呼び映画一覧へ遷移する', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    const user = userEvent.setup()

    renderPage()

    const deleteButton = await screen.findByRole('button', { name: /削除の確認/ })
    await user.click(deleteButton)

    await waitFor(() => expect(mockDeleteMovie).toHaveBeenCalledWith(42))
    expect(mockNavigate).toHaveBeenCalledWith('/movies')
  })

  it('確認ダイアログでキャンセルすると削除APIを呼ばない', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    const user = userEvent.setup()

    renderPage()

    const deleteButton = await screen.findByRole('button', { name: /削除の確認/ })
    await user.click(deleteButton)

    expect(mockDeleteMovie).not.toHaveBeenCalled()
    expect(mockNavigate).not.toHaveBeenCalled()
  })

  it('削除に失敗した場合はエラーメッセージを表示し遷移しない', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    mockDeleteMovie.mockRejectedValue(new Error('削除できませんでした'))
    const user = userEvent.setup()

    renderPage()

    const deleteButton = await screen.findByRole('button', { name: /削除の確認/ })
    await user.click(deleteButton)

    expect(await screen.findByRole('alert')).toHaveTextContent('削除できませんでした')
    expect(mockNavigate).not.toHaveBeenCalled()
  })
})

describe('MovieEditPage シリーズ紐付け', () => {
  beforeEach(() => {
    mockGetMovieEditDetail.mockReset().mockResolvedValue(buildDetail())
    mockUpdateMovieBasicInfo.mockReset().mockResolvedValue(buildDetail())
    mockFetchTags.mockReset().mockResolvedValue([])
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('入力した文字列に一致する既存シリーズを候補表示し、選択するとチップになる', async () => {
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('シリーズ'), 'スター')

    const suggestion = await screen.findByRole('button', { name: 'スター・ウォーズ' })
    await user.click(suggestion)

    expect(
      screen.getByRole('button', { name: 'スター・ウォーズ を削除' }),
    ).toBeInTheDocument()
    // 候補にない文字列ではチップを作れないこと
    await user.type(screen.getByLabelText('シリーズ'), '存在しないシリーズ')
    expect(screen.queryByRole('button', { name: '存在しないシリーズ' })).not.toBeInTheDocument()
  })

  it('選択したシリーズを保存時に seriesIds として送信する', async () => {
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('シリーズ'), 'ロード')
    await user.click(await screen.findByRole('button', { name: 'ロード・オブ・ザ・リング' }))
    await user.click(screen.getByRole('button', { name: /変更を保存/ }))

    await waitFor(() => expect(mockUpdateMovieBasicInfo).toHaveBeenCalledTimes(1))
    expect(mockUpdateMovieBasicInfo).toHaveBeenCalledWith(
      42,
      expect.objectContaining({ seriesIds: [8] }),
    )
  })

  it('既存の紐付けをチップとして表示し、削除して保存すると除外される', async () => {
    mockGetMovieEditDetail.mockResolvedValue({
      ...buildDetail(),
      series: [{ id: 7, name: 'スター・ウォーズ' }],
    })
    const user = userEvent.setup()
    renderPage()

    const removeButton = await screen.findByRole('button', {
      name: 'スター・ウォーズ を削除',
    })
    await user.click(removeButton)
    await user.click(screen.getByRole('button', { name: /変更を保存/ }))

    await waitFor(() => expect(mockUpdateMovieBasicInfo).toHaveBeenCalledTimes(1))
    expect(mockUpdateMovieBasicInfo).toHaveBeenCalledWith(
      42,
      expect.objectContaining({ seriesIds: [] }),
    )
  })
})

describe('MovieEditPage タグ付与', () => {
  beforeEach(() => {
    mockGetMovieEditDetail.mockReset().mockResolvedValue(buildDetail())
    mockUpdateMovieBasicInfo.mockReset().mockResolvedValue(buildDetail())
    mockFetchTags.mockReset().mockImplementation((kind: string) =>
      Promise.resolve(
        kind === 'Movie'
          ? [
              { id: 1, name: 'アクション', kind: 'Movie', assignmentCount: 3 },
              { id: 2, name: 'コメディ', kind: 'Movie', assignmentCount: 0 },
            ]
          : [],
      ),
    )
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('映画タグのみが候補に出る（kind=Movie で取得する）', async () => {
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('タグ'), 'ア')

    expect(await screen.findByRole('button', { name: 'アクション' })).toBeInTheDocument()
    expect(mockFetchTags).toHaveBeenCalledWith('Movie')
  })

  it('候補を選択するとチップが追加され入力欄がクリアされる', async () => {
    const user = userEvent.setup()
    renderPage()

    const input = await screen.findByLabelText('タグ')
    await user.type(input, 'アクション')
    await user.click(await screen.findByRole('button', { name: 'アクション' }))

    expect(screen.getByRole('button', { name: 'アクション を削除' })).toBeInTheDocument()
    expect(input).toHaveValue('')
  })

  it('付与済みタグは候補に出ない', async () => {
    mockGetMovieEditDetail.mockResolvedValue({
      ...buildDetail(),
      tags: [{ id: 1, name: 'アクション' }],
    })
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('タグ'), 'ア')

    expect(screen.queryByRole('button', { name: 'アクション' })).not.toBeInTheDocument()
  })

  it('候補にない名称は Enter を押しても付与されない', async () => {
    const user = userEvent.setup()
    renderPage()

    const input = await screen.findByLabelText('タグ')
    await user.type(input, '存在しないタグ')
    await user.keyboard('{Enter}')

    expect(screen.queryByRole('button', { name: '存在しないタグ を削除' })).not.toBeInTheDocument()
  })

  it('保存時に付与したタグが tagIds として送信される', async () => {
    const user = userEvent.setup()
    renderPage()

    const input = await screen.findByLabelText('タグ')
    await user.type(input, 'アクション')
    await user.click(await screen.findByRole('button', { name: 'アクション' }))
    await user.click(screen.getByRole('button', { name: /変更を保存/ }))

    await waitFor(() => expect(mockUpdateMovieBasicInfo).toHaveBeenCalledTimes(1))
    expect(mockUpdateMovieBasicInfo).toHaveBeenCalledWith(
      42,
      expect.objectContaining({ tagIds: [1] }),
    )
  })

  it('タグ候補が1件も登録されていない場合はヒントを表示する', async () => {
    mockFetchTags.mockReset().mockResolvedValue([])
    renderPage()

    expect(
      await screen.findByText('映画タグが登録されていません。タグ管理ページから追加してください。'),
    ).toBeInTheDocument()
  })

  it('タグ一覧の取得に失敗した場合はタグ欄のみエラー表示し、他項目は編集・保存できる', async () => {
    mockFetchTags.mockReset().mockRejectedValue(new Error('network error'))
    const user = userEvent.setup()
    renderPage()

    expect(await screen.findByText('タグ候補の取得に失敗しました。')).toBeInTheDocument()

    // 他項目（タイトル）は編集・保存できる
    const titleInput = screen.getByLabelText('邦題')
    await user.clear(titleInput)
    await user.type(titleInput, '新しいタイトル')
    await user.click(screen.getByRole('button', { name: /変更を保存/ }))

    await waitFor(() => expect(mockUpdateMovieBasicInfo).toHaveBeenCalledTimes(1))
  })
})

describe('MovieEditPage 画像編集', () => {
  const file = new File(['image'], 'poster.png', { type: 'image/png' })
  const externalUrl = 'https://example.com/backdrop.jpg'
  const uploaded = { id: 12, path: '/images/poster.webp', description: 'poster', source: 'LocalStorage' }
  const external = { id: 13, path: externalUrl, description: 'backdrop', source: 'External' }
  const revokeObjectURL = vi.fn()

  beforeEach(() => {
    vi.stubGlobal('URL', class extends URL {
      static createObjectURL = vi.fn(() => 'blob:poster-preview')
      static revokeObjectURL = revokeObjectURL
    })
    revokeObjectURL.mockClear()
    mockGetMovieEditDetail.mockReset().mockResolvedValue(buildDetail())
    mockCreateMovie.mockReset()
    mockUpdateMovieBasicInfo.mockReset().mockResolvedValue(buildDetail())
    mockFetchTags.mockReset().mockResolvedValue([])
    mockNavigate.mockReset()
    mockUploadMovieImage.mockReset().mockResolvedValue(uploaded)
    mockRegisterMovieExternalImage.mockReset().mockResolvedValue(external)
    mockUpdateMovieImageType.mockReset().mockResolvedValue({ ...uploaded, description: 'backdrop' })
    mockDeleteMovieImage.mockReset().mockResolvedValue(undefined)
  })

  afterEach(() => {
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
  })

  it('映画作成後に画像を送信し、部分失敗した画像を追加し直しても映画を二重作成しない', async () => {
    const created = { ...buildDetail(), id: 81, title: '新規映画' }
    mockCreateMovie.mockResolvedValue(created)
    mockGetMovieEditDetail.mockResolvedValue({
      ...created,
      images: [{ id: '12', url: uploaded.path, altText: '登録済みポスター', description: 'poster' }],
    })
    mockRegisterMovieExternalImage.mockRejectedValueOnce(new Error('外部画像を登録できませんでした'))
    const user = userEvent.setup()

    renderPage('create')

    await user.type(await screen.findByLabelText('邦題'), created.title)
    await user.upload(screen.getByLabelText('画像ファイル'), file)
    await user.selectOptions(screen.getByLabelText('画像種別'), 'poster')
    await user.selectOptions(screen.getByLabelText('登録する画像の種別'), 'backdrop')
    await user.type(screen.getByLabelText('画像のURL'), externalUrl)
    await user.click(screen.getByRole('button', { name: 'URLから画像を追加' }))
    expect(screen.getAllByRole('img', { name: /映画 の画像/ })).toHaveLength(2)
    expect(mockUploadMovieImage).not.toHaveBeenCalled()
    expect(mockRegisterMovieExternalImage).not.toHaveBeenCalled()
    expect(mockUpdateMovieImageType).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: /映画を登録/ }))

    expect(await screen.findByText(/映画を登録しましたが、一部の画像を登録できませんでした/)).toBeVisible()
    expect(screen.getByText(`${externalUrl}: 外部画像を登録できませんでした`)).toBeVisible()
    expect(screen.getByRole('img', { name: '登録済みポスター' })).toHaveAttribute('src', uploaded.path)
    expect(mockGetMovieEditDetail).toHaveBeenCalledWith(81)
    expect(mockUploadMovieImage).toHaveBeenCalledWith(81, file, 'poster')
    expect(mockRegisterMovieExternalImage).toHaveBeenCalledWith(81, externalUrl, 'backdrop')
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:poster-preview')
    expect(mockNavigate).not.toHaveBeenCalled()

    await user.type(screen.getByLabelText('画像のURL'), externalUrl)
    await user.click(screen.getByRole('button', { name: 'URLから画像を追加' }))
    expect(mockRegisterMovieExternalImage).toHaveBeenLastCalledWith(81, externalUrl, 'backdrop')
    await user.click(screen.getByRole('button', { name: /変更を保存/ }))

    expect(mockUpdateMovieBasicInfo).toHaveBeenCalledWith(81, expect.objectContaining({ title: created.title }))
    expect(mockCreateMovie).toHaveBeenCalledTimes(1)
    expect(mockUploadMovieImage).toHaveBeenCalledTimes(1)
    expect(mockNavigate).toHaveBeenCalledWith('/movies/81')
  })

  it('既存映画の追加・種別変更・削除を即時反映し、基本情報の破棄時は確認する', async () => {
    const user = userEvent.setup()
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)

    renderPage()

    await user.selectOptions(await screen.findByLabelText('アップロードする画像の種別'), 'poster')
    await user.upload(screen.getByLabelText('画像ファイル'), file)
    const poster = await screen.findByRole('img', { name: 'テスト映画 の画像 1' })
    expect(poster).toHaveAttribute('src', uploaded.path)
    expect(mockUploadMovieImage).toHaveBeenCalledWith(42, file, 'poster')

    const imageType = screen.getByLabelText('画像種別')
    await user.selectOptions(imageType, 'backdrop')
    expect(mockUpdateMovieImageType).toHaveBeenCalledWith(42, 12, 'backdrop')
    expect(imageType).toHaveValue('backdrop')

    await user.click(screen.getByRole('button', { name: '画像を削除' }))
    expect(mockDeleteMovieImage).toHaveBeenCalledWith(42, 12)
    expect(poster).not.toBeInTheDocument()

    await user.selectOptions(screen.getByLabelText('登録する画像の種別'), 'backdrop')
    await user.type(screen.getByLabelText('画像のURL'), externalUrl)
    await user.click(screen.getByRole('button', { name: 'URLから画像を追加' }))
    expect(await screen.findByRole('img', { name: 'テスト映画 の画像 1' })).toHaveAttribute('src', externalUrl)
    expect(mockRegisterMovieExternalImage).toHaveBeenCalledWith(42, externalUrl, 'backdrop')

    await user.type(screen.getByLabelText('邦題'), '変更')
    confirm.mockReturnValueOnce(false)
    await user.click(screen.getByRole('button', { name: 'キャンセル' }))
    expect(confirm).toHaveBeenLastCalledWith('変更を破棄しますか？')
    expect(mockNavigate).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: 'キャンセル' }))
    expect(mockNavigate).toHaveBeenCalledWith('/movies/42')
    expect(mockUpdateMovieBasicInfo).not.toHaveBeenCalled()
    expect(mockDeleteMovieImage).toHaveBeenCalledTimes(1)
  })

  it('新規登録で保留画像だけがある場合も破棄を確認し、ページ離脱でプレビューを解放する', async () => {
    const user = userEvent.setup()
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true)
    const page = renderPage('create')

    await user.upload(await screen.findByLabelText('画像ファイル'), file)
    const discard = screen.getByRole('button', { name: 'キャンセル' })
    await user.click(discard)
    expect(confirm).toHaveBeenLastCalledWith('変更を破棄しますか？')
    expect(mockNavigate).not.toHaveBeenCalled()
    expect(revokeObjectURL).not.toHaveBeenCalled()
    expect(screen.getByRole('img', { name: '映画 の画像 1' })).toHaveAttribute('src', 'blob:poster-preview')

    await user.click(discard)
    expect(mockNavigate).toHaveBeenCalledWith('/settings/movie-registration')
    page.unmount()
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:poster-preview')
    expect(mockCreateMovie).not.toHaveBeenCalled()
    expect(mockUploadMovieImage).not.toHaveBeenCalled()
  })
})
