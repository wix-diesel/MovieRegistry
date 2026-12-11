import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { MovieEditPage } from '../../src/pages/MovieEditPage'

const mockCreateMovie = vi.fn()
const mockGetMovieEditDetail = vi.fn()
const mockRegisterMovieExternalImage = vi.fn()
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

vi.mock('../../src/services/genreService', () => ({
  searchGenres: () => Promise.resolve([]),
  createGenresBulk: () => Promise.resolve([]),
}))

vi.mock('../../src/services/seriesService', () => ({
  fetchSeries: () =>
    Promise.resolve([{ id: 7, name: 'スター・ウォーズ', thumbnailUrl: null }]),
}))

vi.mock('../../src/services/tagService', () => ({
  fetchTags: () => Promise.resolve([]),
}))

vi.mock('../../src/services/movieService', () => ({
  createMovie: (request: unknown) => mockCreateMovie(request),
  getMovieEditDetail: (id: number) => mockGetMovieEditDetail(id),
  deleteMovie: vi.fn(),
  updateMovieBasicInfo: vi.fn(),
  addMovieCredit: vi.fn(),
  removeMovieCredit: vi.fn(),
  addMovieExternalId: vi.fn(),
  removeMovieExternalId: vi.fn(),
  uploadMovieImage: vi.fn(),
  registerMovieExternalImage: (movieId: number, url: string, imageType?: string) =>
    mockRegisterMovieExternalImage(movieId, url, imageType),
  updateMovieImageType: vi.fn(),
  deleteMovieImage: vi.fn(),
}))

const renderPage = () =>
  render(
    <MemoryRouter initialEntries={['/movies/new']}>
      <Routes>
        <Route path="/movies/new" element={<MovieEditPage mode="create" />} />
      </Routes>
    </MemoryRouter>,
  )

describe('MovieEditPage 新規登録モード', () => {
  beforeEach(() => {
    mockCreateMovie.mockReset().mockResolvedValue({ id: 101 })
    mockGetMovieEditDetail.mockReset()
    mockRegisterMovieExternalImage.mockReset().mockResolvedValue({ id: 1, path: '' })
    mockNavigate.mockReset()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('新規登録用の見出しを表示し、映画取得APIを呼ばない', async () => {
    renderPage()

    expect(await screen.findByRole('heading', { name: '映画を登録' })).toBeInTheDocument()
    expect(mockGetMovieEditDetail).not.toHaveBeenCalled()
    // 削除は登録前には行えないため Danger Zone は表示しない
    expect(screen.queryByRole('button', { name: /削除の確認/ })).not.toBeInTheDocument()
  })

  it('入力内容を登録APIへ送信し、登録された映画の詳細ページへ遷移する', async () => {
    const user = userEvent.setup()
    renderPage()

    const titleInput = await screen.findByLabelText('邦題')
    await user.type(titleInput, '新しい映画')
    await user.type(screen.getByLabelText('制作年'), '2024')
    await user.type(screen.getByLabelText('上映時間（分）'), '110')

    await user.click(screen.getByRole('button', { name: /映画を登録/ }))

    await waitFor(() => expect(mockCreateMovie).toHaveBeenCalledTimes(1))
    expect(mockCreateMovie).toHaveBeenCalledWith(
      expect.objectContaining({
        title: '新しい映画',
        releasedDate: '2024-01-01',
        runtime: 110,
        credits: { cast: [], crew: [] },
        externalIds: [],
      }),
    )
    expect(mockNavigate).toHaveBeenCalledWith('/movies/101')
  })

  it('候補から選択したシリーズを登録APIへ seriesIds として送信する', async () => {
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('邦題'), '新しい映画')
    await user.type(screen.getByLabelText('シリーズ'), 'スター')
    await user.click(await screen.findByRole('button', { name: 'スター・ウォーズ' }))

    await user.click(screen.getByRole('button', { name: /映画を登録/ }))

    await waitFor(() => expect(mockCreateMovie).toHaveBeenCalledTimes(1))
    expect(mockCreateMovie).toHaveBeenCalledWith(
      expect.objectContaining({ seriesIds: [7] }),
    )
  })

  it('邦題が未入力の場合は登録APIを呼ばずエラーを表示する', async () => {
    const user = userEvent.setup()
    renderPage()

    await user.click(await screen.findByRole('button', { name: /映画を登録/ }))

    expect(await screen.findByText('邦題は必須です。')).toBeInTheDocument()
    expect(mockCreateMovie).not.toHaveBeenCalled()
  })

  it('外部IDと画像URLは登録時にまとめて送信する', async () => {
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('邦題'), '新しい映画')

    // 外部ID（登録前はローカル保持）
    await user.type(screen.getByLabelText('外部サービスID'), '550')
    await user.click(screen.getByRole('button', { name: /外部IDを追加/ }))
    expect(screen.getByText('550')).toBeInTheDocument()

    // 画像URL（登録前はローカル保持）
    await user.type(
      screen.getByLabelText('画像のURL'),
      'https://example.com/poster.jpg',
    )
    await user.click(screen.getByRole('button', { name: 'URLから画像を追加' }))
    expect(mockRegisterMovieExternalImage).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: /映画を登録/ }))

    await waitFor(() => expect(mockCreateMovie).toHaveBeenCalledTimes(1))
    expect(mockCreateMovie).toHaveBeenCalledWith(
      expect.objectContaining({
        externalIds: [{ provider: 'Tmdb', externalId: '550' }],
      }),
    )
    // 画像は映画の作成後にアップロードする
    expect(mockRegisterMovieExternalImage).toHaveBeenCalledWith(
      101,
      'https://example.com/poster.jpg',
      '',
    )
    expect(mockNavigate).toHaveBeenCalledWith('/movies/101')
  })

  it('画像の登録だけ失敗した場合は作成済み映画をサーバーから再取得して編集モードを継続する', async () => {
    mockRegisterMovieExternalImage.mockRejectedValue(new Error('画像を保存できません'))
    mockGetMovieEditDetail.mockResolvedValue({
      id: 101,
      title: '新しい映画',
      originalTitle: '',
      releasedDate: '',
      runtime: null,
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
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('邦題'), '新しい映画')
    await user.type(
      screen.getByLabelText('画像のURL'),
      'https://example.com/poster.jpg',
    )
    await user.click(screen.getByRole('button', { name: 'URLから画像を追加' }))
    await user.click(screen.getByRole('button', { name: /映画を登録/ }))

    expect(
      await screen.findByText(
        '映画を登録しましたが、一部の画像を登録できませんでした。画像を追加し直してください。',
      ),
    ).toBeInTheDocument()
    // 登録済み映画の編集モードへ切り替わり、サーバー状態へ同期する
    await waitFor(() => expect(mockGetMovieEditDetail).toHaveBeenCalledWith(101))
    expect(await screen.findByRole('heading', { name: '映画を編集' })).toBeInTheDocument()
    expect(mockNavigate).not.toHaveBeenCalled()
  })

  it('登録に失敗した場合はエラーメッセージを表示し遷移しない', async () => {
    mockCreateMovie.mockRejectedValue(new Error('登録できませんでした'))
    const user = userEvent.setup()
    renderPage()

    await user.type(await screen.findByLabelText('邦題'), '新しい映画')
    await user.click(screen.getByRole('button', { name: /映画を登録/ }))

    expect(await screen.findByText('登録できませんでした')).toBeInTheDocument()
    expect(mockNavigate).not.toHaveBeenCalled()
  })
})
