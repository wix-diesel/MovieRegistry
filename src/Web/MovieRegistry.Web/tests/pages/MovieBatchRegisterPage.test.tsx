import React from 'react'
import { act, fireEvent, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { MovieBatchRegisterPage } from '../../src/pages/MovieBatchRegisterPage'
import { getStatusMeta } from '../../src/utils/importTaskStatusMeta'
import { createTaskFromCsv, createTaskFromIds, createTaskFromJson, fetchTasks } from '../../src/services/importTaskService'
import { ApiError } from '../../src/services/httpClient'

beforeEach(() => {
  vi.clearAllMocks()
  vi.mocked(fetchTasks).mockReset().mockResolvedValue([])
})

vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'account-name' }),
}))

vi.mock('../../src/services/importTaskService', () => ({
  fetchTasks: vi.fn(),
  createTaskFromCsv: vi.fn(),
  createTaskFromIds: vi.fn(),
  createTaskFromJson: vi.fn(),
}))

describe('MovieBatchRegisterPage status metadata', () => {
  it('API の数値 enum ステータスを表示メタ情報に変換する', () => {
    expect(getStatusMeta(0).label).toBe('処理待ち')
    expect(getStatusMeta(1).label).toBe('処理中')
    expect(getStatusMeta(2).label).toBe('処理完了')
    expect(getStatusMeta(3).label).toBe('エラー')
    expect(getStatusMeta(5).label).toBe('キャンセル済み')
  })

  it('文字列ステータスを大小文字に関係なく表示メタ情報に変換する', () => {
    expect(getStatusMeta('Completed').cls).toBe('mbr-status-badge--completed')
    expect(getStatusMeta('inprogress').cls).toBe('mbr-status-badge--inprogress')
  })

  it('未知ステータスは不明として扱う', () => {
    expect(getStatusMeta(99).cls).toBe('mbr-status-badge--unknown')
    expect(getStatusMeta('Paused').label).toBe('不明')
    expect(getStatusMeta(undefined).label).toBe('不明')
  })
})

describe('MovieBatchRegisterPage 手動登録への遷移', () => {
  it('映画の手動登録と所有映画の一括登録へのリンクを表示する', async () => {
    render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    await screen.findByText('ジョブがありません')

    expect(screen.getByRole('link', { name: '映画を手動登録' })).toHaveAttribute('href', '/movies/new')
    expect(screen.getByRole('link', { name: '所有映画を一括登録' })).toHaveAttribute('href', '/owned/import')
  })
})

describe('MovieBatchRegisterPage 登録対象', () => {
  it.each(['Movie', 'Tv'] as const)('ID入力を選択した種別 %s で一括登録する', async contentType => {
    const user = userEvent.setup()
    render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    expect(screen.getByRole('radio', { name: '映画', exact: true })).toBeChecked()
    await user.click(screen.getByRole('radio', { name: contentType === 'Tv' ? 'ドラマ' : '映画', exact: true }))
    await user.type(screen.getByRole('textbox', { name: 'TMDB ID' }), '1399,1396')
    await user.click(screen.getByRole('button', { name: '登録を開始' }))
    expect(createTaskFromIds).toHaveBeenCalledWith('1399,1396', 'Skip', contentType)
  })

  it.each(['Movie', 'Tv'] as const)('CSVを選択した種別 %s と重複処理モードで一括登録する', async contentType => {
    const user = userEvent.setup()
    const { container } = render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    const file = new File(['TMDB ID\n1399\n1396'], 'titles.csv', { type: 'text/csv' })
    await user.click(screen.getByRole('radio', { name: contentType === 'Tv' ? 'ドラマ' : '映画', exact: true }))
    await user.click(screen.getByRole('radio', { name: /更新/ }))
    await user.upload(container.querySelector<HTMLInputElement>('input[type="file"]')!, file)
    await user.click(screen.getByRole('button', { name: '登録を開始' }))
    expect(createTaskFromCsv).toHaveBeenCalledWith(file, 'Update', contentType)
  })

  it('JSONでは種別選択を無効にして作品情報をそのまま登録する', async () => {
    const user = userEvent.setup()
    const { container } = render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    await user.click(screen.getByRole('radio', { name: 'ドラマ', exact: true }))
    const file = new File(['[{"title":"作品"}]'], 'titles.json', { type: 'application/json' })
    await user.upload(container.querySelector<HTMLInputElement>('input[type="file"]')!, file)
    expect(screen.getByRole('radio', { name: 'ドラマ', exact: true })).toBeDisabled()
    expect(screen.getByRole('radio', { name: '映画', exact: true })).toBeDisabled()
    await user.click(screen.getByRole('button', { name: '登録を開始' }))
    expect(createTaskFromJson).toHaveBeenCalledWith(file, 'Skip')
    expect(createTaskFromCsv).not.toHaveBeenCalled()
    expect(createTaskFromIds).not.toHaveBeenCalled()
  })
})

describe('MovieBatchRegisterPage 登録履歴', () => {
  const unavailable = new ApiError('サービスを一時的に利用できません。', 503, 'authorization_unavailable')

  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('最新権限を確認できない場合は 1 分後に一覧だけを再取得する', async () => {
    vi.mocked(fetchTasks).mockRejectedValueOnce(unavailable)
    render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    await act(() => vi.advanceTimersByTimeAsync(0))

    expect(screen.getByRole('status')).toHaveTextContent('1 分後に登録履歴を再取得します。')
    await act(() => vi.advanceTimersByTimeAsync(59_999))
    expect(fetchTasks).toHaveBeenCalledTimes(1)

    await act(() => vi.advanceTimersByTimeAsync(1))
    expect(fetchTasks).toHaveBeenCalledTimes(2)
    expect(screen.getByText('ジョブがありません')).toBeVisible()
    expect(createTaskFromIds).not.toHaveBeenCalled()
    expect(createTaskFromCsv).not.toHaveBeenCalled()
    expect(createTaskFromJson).not.toHaveBeenCalled()
  })

  it('再取得も失敗した場合は時間をおくように案内し、再取得を繰り返さない', async () => {
    vi.mocked(fetchTasks).mockRejectedValue(unavailable)
    render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    await act(() => vi.advanceTimersByTimeAsync(0))
    await act(() => vi.advanceTimersByTimeAsync(120_000))

    expect(fetchTasks).toHaveBeenCalledTimes(2)
    expect(screen.getByRole('alert')).toHaveTextContent('タスク一覧の取得に失敗しました:')
    expect(screen.getByRole('button', { name: '更新', exact: true })).toBeEnabled()
  })

  it('待機中に更新を押すと予定した再取得を取り消し、すぐに一覧を取得する', async () => {
    vi.mocked(fetchTasks).mockRejectedValueOnce(unavailable)
    render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    await act(() => vi.advanceTimersByTimeAsync(0))
    const originalSignal = vi.mocked(fetchTasks).mock.calls[0][0]

    const refreshButton = screen.getByRole('button', { name: '更新', exact: true })
    expect(refreshButton).toBeEnabled()
    fireEvent.click(refreshButton)
    await act(() => vi.advanceTimersByTimeAsync(0))

    expect(originalSignal?.aborted).toBe(true)
    expect(fetchTasks).toHaveBeenCalledTimes(2)
    expect(screen.getByText('ジョブがありません')).toBeVisible()
    await act(() => vi.advanceTimersByTimeAsync(60_000))
    expect(fetchTasks).toHaveBeenCalledTimes(2)
  })

  it('画面を離れた場合は予定した再取得を取り消す', async () => {
    vi.mocked(fetchTasks).mockRejectedValueOnce(unavailable)
    const { unmount } = render(<MemoryRouter><MovieBatchRegisterPage /></MemoryRouter>)
    await act(() => vi.advanceTimersByTimeAsync(0))
    unmount()

    await act(() => vi.advanceTimersByTimeAsync(60_000))
    expect(fetchTasks).toHaveBeenCalledTimes(1)
    expect(vi.mocked(fetchTasks).mock.calls[0][0]?.aborted).toBe(true)
  })
})
