import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { FriendOwners, MovieSharingPanel } from '../../../src/components/movie-detail/MovieSharingPanel'
import { getFriendOwners, getMovieSharing, setMovieExcluded } from '../../../src/services/movieSharingService'

vi.mock('../../../src/services/movieSharingService', () => ({
  getFriendOwners: vi.fn(),
  getMovieSharing: vi.fn(),
  setMovieExcluded: vi.fn(),
}))

beforeEach(() => vi.resetAllMocks())

describe('所有しているフレンド', () => {
  it('該当する名前を表示し、解除後の再取得が空なら見出しごと消す', async () => {
    vi.mocked(getFriendOwners).mockResolvedValueOnce([{ displayName: '花子' }, { displayName: '太郎' }])
      .mockResolvedValueOnce([])
    const view = render(<FriendOwners movieId={3} />)
    expect(await screen.findByText('所有しているフレンド')).toBeInTheDocument()
    expect(screen.getByText('花子')).toBeInTheDocument()
    expect(screen.getByText('太郎')).toBeInTheDocument()
    await act(async () => { window.dispatchEvent(new Event('friends-changed')) })
    expect(view.container).toBeEmptyDOMElement()
  })

  it('取得失敗時にも空欄や案内を表示しない', async () => {
    vi.mocked(getFriendOwners).mockRejectedValueOnce(new Error())
    const view = render(<FriendOwners movieId={3} />)
    await act(async () => {})
    expect(view.container).toBeEmptyDOMElement()
  })

  it('画面遷移後に前の映画の結果が届いても混在しない', async () => {
    const stale = Promise.withResolvers<{ displayName: string }[]>()
    vi.mocked(getFriendOwners).mockReturnValueOnce(stale.promise).mockResolvedValueOnce([{ displayName: '太郎' }])
    const view = render(<FriendOwners key="1" movieId={1} />)
    view.rerender(<FriendOwners key="2" movieId={2} />)
    expect(await screen.findByText('太郎')).toBeInTheDocument()
    await act(async () => { stale.resolve([{ displayName: '花子' }]) })
    expect(screen.queryByText('花子')).not.toBeInTheDocument()
  })
})

describe('映画ごとの除外', () => {
  it('共有がオフでも除外でき、保存に失敗した場合は元の選択を保持する', async () => {
    const user = userEvent.setup()
    vi.mocked(getMovieSharing).mockResolvedValue({ enabled: false, excluded: false })
    vi.mocked(setMovieExcluded).mockResolvedValueOnce({ enabled: false, excluded: true })
      .mockRejectedValueOnce(new Error())
    render(<MovieSharingPanel movieId={7} owned={false} />)
    const box = await screen.findByRole('checkbox')
    await user.click(box)
    expect(setMovieExcluded).toHaveBeenCalledWith(7, true)
    expect(screen.getByText('フレンド共有はオフです。')).toBeInTheDocument()
    await user.click(box)
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    expect(box).toBeChecked()
  })

  it('共有がオンで除外されていない場合、所有状態に応じて表示が変わる', async () => {
    vi.mocked(getMovieSharing).mockResolvedValue({ enabled: true, excluded: false })
    const view = render(<MovieSharingPanel movieId={7} owned={false} />)
    expect(await screen.findByText(/所有登録すると/)).toBeInTheDocument()
    view.rerender(<MovieSharingPanel movieId={7} owned />)
    await waitFor(() => expect(screen.getByText(/公開中/)).toBeInTheDocument())
  })
})
