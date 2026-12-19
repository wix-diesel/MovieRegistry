import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import FriendsPage from '../../src/pages/FriendsPage'
import * as api from '../../src/services/friendService'
import { scanFriendCode } from '../../src/components/friends/scanFriendCode'

const features = vi.hoisted(() => ({ enabled: true }))
vi.mock('../../src/config/friends', () => ({ get friendsEnabled() { return features.enabled } }))
vi.mock('../../src/services/friendService')
vi.mock('../../src/components/friends/scanFriendCode', { spy: true })

const mina = { userId: '1', displayName: 'ミナ' }
const kei = { userId: '2', displayName: 'ケイ' }
const code = '0123456789ABCDEF'
const otherCode = 'FEDCBA9876543210'
const shared = (title: string, id = 1) => ({
  items: [{ id, title, owned: false, posterUrl: null }], page: 1, totalCount: 1, pageSize: 20,
})

function openPage() {
  const user = userEvent.setup()
  render(<MemoryRouter><FriendsPage /></MemoryRouter>)
  return user
}

describe('フレンド設定', () => {
  beforeEach(() => {
    features.enabled = true
    vi.resetAllMocks()
    vi.mocked(api.getFriendCode).mockResolvedValue({ code })
    vi.mocked(api.listFriends).mockResolvedValue([mina])
    vi.mocked(api.getSharing).mockResolvedValue({ enabled: false })
  })

  it('無効時は画面を表示せず、データも取得しない', () => {
    features.enabled = false
    openPage()
    expect(screen.queryByText('フレンド一覧')).toBeNull()
    expect(api.getFriendCode).not.toHaveBeenCalled()
    expect(api.listFriends).not.toHaveBeenCalled()
    expect(api.getSharing).not.toHaveBeenCalled()
  })

  it('片側の登録では成立済みの表示をしない', async () => {
    vi.mocked(api.listFriends).mockResolvedValue([])
    vi.mocked(api.addFriend).mockResolvedValue({ mutual: false })
    const user = openPage()
    const input = screen.getByLabelText('相手のフレンドコード')
    await user.click(screen.getByText('コードを登録'))
    expect(api.addFriend).not.toHaveBeenCalled()
    expect(screen.getByRole('alert')).toHaveTextContent('16桁')
    await user.type(input, otherCode.toLowerCase())
    await user.click(screen.getByText('コードを登録'))
    expect(api.addFriend).toHaveBeenCalledWith(otherCode)
    expect(await screen.findByText(/相手も登録すると/)).toBeInTheDocument()
    expect(await screen.findByText(/ここに表示されます/)).toBeInTheDocument()
    expect(screen.queryByText('解除')).toBeNull()
  })

  it('QR画像の読み取り後に本人の操作で登録し、成立した相手を一覧に表示する', async () => {
    vi.mocked(scanFriendCode).mockResolvedValueOnce(otherCode)
    vi.mocked(api.addFriend).mockResolvedValue({ mutual: true })
    vi.mocked(api.listFriends).mockResolvedValueOnce([])
    const user = openPage()
    await user.upload(screen.getByLabelText('QRコードの画像から読み取る'), new File(['qr'], 'code.png', { type: 'image/png' }))
    expect(screen.getByLabelText('相手のフレンドコード')).toHaveValue(otherCode)
    expect(api.addFriend).not.toHaveBeenCalled()
    await user.click(screen.getByText('コードを登録'))
    expect(await screen.findByText(mina.displayName)).toBeInTheDocument()
  })

  it('自分のコードをコピーし、確認後に再発行する', async () => {
    vi.mocked(api.regenerateFriendCode).mockResolvedValue({ code: otherCode })
    const user = openPage()
    expect(await screen.findByText(code)).toBeInTheDocument()
    expect(screen.getByRole('img', { name: '自分のフレンド登録用QRコード' })).toBeInTheDocument()
    await user.click(screen.getByText('コピー'))
    expect(await navigator.clipboard.readText()).toBe(code)
    await user.click(screen.getByText('再発行'))
    expect(api.regenerateFriendCode).not.toHaveBeenCalled()
    await user.click(screen.getByText('再発行する'))
    expect(await screen.findByText(otherCode)).toBeInTheDocument()
    expect(screen.queryByText(code)).toBeNull()
  })

  it('共有範囲を確認して同意した場合のみ共有し、停止できる', async () => {
    vi.mocked(api.setSharing).mockImplementation(async enabled => ({ enabled }))
    const user = openPage()
    expect(await screen.findByText('非公開')).toBeInTheDocument()
    expect(screen.getByText('所有映画を確認')).toHaveAttribute('href', '/owned')
    await user.click(screen.getByText('共有を開始'))
    await user.click(screen.getByText('キャンセル'))
    expect(api.setSharing).not.toHaveBeenCalled()
    await user.click(screen.getByText('共有を開始'))
    await user.click(screen.getByText('同意して共有する'))
    expect(await screen.findByText('共有中')).toBeInTheDocument()
    await user.click(screen.getByText('共有を停止'))
    expect(await screen.findByText('非公開')).toBeInTheDocument()
    expect(vi.mocked(api.setSharing).mock.calls).toEqual([[true], [false]])
  })

  it('設定変更に失敗した場合は共有中にしない', async () => {
    vi.mocked(api.setSharing).mockRejectedValue(new Error())
    const user = openPage()
    await user.click(await screen.findByText('共有を開始'))
    await user.click(screen.getByText('同意して共有する'))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    expect(screen.queryByText('共有中')).toBeNull()
  })

  it('解除の取消・失敗時はフレンド関係を維持し、成功後に共有映画も消去する', async () => {
    vi.mocked(api.getSharedMovies).mockResolvedValue(shared('ムーン'))
    vi.mocked(api.removeFriend).mockRejectedValueOnce(new Error()).mockResolvedValueOnce(undefined)
    const user = openPage()
    await user.click(await screen.findByText('共有映画'))
    expect(await screen.findByText('ムーン')).toBeInTheDocument()
    await user.click(screen.getByText('解除'))
    await user.click(screen.getByText('キャンセル'))
    expect(api.removeFriend).not.toHaveBeenCalled()
    await user.click(screen.getByText('解除'))
    await user.click(screen.getByText('解除する'))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    expect(screen.getByText(mina.displayName)).toBeInTheDocument()
    await user.click(screen.getByText('解除する'))
    expect(api.removeFriend).toHaveBeenCalledWith(mina.userId)
    expect(screen.queryByText(mina.displayName)).toBeNull()
    expect(screen.queryByText('ムーン')).toBeNull()
  })

  it('ページ遷移後に未所有で絞り込むと先頭から再取得する', async () => {
    vi.mocked(api.getSharedMovies)
      .mockResolvedValueOnce({ ...shared('作品A'), totalCount: 21 })
      .mockResolvedValueOnce({ ...shared('作品B'), page: 2, totalCount: 21 })
      .mockResolvedValueOnce({ items: [], totalCount: 0, page: 1, pageSize: 20 })
      .mockResolvedValueOnce(shared('作品C'))
    const user = openPage()
    await user.click(await screen.findByText('共有映画'))
    expect(await screen.findByRole('link', { name: 'movie 作品A' })).toHaveAttribute('href', '/movies/1')
    await user.click(screen.getByText('次へ'))
    expect(await screen.findByText('作品B')).toBeInTheDocument()
    await user.click(screen.getByText('自分が未所有'))
    expect(await screen.findByText('条件に合う共有映画はありません。')).toBeInTheDocument()
    await user.click(screen.getByText('自分が未所有'))
    expect(await screen.findByText('作品C')).toBeInTheDocument()
    expect(vi.mocked(api.getSharedMovies).mock.calls.map(args => args.slice(0, 3)))
      .toEqual([['1', 1, false], ['1', 2, false], ['1', 1, true], ['1', 1, false]])
  })

  it('対象を変更したら前の映画を消去し、アクセスできないときに古い情報を表示しない', async () => {
    vi.mocked(api.listFriends).mockResolvedValue([mina, kei])
    vi.mocked(api.getSharedMovies).mockResolvedValueOnce(shared('作品A')).mockRejectedValueOnce(new Error())
    const user = openPage()
    const buttons = await screen.findAllByText('共有映画')
    await user.click(buttons[0])
    expect(await screen.findByText('作品A')).toBeInTheDocument()
    await user.click(buttons[1])
    expect(screen.queryByText('作品A')).toBeNull()
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('共有映画を取得できませんでした。'))
    expect(api.getSharedMovies).toHaveBeenLastCalledWith('2', 1, false, expect.any(AbortSignal))
  })
})
