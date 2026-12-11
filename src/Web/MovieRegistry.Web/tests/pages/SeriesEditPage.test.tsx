import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { MovieCardItem } from '../../src/models/movie'
import type { SeriesDetail } from '../../src/models/series'
import { SeriesEditPage } from '../../src/pages/SeriesEditPage'

const mockGetSeriesDetail = vi.fn()
const mockCreateSeries = vi.fn()
const mockUpdateSeries = vi.fn()
const mockUploadSeriesImage = vi.fn()
const mockAddMovieToSeries = vi.fn()
const mockRemoveMovieFromSeries = vi.fn()
const mockGetMoviesPage = vi.fn()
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

vi.mock('../../src/services/seriesService', () => ({
  getSeriesDetail: (id: number) => mockGetSeriesDetail(id),
  createSeries: (input: unknown) => mockCreateSeries(input),
  updateSeries: (id: number, input: unknown) => mockUpdateSeries(id, input),
  uploadSeriesImage: (id: number, file: File, imageType: string) =>
    mockUploadSeriesImage(id, file, imageType),
  addMovieToSeries: (seriesId: number, movieId: number) =>
    mockAddMovieToSeries(seriesId, movieId),
  removeMovieFromSeries: (seriesId: number, movieId: number) =>
    mockRemoveMovieFromSeries(seriesId, movieId),
}))

vi.mock('../../src/services/movieService', () => ({
  getMoviesPage: (query: unknown) => mockGetMoviesPage(query),
}))

const buildSeries = (): SeriesDetail => ({
  id: 3,
  name: 'ノワール・コレクション',
  description: '説明文',
  posterUrl: 'https://example.com/poster.png',
  backdropUrl: 'https://example.com/backdrop.png',
  movieCount: 1,
})

const buildMovies = (): MovieCardItem[] => [
  {
    id: 11,
    title: 'ミッドナイト・プロトコル',
    posterUrl: null,
    releasedYear: 2023,
    runtime: 120,
    isOwned: false,
  },
]

// ページング検証用に指定件数の映画を公開年昇順で生成する
const buildManyMovies = (count: number): MovieCardItem[] =>
  Array.from({ length: count }, (_, index) => ({
    id: index + 1,
    title: `作品 ${index + 1}`,
    posterUrl: null,
    releasedYear: 2000 + index,
    runtime: 100,
    isOwned: false,
  }))

const renderEditPage = () =>
  render(
    <MemoryRouter initialEntries={['/series/3/edit']}>
      <Routes>
        <Route path="/series/:id/edit" element={<SeriesEditPage />} />
      </Routes>
    </MemoryRouter>,
  )

const renderCreatePage = () =>
  render(
    <MemoryRouter initialEntries={['/series/new']}>
      <Routes>
        <Route path="/series/new" element={<SeriesEditPage mode="create" />} />
      </Routes>
    </MemoryRouter>,
  )

describe('SeriesEditPage', () => {
  beforeEach(() => {
    // jsdom には Object URL API がないためスタブする
    let objectUrlSequence = 0
    URL.createObjectURL = vi.fn(() => `blob:preview-${++objectUrlSequence}`)
    URL.revokeObjectURL = vi.fn()

    mockGetSeriesDetail
      .mockReset()
      .mockResolvedValue({ series: buildSeries(), movies: buildMovies() })
    mockCreateSeries.mockReset().mockResolvedValue({ ...buildSeries(), id: 9 })
    mockUpdateSeries.mockReset().mockResolvedValue(buildSeries())
    mockUploadSeriesImage.mockReset().mockResolvedValue(buildSeries())
    mockAddMovieToSeries.mockReset().mockResolvedValue(undefined)
    mockRemoveMovieFromSeries.mockReset().mockResolvedValue(undefined)
    mockGetMoviesPage.mockReset().mockResolvedValue({
      page: 1,
      totalPage: 1,
      totalResults: 2,
      results: [
        {
          id: 21,
          title: '追加候補A',
          releasedYearDisplay: '2020',
          runtimeDisplay: '100 min',
          thumbnailUrl: null,
          reviewScoreDisplay: '-',
          tmdbScoreDisplay: null,
          owned: false,
        },
        {
          id: 22,
          title: '追加候補B',
          releasedYearDisplay: '2021',
          runtimeDisplay: '110 min',
          thumbnailUrl: null,
          reviewScoreDisplay: '-',
          tmdbScoreDisplay: null,
          owned: false,
        },
      ],
    })
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('編集モードでは既存の値を表示し、保存すると更新APIを呼び詳細ページへ遷移する', async () => {
    const user = userEvent.setup()

    renderEditPage()

    const nameInput = await screen.findByLabelText('シリーズ名')
    expect(nameInput).toHaveValue('ノワール・コレクション')
    expect(screen.getByLabelText('説明')).toHaveValue('説明文')
    expect(screen.getByText('ミッドナイト・プロトコル')).toBeInTheDocument()

    await user.clear(nameInput)
    await user.type(nameInput, '新しい名前')
    await user.click(screen.getByRole('button', { name: '変更を保存' }))

    await waitFor(() =>
      expect(mockUpdateSeries).toHaveBeenCalledWith(3, {
        name: '新しい名前',
        description: '説明文',
        posterUrl: 'https://example.com/poster.png',
        backdropUrl: 'https://example.com/backdrop.png',
      }),
    )
    expect(mockNavigate).toHaveBeenCalledWith('/series/3')
  })

  it('シリーズ名が空の場合はエラーを表示し保存APIを呼ばない', async () => {
    const user = userEvent.setup()

    renderEditPage()

    const nameInput = await screen.findByLabelText('シリーズ名')
    await user.clear(nameInput)
    await user.click(screen.getByRole('button', { name: '変更を保存' }))

    expect(await screen.findByText('シリーズ名は必須です。')).toBeInTheDocument()
    expect(mockUpdateSeries).not.toHaveBeenCalled()
  })

  it('作成モードでは保存前に選んだ映画を含めて作成APIを呼ぶ', async () => {
    const user = userEvent.setup()

    renderCreatePage()

    const nameInput = await screen.findByLabelText('シリーズ名')
    await user.click(screen.getByRole('button', { name: '映画を追加' }))
    await user.type(screen.getByRole('searchbox', { name: '作品名' }), '追加候補')
    await user.click(await screen.findByRole('button', { name: /追加候補B/ }))
    await user.click(screen.getByRole('button', { name: /追加候補A/ }))
    await user.click(screen.getByRole('button', { name: '選択した映画を追加' }))
    expect(mockGetSeriesDetail).not.toHaveBeenCalled()

    await user.type(nameInput, '新規シリーズ')
    await user.click(screen.getByRole('button', { name: 'シリーズを登録' }))

    await waitFor(() =>
      expect(mockCreateSeries).toHaveBeenCalledWith({
        name: '新規シリーズ',
        description: null,
        posterUrl: null,
        backdropUrl: null,
        movieIds: [22, 21],
      }),
    )
    expect(mockNavigate).toHaveBeenCalledWith('/series/9')
  })

  it('確認ダイアログで承諾すると映画をシリーズから外して再取得する', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    const user = userEvent.setup()

    renderEditPage()

    const removeButton = await screen.findByRole('button', {
      name: 'ミッドナイト・プロトコル をシリーズから外す',
    })
    await user.click(removeButton)

    await waitFor(() => expect(mockRemoveMovieFromSeries).toHaveBeenCalledWith(3, 11))
    expect(mockGetSeriesDetail).toHaveBeenCalledTimes(2)
  })

  it('収録作品が1ページを超える場合はページ送りで残りの作品を表示する', async () => {
    mockGetSeriesDetail.mockResolvedValue({
      series: { ...buildSeries(), movieCount: 12 },
      movies: buildManyMovies(12),
    })
    const user = userEvent.setup()

    renderEditPage()

    expect(await screen.findByText('作品 1')).toBeInTheDocument()
    expect(screen.getByText('作品 10')).toBeInTheDocument()
    expect(screen.queryByText('作品 11')).not.toBeInTheDocument()
    expect(screen.getByText('12作品中 1–10作品を表示')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: '2' }))

    expect(await screen.findByText('作品 11')).toBeInTheDocument()
    expect(screen.getByText('作品 12')).toBeInTheDocument()
    expect(screen.queryByText('作品 1')).not.toBeInTheDocument()
    expect(screen.getByText('12作品中 11–12作品を表示')).toBeInTheDocument()
  })

  it('ポスターと背景画像を選択すると保存時にそれぞれの種別でアップロードする', async () => {
    const user = userEvent.setup()

    renderEditPage()
    const posterInput = await screen.findByLabelText('ポスターの画像ファイル')
    const backdropInput = screen.getByLabelText('背景画像の画像ファイル')

    await user.upload(posterInput, new File(['poster'], 'poster.png', { type: 'image/png' }))
    await user.upload(
      backdropInput,
      new File(['backdrop'], 'backdrop.png', { type: 'image/png' }),
    )

    await user.click(screen.getByRole('button', { name: '変更を保存' }))

    await waitFor(() => expect(mockUploadSeriesImage).toHaveBeenCalledTimes(2))
    expect(mockUploadSeriesImage.mock.calls[0][2]).toBe('poster')
    expect(mockUploadSeriesImage.mock.calls[1][2]).toBe('backdrop')
    expect(mockNavigate).toHaveBeenCalledWith('/series/3')
  })

  it('複数選択した映画をまとめて追加し、一覧を再取得してダイアログを閉じる', async () => {
    const user = userEvent.setup()

    renderEditPage()

    await user.click(await screen.findByRole('button', { name: /映画を追加/ }))
    await user.type(screen.getByPlaceholderText('作品名で検索'), '追加候補')

    await user.click(await screen.findByRole('button', { name: /追加候補A/ }))
    await user.click(screen.getByRole('button', { name: /追加候補B/ }))
    await user.click(screen.getByRole('button', { name: '選択した映画を追加' }))

    await waitFor(() => expect(mockAddMovieToSeries).toHaveBeenCalledTimes(2))
    expect(mockAddMovieToSeries).toHaveBeenCalledWith(3, 21)
    expect(mockAddMovieToSeries).toHaveBeenCalledWith(3, 22)
    // 追加後に一覧を再取得し、ダイアログを閉じる
    expect(mockGetSeriesDetail).toHaveBeenCalledTimes(2)
    await waitFor(() =>
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument(),
    )
  })

  it('一部の映画の追加に失敗した場合は件数を表示しダイアログを閉じない', async () => {
    mockAddMovieToSeries.mockImplementation((_seriesId: number, movieId: number) =>
      movieId === 22 ? Promise.reject(new Error('failed')) : Promise.resolve(undefined),
    )
    const user = userEvent.setup()

    renderEditPage()

    await user.click(await screen.findByRole('button', { name: /映画を追加/ }))
    await user.type(screen.getByPlaceholderText('作品名で検索'), '追加候補')

    await user.click(await screen.findByRole('button', { name: /追加候補A/ }))
    await user.click(screen.getByRole('button', { name: /追加候補B/ }))
    await user.click(screen.getByRole('button', { name: '選択した映画を追加' }))

    expect(await screen.findByText('1 件の映画を追加できませんでした。')).toBeInTheDocument()
    // 成功した分は反映されるため一覧は再取得される
    expect(mockGetSeriesDetail).toHaveBeenCalledTimes(2)
    expect(screen.getByRole('dialog')).toBeInTheDocument()
  })

  it('確認ダイアログでキャンセルすると解除APIを呼ばない', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    const user = userEvent.setup()

    renderEditPage()

    const removeButton = await screen.findByRole('button', {
      name: 'ミッドナイト・プロトコル をシリーズから外す',
    })
    await user.click(removeButton)

    expect(mockRemoveMovieFromSeries).not.toHaveBeenCalled()
  })
})
