import React from 'react'
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { MovieBroadcastManagementPage } from '../../src/pages/MovieBroadcastManagementPage'
import * as tasks from '../../src/services/importTaskService'
import * as broadcasts from '../../src/services/movieBroadcastService'
import { getMovieCoreDetail } from '../../src/services/movieService'
import { BROADCAST_IMPORT_EXAMPLE } from '../../src/utils/broadcastImportExamples'
import type { MovieBroadcast } from '../../src/models/movieBroadcast'

vi.mock('../../src/auth/AuthProvider', () => ({ useAuth: () => ({ logout: vi.fn(), accountName: 'Writer', roles: ['Writer'] }) }))
vi.mock('../../src/services/movieService', () => ({ getMovieCoreDetail: vi.fn() }))
vi.mock('../../src/services/movieBroadcastService', () => ({ getManagedMovieBroadcasts: vi.fn(), createMovieBroadcast: vi.fn(), updateMovieBroadcast: vi.fn(), deleteMovieBroadcast: vi.fn() }))

vi.mock('../../src/services/importTaskService', () => ({ fetchTasks: vi.fn(), previewBroadcastImport: vi.fn(), createBroadcastImport: vi.fn() }))

const row: MovieBroadcast = {
  id: 5, movieId: 123, band: 'BS', channelName: '映画チャンネル', channelNumber: null,
  startsAt: '2026-12-01T12:00:00Z', endsAt: '2026-12-01T14:00:00Z', audio: 'Unknown',
  isFree: null, quality: null, programUrl: null, updatedAt: '2026-11-01T00:00:00Z',
}
const show = () => render(<MemoryRouter><MovieBroadcastManagementPage /></MemoryRouter>)
const load = async () => {
  fireEvent.change(screen.getByLabelText('MovieRegistryの映画ID'), { target: { value: '123' } })
  fireEvent.click(screen.getByRole('button', { name: '映画を確認' }))
  await screen.findByRole('link', { name: '対象の映画' })
}

beforeEach(() => {
  vi.resetAllMocks()
  vi.mocked(getMovieCoreDetail).mockResolvedValue({ id: 123, title: '対象の映画' } as Awaited<ReturnType<typeof getMovieCoreDetail>>)
  vi.mocked(broadcasts.getManagedMovieBroadcasts).mockResolvedValue([row])
  vi.mocked(broadcasts.createMovieBroadcast).mockResolvedValue({ ...row, id: 6, channelName: '新規局' })
  vi.mocked(broadcasts.updateMovieBroadcast).mockResolvedValue({ ...row, channelName: '更新局' })
  vi.mocked(broadcasts.deleteMovieBroadcast).mockResolvedValue(null)
  vi.mocked(tasks.fetchTasks).mockResolvedValue([])
  vi.mocked(tasks.previewBroadcastImport).mockImplementation(async () => ({
    rows: [{ ...row, movieId: undefined, tmdbId: 550 }, { ...row, movieId: 7 }].map((input, index) => ({
      lineNumber: index + 1, title: null, input, reason: null, status: 'Success', movieSource: null,
    })),
    movies: [],
  }))
  vi.mocked(tasks.createBroadcastImport).mockResolvedValue({ taskId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee' })
})

describe('BS・CS放送管理', () => {
  it('映画IDを確認して手動登録し、日本時間をUTCに変換する', async () => {
    const user = userEvent.setup()
    show()
    await load()
    expect(broadcasts.getManagedMovieBroadcasts).toHaveBeenCalledWith(123)
    await user.click(screen.getByRole('button', { name: '放送予定を追加' }))
    const dialog = within(screen.getByRole('dialog'))
    fireEvent.change(dialog.getByLabelText('チャンネル名'), { target: { value: '新規局' } })
    fireEvent.change(dialog.getByLabelText('開始日時（日本時間）'), { target: { value: '2026-12-02T21:00' } })
    fireEvent.change(dialog.getByLabelText('終了日時（日本時間）'), { target: { value: '2026-12-02T23:00' } })
    await user.click(dialog.getByRole('button', { name: '保存する' }))
    await waitFor(() => expect(broadcasts.createMovieBroadcast).toHaveBeenCalledWith(123, expect.objectContaining({ channelName: '新規局', startsAt: '2026-12-02T12:00:00.000Z' })))
    expect(await screen.findByText('新規局')).toBeInTheDocument()
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('取得失敗や不正な映画IDでは登録フォームを開けない', async () => {
    show()
    fireEvent.change(screen.getByLabelText('MovieRegistryの映画ID'), { target: { value: '1.5' } })
    fireEvent.click(screen.getByRole('button', { name: '映画を確認' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('正の整数')
    expect(getMovieCoreDetail).not.toHaveBeenCalled()
    vi.mocked(getMovieCoreDetail).mockRejectedValueOnce(new Error('映画が見つかりません。'))
    fireEvent.change(screen.getByLabelText('MovieRegistryの映画ID'), { target: { value: '999' } })
    fireEvent.click(screen.getByRole('button', { name: '映画を確認' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('映画が見つかりません')
    expect(screen.queryByRole('button', { name: '放送予定を追加' })).not.toBeInTheDocument()
  })

  it('既存予定を編集し、削除確認の後に削除できる', async () => {
    const user = userEvent.setup()
    show()
    await load()
    await user.click(screen.getByRole('button', { name: '編集' }))
    const dialog = within(screen.getByRole('dialog'))
    expect(dialog.getByLabelText('開始日時（日本時間）')).toHaveValue('2026-12-01T21:00')
    fireEvent.change(dialog.getByLabelText('チャンネル名'), { target: { value: '更新局' } })
    await user.click(dialog.getByRole('button', { name: '保存する' }))
    expect(await screen.findByText('更新局')).toBeInTheDocument()
    expect(broadcasts.updateMovieBroadcast).toHaveBeenCalledWith(123, 5, expect.objectContaining({ channelName: '更新局' }))
    await user.click(screen.getByRole('button', { name: '削除' }))
    expect(broadcasts.deleteMovieBroadcast).not.toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: '削除する' }))
    expect(await screen.findByText('放送予定はまだ登録されていません。')).toBeInTheDocument()
    expect(broadcasts.deleteMovieBroadcast).toHaveBeenCalledWith(123, 5)
  })

  it('既定で未登録映画をスキップする方針を送り、受付後に履歴を開く', async () => {
    const user = userEvent.setup()
    const schedule = { band: 'CS', channelName: '映画局', startsAt: '2026-12-01T21:00:00+09:00', endsAt: '2026-12-01T23:00:00+09:00' }
    const json = JSON.stringify({ items: [{ ...schedule, tmdbId: 550 }, { ...schedule, movieId: 7 }] })
    show()
    await user.click(screen.getByRole('button', { name: 'JSON・CSV一括登録' }))
    expect(screen.getByRole('radio', { name: '放送予定をスキップ' })).toBeChecked()
    expect(screen.getByRole('radio', { name: '入力した作品情報で登録' })).toBeDisabled()
    fireEvent.change(screen.getByLabelText('JSON・CSVを貼り付け'), { target: { value: json } })
    await user.click(screen.getByRole('button', { name: '取り込み内容を確認' }))
    expect(tasks.createBroadcastImport).not.toHaveBeenCalled()
    expect(await screen.findByRole('cell', { name: 'TMDB 550' })).toBeInTheDocument()
    expect(screen.getByRole('cell', { name: 'MovieRegistry 7' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: '登録を開始' }))
    expect(await screen.findByRole('heading', { name: '一括登録履歴' })).toBeInTheDocument()
    expect(screen.getByText(/登録ジョブを受け付けました/)).toBeInTheDocument()
    expect(tasks.createBroadcastImport).toHaveBeenCalledWith({
      file: expect.objectContaining({ name: 'paste.txt', size: new Blob([json]).size }),
      registerMissingMovies: false, registerWithoutTmdb: false,
    })
  })

  it('JSONや設定を変更すると確認内容を破棄し、受付失敗時は入力を保持する', async () => {
    const user = userEvent.setup()
    show()
    await user.click(screen.getByRole('button', { name: 'JSON・CSV一括登録' }))
    const input = screen.getByLabelText('JSON・CSVを貼り付け')
    fireEvent.change(input, { target: { value: BROADCAST_IMPORT_EXAMPLE } })
    await user.click(screen.getByRole('button', { name: '取り込み内容を確認' }))
    await screen.findByRole('button', { name: '登録を開始' })
    await user.click(screen.getByRole('radio', { name: '映画も新規登録する' }))
    await user.click(screen.getByRole('radio', { name: '入力した作品情報で登録' }))
    expect(screen.queryByRole('button', { name: '登録を開始' })).not.toBeInTheDocument()
    vi.mocked(tasks.previewBroadcastImport).mockRejectedValueOnce(new Error('JSONの構文が不正です。'))
    fireEvent.change(input, { target: { value: '{' } })
    await user.click(screen.getByRole('button', { name: '取り込み内容を確認' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('構文')
    fireEvent.change(input, { target: { value: BROADCAST_IMPORT_EXAMPLE } })
    await user.click(screen.getByRole('button', { name: '取り込み内容を確認' }))
    vi.mocked(tasks.createBroadcastImport).mockRejectedValueOnce(new Error('登録サービスを利用できません'))
    await user.click(await screen.findByRole('button', { name: '登録を開始' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('登録サービスを利用できません')
    expect(tasks.createBroadcastImport).toHaveBeenCalledWith(expect.objectContaining({ registerMissingMovies: true, registerWithoutTmdb: true }))
    expect(input).toHaveValue(BROADCAST_IMPORT_EXAMPLE)
  })

  it('アップロードしたファイル名を履歴の入力元に送信する', async () => {
    const user = userEvent.setup()
    show()
    await user.click(screen.getByRole('button', { name: 'JSON・CSV一括登録' }))
    const file = new File([BROADCAST_IMPORT_EXAMPLE], 'broadcasts.json', { type: 'application/json' })
    Object.defineProperty(file, 'text', { value: async () => BROADCAST_IMPORT_EXAMPLE })
    await user.upload(screen.getByLabelText('JSON・CSVファイル（1MB以下）'), file)
    await waitFor(() => expect(screen.getByLabelText('JSON・CSVを貼り付け')).toHaveValue(BROADCAST_IMPORT_EXAMPLE))
    await user.click(screen.getByRole('button', { name: '取り込み内容を確認' }))
    await user.click(await screen.findByRole('button', { name: '登録を開始' }))
    expect(tasks.createBroadcastImport).toHaveBeenCalledWith(expect.objectContaining({ file }))
  })
})

it('previewsAndSubmitsCsv', async () => {
  const user = userEvent.setup()
  show()
  await user.click(screen.getByRole('button', { name: 'JSON・CSV一括登録' }))
  const csv = ['tmdbId,band,channelName,startsAt,endsAt', ...Array.from({ length: 2 },
    (_, i) => `${i + 1},BS,映画局,2026-12-01 12:00,2026-12-01 14:00`)].join('\n')
  const file = new File([csv], 'schedule.csv', { type: 'text/csv' })
  Object.defineProperty(file, 'text', { value: async () => csv })
  await user.upload(screen.getByLabelText('JSON・CSVファイル（1MB以下）'), file)
  await user.click(screen.getByRole('button', { name: '取り込み内容を確認' }))
  const request = vi.mocked(tasks.previewBroadcastImport).mock.calls[0][0]
  expect(request.file).toBe(file)
  expect(tasks.createBroadcastImport).not.toHaveBeenCalled()
  await user.click(screen.getByRole('button', { name: '登録を開始' }))
  expect(tasks.createBroadcastImport).toHaveBeenCalledWith(request)
  expect(await screen.findByRole('heading', { name: '一括登録履歴' })).toBeInTheDocument()
})
