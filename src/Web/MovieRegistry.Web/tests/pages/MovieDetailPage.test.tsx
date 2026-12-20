import React from 'react'
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { MovieDetail } from '../../src/models/movie'
import { MovieDetailPage } from '../../src/pages/MovieDetailPage'

const mockGetMovieDetail = vi.fn()
const mockGetMovieCoreDetail = vi.fn()
const mockGetMovieExternalReviewScores = vi.fn()
const mockGetMovieWatchProviders = vi.fn()
const mockGetMovieOwnership = vi.fn()
const mockGetMovieMemo = vi.fn()
const mockSaveMovieMemo = vi.fn()
const mockDeleteMovieMemo = vi.fn()
const mockUpsertOwnership = vi.fn()
const mockDeleteOwnership = vi.fn()
const mockGetMyMovieReview = vi.fn()
const mockUpsertMyMovieReview = vi.fn()
const mockDeleteMyMovieReview = vi.fn()
const mockGetMovieWishlist = vi.fn()

vi.mock('../../src/services/movieService', () => ({
  getMovieDetail: (id: number) => mockGetMovieDetail(id),
  getMovieCoreDetail: (id: number) => mockGetMovieCoreDetail(id),
  getMovieExternalReviewScores: (id: number) => mockGetMovieExternalReviewScores(id),
  getMovieWatchProviders: (id: number) => mockGetMovieWatchProviders(id),
  getMovieOwnership: (id: number) => mockGetMovieOwnership(id),
  getMyMovieReview: (id: number) => mockGetMyMovieReview(id),
  upsertMyMovieReview: (id: number, rating: number) => mockUpsertMyMovieReview(id, rating),
  deleteMyMovieReview: (id: number) => mockDeleteMyMovieReview(id),
  getMovieMemo: (id: number) => mockGetMovieMemo(id),
  saveMovieMemo: (id: number, memo: string) => mockSaveMovieMemo(id, memo),
  deleteMovieMemo: (id: number) => mockDeleteMovieMemo(id),
  upsertMovieOwnership: (id: number) => mockUpsertOwnership(id),
  deleteMovieOwnership: (id: number) => mockDeleteOwnership(id),
  getMovieWishlist: (id: number) => mockGetMovieWishlist(id),
  upsertMovieWishlist: vi.fn(),
  deleteMovieWishlist: vi.fn(),
}))

vi.mock('../../src/services/movieBroadcastService', () => ({
  getMovieBroadcasts: async () => ({ items: [], from: '2026-11-01T00:00:00Z', until: '2026-12-01T00:00:00Z' }),
}))

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({
    logout: vi.fn(),
    accountName: 'account-name',
    isAuthenticated: true,
    roles: ['Writer'],
  }),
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

const buildDetail = (overrides: Partial<MovieDetail> = {}): MovieDetail => ({
  id: 7,
  title: 'テスト映画',
  originalTitle: 'Test Movie',
  releasedDate: '2026-01-01',
  overview: 'あらすじ',
  mainImageUrl: null,
  runtime: 120,
  productionCountries: [],
  languages: [],
  productionYear: '2026',
  directorNames: [],
  castMembers: [],
  staffMembers: [],
  images: [],
  series: [],
  externalLinkUrl: null,
  externalLinks: [],
  tags: [],
  tmdbReviewScore: null,
  tmdbVoteCount: null,
  imdbReviewScore: null,
  imdbVoteCount: null,
  watchProviders: [],
  watchPageUrl: null,
  ...overrides,
})

const renderPage = () =>
  render(
    <MemoryRouter initialEntries={['/movies/7']}>
      <Routes>
        <Route path="/movies/:id" element={<MovieDetailPage />} />
      </Routes>
    </MemoryRouter>,
  )

beforeEach(() => {
  vi.clearAllMocks()
  mockGetMovieCoreDetail.mockResolvedValue(buildDetail())
  mockGetMovieExternalReviewScores.mockResolvedValue({
    tmdbReviewScore: null,
    tmdbVoteCount: null,
    imdbReviewScore: null,
    imdbVoteCount: null,
  })
  mockGetMovieWatchProviders.mockResolvedValue({ watchProviders: [], watchPageUrl: null })
  mockGetMovieOwnership.mockResolvedValue(null)
  mockGetMovieMemo.mockResolvedValue(null)
  mockGetMyMovieReview.mockResolvedValue(null)
  mockGetMovieWishlist.mockResolvedValue(null)
  mockUpsertMyMovieReview.mockResolvedValue({ movieId: 7, rating: 8 })
})

describe('MovieDetailPage の外部レビュースコア表示', () => {
  it('スコアがある場合は出典ラベルと投票数付きで表示する', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: 8.4,
      tmdbVoteCount: 11234,
      imdbReviewScore: null,
      imdbVoteCount: null,
    })

    renderPage()

    expect(await screen.findByText('TMDB')).toBeInTheDocument()
    expect(screen.getByText('8.4')).toBeInTheDocument()
    expect(screen.getByText('11,234 votes')).toBeInTheDocument()
  })

  it('整数スコアは小数第1位まで表示する', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: 8,
      tmdbVoteCount: 100,
      imdbReviewScore: null,
      imdbVoteCount: null,
    })

    renderPage()

    expect(await screen.findByText('8.0')).toBeInTheDocument()
  })

  it('スコアが null の場合は表示要素を出さず他の情報は表示する', async () => {
    renderPage()

    expect(await screen.findByText('マイ評価')).toBeInTheDocument()
    expect(screen.getAllByText('テスト映画').length).toBeGreaterThan(0)
    expect(screen.queryByText('TMDB')).not.toBeInTheDocument()
    expect(screen.queryByText('IMDb')).not.toBeInTheDocument()
    expect(screen.queryByText('世間の評価')).not.toBeInTheDocument()
  })

  it('IMDb スコアがある場合は出典ラベルと投票数付きで表示する', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: null,
      tmdbVoteCount: null,
      imdbReviewScore: 9.3,
      imdbVoteCount: 2845123,
    })

    renderPage()

    expect(await screen.findByText('IMDb')).toBeInTheDocument()
    expect(screen.getByText('9.3')).toBeInTheDocument()
    expect(screen.getByText('2,845,123 votes')).toBeInTheDocument()
  })

  it('TMDB と IMDb の両方がある場合は併記する', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: 8.4,
      tmdbVoteCount: 11234,
      imdbReviewScore: 9.3,
      imdbVoteCount: 2845123,
    })

    renderPage()

    expect(await screen.findByText('世間の評価')).toBeInTheDocument()
    expect(screen.getByText('TMDB')).toBeInTheDocument()
    expect(screen.getByText('8.4')).toBeInTheDocument()
    expect(screen.getByText('11,234 votes')).toBeInTheDocument()
    expect(screen.getByText('IMDb')).toBeInTheDocument()
    expect(screen.getByText('9.3')).toBeInTheDocument()
    expect(screen.getByText('2,845,123 votes')).toBeInTheDocument()
  })

  it('IMDb のみ取得済みの場合は TMDB を表示しない', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: null,
      tmdbVoteCount: null,
      imdbReviewScore: 9.3,
      imdbVoteCount: 2845123,
    })

    renderPage()

    expect(await screen.findByText('IMDb')).toBeInTheDocument()
    expect(screen.queryByText('TMDB')).not.toBeInTheDocument()
  })

  it('マイ評価ボタンは従来どおり動作する', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: 8.4,
      tmdbVoteCount: 11234,
      imdbReviewScore: null,
      imdbVoteCount: null,
    })

    renderPage()

    const ratingButton = await screen.findByRole('button', { name: 'スコア 8' })
    await userEvent.click(ratingButton)

    await waitFor(() => {
      expect(mockUpsertMyMovieReview).toHaveBeenCalledWith(7, 8)
    })
  })
})

describe('MovieDetailPage の配信情報表示', () => {
  const watchProviders = [
    {
      offerType: 'flatrate',
      label: '定額見放題',
      providers: [{ providerId: 8, name: 'Netflix', logoUrl: 'https://image.tmdb.org/t/p/original/logo.jpg' }],
    },
  ]

  it('配信情報があっても既存の表示に影響しない', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: 8.4,
      tmdbVoteCount: 11234,
      imdbReviewScore: null,
      imdbVoteCount: null,
    })
    mockGetMovieWatchProviders.mockResolvedValue({
      watchProviders,
      watchPageUrl: 'https://www.themoviedb.org/movie/550/watch?locale=JP',
    })

    renderPage()

    expect(await screen.findByRole('heading', { name: '配信サービス' })).toBeInTheDocument()
    expect(screen.getByText('Netflix')).toBeInTheDocument()
    // レビュースコア・マイ評価・あらすじは従来どおり表示される
    expect(screen.getByText('TMDB')).toBeInTheDocument()
    expect(screen.getByText('11,234 votes')).toBeInTheDocument()
    expect(screen.getByText('マイ評価')).toBeInTheDocument()
    expect(screen.getAllByText('あらすじ').length).toBeGreaterThan(0)
  })

  it('配信情報が未取得ならブロックを表示せず他の情報は表示する', async () => {
    mockGetMovieExternalReviewScores.mockResolvedValue({
      tmdbReviewScore: 8.4,
      tmdbVoteCount: 11234,
      imdbReviewScore: null,
      imdbVoteCount: null,
    })

    renderPage()

    expect(await screen.findByText('マイ評価')).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: '配信サービス' })).not.toBeInTheDocument()
    expect(screen.queryByText('情報提供: TMDB / JustWatch')).not.toBeInTheDocument()
    expect(screen.getAllByText('あらすじ').length).toBeGreaterThan(0)
    expect(screen.getByText('11,234 votes')).toBeInTheDocument()
  })
})

describe('MovieDetailPage の外部リンク表示', () => {
  const allMovieLink = { providerKey: 'allmovie', providerLabel: 'オールムービー', url: 'https://www.allmovie.com/movie/-v6299' }

  it('評価・メモの直下に提供元ごとのリンクを表示し AllMovie を除外する', async () => {
    const wikipediaUrl = 'https://ja.wikipedia.org/wiki/ブルーベルベット'
    mockGetMovieCoreDetail.mockResolvedValue(buildDetail({ externalLinks: [
      { providerKey: 'wikipedia', providerLabel: 'Wikipedia', url: wikipediaUrl },
      { providerKey: 'tmdb', providerLabel: 'TMDB', url: 'https://www.themoviedb.org/movie/793' },
      { providerKey: 'wikipedia', providerLabel: 'Wikipedia', url: 'https://en.wikipedia.org/wiki/Blue_Velvet_(film)' },
      allMovieLink,
    ] }))

    renderPage()

    const panel = await screen.findByRole('region', { name: '外部リンク' })
    expect(screen.getByRole('complementary', { name: '評価・メモ' }).nextElementSibling).toBe(panel)
    expect(within(panel).getAllByRole('listitem')).toHaveLength(2)
    const wikipedia = within(panel).getByRole('link', { name: 'Wikipedia' })
    expect(wikipedia).toHaveAttribute('href', wikipediaUrl)
    expect(wikipedia).toHaveAttribute('target', '_blank')
    expect(wikipedia.querySelector('img')).toBeInTheDocument()
    expect(wikipedia).toHaveTextContent('™')
    expect(screen.queryByText('オールムービー')).not.toBeInTheDocument()
    const footer = within(screen.getByRole('contentinfo'))
    expect(footer.queryByRole('region', { name: /クレジット/ })).not.toBeInTheDocument()
    expect(footer.queryByRole('link', { name: /ライセンス/ })).not.toBeInTheDocument()
  })

  it('AllMovie だけの場合は外部リンク欄を表示しない', async () => {
    mockGetMovieCoreDetail.mockResolvedValue(buildDetail({ externalLinks: [allMovieLink] }))

    renderPage()

    expect(await screen.findByRole('complementary', { name: '評価・メモ' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: '外部リンク' })).not.toBeInTheDocument()
  })
})


describe('個人メモと所有状態', () => {
  it('未所有のままメモを保存し、再表示後も所有登録と解除で編集中の本文を変更しない', async () => {
    const user = userEvent.setup()
    mockSaveMovieMemo.mockResolvedValue({ memo: '映画館で観た' })
    const first = renderPage()
    await user.type(await screen.findByPlaceholderText('作品についてのメモを書く'), '映画館で観た')
    await user.click(screen.getByRole('button', { name: '保存する' }))
    expect(mockSaveMovieMemo).toHaveBeenCalledWith(7, '映画館で観た')
    expect(mockUpsertOwnership).not.toHaveBeenCalled()
    expect(screen.getByRole('button', { name: /未所有/ })).toHaveAttribute('aria-pressed', 'false')
    first.unmount()

    mockGetMovieMemo.mockResolvedValue({ memo: '映画館で観た' })
    renderPage()
    const input = await screen.findByDisplayValue('映画館で観た')
    await user.type(input, '！')
    await user.click(screen.getByRole('button', { name: /未所有/ }))
    await user.click(await screen.findByRole('button', { name: /所有済み/ }))
    expect(mockUpsertOwnership).toHaveBeenCalledWith(7)
    expect(mockDeleteOwnership).toHaveBeenCalledWith(7)
    expect(input).toHaveValue('映画館で観た！')
    await user.clear(input)
    await user.click(screen.getByRole('button', { name: '削除する' }))
    expect(mockDeleteMovieMemo).toHaveBeenCalledWith(7)
    expect(screen.getByRole('button', { name: /未所有/ })).toBeInTheDocument()
  })

  it('メモの更新失敗時は入力を残し、所有済みを維持する', async () => {
    const user = userEvent.setup()
    mockGetMovieOwnership.mockResolvedValue({ movieId: 7 })
    mockSaveMovieMemo.mockRejectedValueOnce(new Error('保存エラー'))
    renderPage()
    const input = await screen.findByPlaceholderText('作品についてのメモを書く')
    await user.type(input, '記録')
    await user.click(screen.getByRole('button', { name: '保存する' }))
    expect(await screen.findByText('保存エラー')).toBeInTheDocument()
    expect(input).toHaveValue('記録')
    expect(screen.getByRole('button', { name: /所有済み/ })).toHaveAttribute('aria-pressed', 'true')
  })
})
