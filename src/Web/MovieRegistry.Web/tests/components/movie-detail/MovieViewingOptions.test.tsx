import React from 'react'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { MovieViewingOptions } from '../../../src/components/movie-detail/MovieViewingOptions'
import type { MovieBroadcast } from '../../../src/models/movieBroadcast'
import * as service from '../../../src/services/movieBroadcastService'

vi.mock('../../../src/services/movieBroadcastService', () => ({
  getMovieBroadcasts: vi.fn(), createMovieBroadcast: vi.fn(), updateMovieBroadcast: vi.fn(), deleteMovieBroadcast: vi.fn(),
}))


const base = Date.now()
const iso = (days: number, hours = 0) => new Date(base + (days * 24 + hours) * 3_600_000).toISOString()
const item: MovieBroadcast = {
  id: 1, movieId: 7, band: 'BS', channelName: 'BS映画', channelNumber: '193ch',
  startsAt: iso(1), endsAt: iso(1, 2), audio: 'Subtitled', isFree: false,
  quality: 'HD', programUrl: 'https://example.com/program', updatedAt: iso(0),
}
const items: MovieBroadcast[] = [item, { ...item, id: 2, band: 'CS', channelName: 'CS映画', startsAt: iso(2), endsAt: iso(2, 2) }, { ...item, id: 3, channelName: '吹替映画', audio: 'Dubbed', startsAt: iso(3), endsAt: iso(3, 2) }]
const response = { items, from: iso(0), until: iso(30) }

beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(service.getMovieBroadcasts).mockResolvedValue(response)
  vi.mocked(service.createMovieBroadcast).mockResolvedValue({ ...item, id: 4 })
  vi.mocked(service.updateMovieBroadcast).mockResolvedValue(item)
  vi.mocked(service.deleteMovieBroadcast).mockResolvedValue(null)
})

const show = (canEdit = false) => render(<MovieViewingOptions movieId={7} groups={[]} watchPageUrl={null} canEdit={canEdit} />)

describe('映画の視聴方法', () => {
  it('BS/CSと音声で絞り込み、0件から条件をリセットできる', async () => {
    const user = userEvent.setup()
    show()
    expect(await screen.findAllByRole('article')).toHaveLength(3)
    expect(screen.queryByLabelText('次回の放送')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /^CS\s*1$/ }))
    expect(screen.getAllByRole('article')).toHaveLength(1)
    expect(screen.getAllByRole('article')[0]).toHaveTextContent('CS映画')
    await user.selectOptions(screen.getByLabelText('音声の種類'), 'Dubbed')
    expect(screen.getByText('条件に一致する放送予定はありません。')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: '条件をリセット' }))
    expect(screen.getAllByRole('article')).toHaveLength(3)
  })

  it('データ未登録と取得エラーを区別して再取得でき、配信は独立して表示する', async () => {
    const user = userEvent.setup()
    vi.mocked(service.getMovieBroadcasts).mockRejectedValueOnce(new Error('offline'))
    render(<MovieViewingOptions movieId={7} groups={[{ offerType: 'flatrate', label: '定額見放題', providers: [{ providerId: 1, name: '配信サービスA', logoUrl: null }] }]} watchPageUrl={null} canEdit={false} />)
    expect(await screen.findByRole('alert')).toHaveTextContent('放送予定の取得に失敗しました。')
    expect(screen.getByText('配信サービスA')).toBeInTheDocument()
    expect(screen.queryByText('今後30日間の放送予定は登録されていません。')).not.toBeInTheDocument()
    vi.mocked(service.getMovieBroadcasts).mockResolvedValueOnce({ ...response, items: [] })
    await user.click(screen.getByRole('button', { name: '再読み込み' }))
    expect(await screen.findByText('今後30日間の放送予定は登録されていません。')).toBeInTheDocument()
    expect(screen.queryByLabelText('次回の放送')).not.toBeInTheDocument()
  })

  it.each([false, true])('行操作を表示せず安全な番組ページをチャンネル名から開く（編集権限:%s）', async (canEdit) => {
    show(canEdit)
    const rows = await screen.findAllByRole('article')
    for (const row of rows) {
      expect(within(row).queryByRole('button')).not.toBeInTheDocument()
      expect(row).not.toHaveTextContent('次回')
    }
    expect(screen.queryByRole('button', { name: '予定に追加' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /放送予定を編集|放送予定を削除/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '放送予定を登録' }) !== null).toBe(canEdit)
    const link = screen.getByRole('link', { name: 'BS映画の番組ページ' })
    expect(link).toHaveAttribute('href', item.programUrl)
    expect(link).toHaveAttribute('rel', 'noopener noreferrer')
    expect(within(rows[0]).getByText('193ch')).toBeInTheDocument()
    expect(within(rows[0]).getByText('字幕')).toBeInTheDocument()
  })

  it('Writerは日本時間で登録でき、不正な終了日時ではAPIを呼ばない', async () => {
    const user = userEvent.setup()
    show(true)
    await screen.findAllByRole('article')
    await user.click(screen.getByRole('button', { name: '放送予定を登録' }))
    const dialog = within(screen.getByRole('dialog'))
    await user.type(dialog.getByLabelText('チャンネル名'), '新しいチャンネル')
    fireEvent.change(dialog.getByLabelText('開始日時（日本時間）'), { target: { value: '2050-11-03T22:00' } })
    fireEvent.change(dialog.getByLabelText('終了日時（日本時間）'), { target: { value: '2050-11-03T21:00' } })
    await user.click(dialog.getByRole('button', { name: '保存する' }))
    expect(await dialog.findByRole('alert')).toHaveTextContent('終了日時は開始日時より後にしてください。')
    expect(service.createMovieBroadcast).not.toHaveBeenCalled()
    fireEvent.change(dialog.getByLabelText('終了日時（日本時間）'), { target: { value: '2050-11-04T00:30' } })
    await user.click(dialog.getByRole('button', { name: '保存する' }))
    await waitFor(() => expect(service.createMovieBroadcast).toHaveBeenCalledWith(7, expect.objectContaining({
      channelName: '新しいチャンネル', startsAt: '2050-11-03T13:00:00.000Z', endsAt: '2050-11-03T15:30:00.000Z',
    })))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(service.getMovieBroadcasts).toHaveBeenCalledTimes(2)
  })

  it('登録失敗時は入力を保持し、キャンセルで閉じる', async () => {
    const user = userEvent.setup()
    vi.mocked(service.createMovieBroadcast).mockRejectedValueOnce(new Error('登録できませんでした。'))
    show(true)
    await screen.findAllByRole('article')
    await user.click(screen.getByRole('button', { name: '放送予定を登録' }))
    const dialog = within(screen.getByRole('dialog'))
    await user.type(dialog.getByLabelText('チャンネル名'), '入力を保持するチャンネル')
    fireEvent.change(dialog.getByLabelText('開始日時（日本時間）'), { target: { value: '2050-11-03T22:00' } })
    fireEvent.change(dialog.getByLabelText('終了日時（日本時間）'), { target: { value: '2050-11-04T00:30' } })
    await user.click(dialog.getByRole('button', { name: '保存する' }))
    expect(await dialog.findByRole('alert')).toHaveTextContent('登録できませんでした。')
    expect(dialog.getByLabelText('チャンネル名')).toHaveValue('入力を保持するチャンネル')
    expect(service.getMovieBroadcasts).toHaveBeenCalledTimes(1)
    await user.click(dialog.getByRole('button', { name: 'キャンセル' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })
})
