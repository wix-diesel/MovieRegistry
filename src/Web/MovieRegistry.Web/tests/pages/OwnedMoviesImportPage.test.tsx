import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { OwnershipImportItem, OwnershipImportResult, OwnershipImportStatus } from '../../src/models/ownershipImport'
import { OwnedMoviesImportPage } from '../../src/pages/OwnedMoviesImportPage'

const preview = vi.fn()
const add = vi.fn()
vi.mock('../../src/services/ownershipImportService', () => ({
  previewOwnershipImport: (items: OwnershipImportItem[]) => preview(items),
  addOwnershipImport: (items: OwnershipImportItem[]) => add(items),
}))
vi.mock('../../src/auth/AuthProvider', () => ({
  useAuth: () => ({ logout: vi.fn(), accountName: 'Reader', roles: ['User'] }),
}))
vi.mock('../../src/components/main/MainMenuBar', () => ({ MainMenuBar: () => <nav /> }))
vi.mock('../../src/components/main/Footer', () => ({ Footer: () => <footer /> }))

const row = (inputIndex: number, status: OwnershipImportStatus = 'Ready'): OwnershipImportResult => ({
  inputIndex, source: 'Registry', id: String(inputIndex + 1), movieId: String(inputIndex + 1),
  title: `映画${inputIndex + 1}`, releaseYear: 2020, status, duplicateOf: null, message: null,
})
const renderPage = () => render(<MemoryRouter><OwnedMoviesImportPage /></MemoryRouter>)

describe('所有映画の一括登録', () => {
  beforeEach(() => {
    preview.mockReset().mockResolvedValue([row(0), row(1), row(2, 'AlreadyOwned'), row(3, 'NotFound')])
    add.mockReset().mockResolvedValue([row(0, 'Added')])
  })

  it('Readerが確認して選択した未所有作品だけを登録する', async () => {
    const user = userEvent.setup()
    renderPage()
    await user.type(screen.getByLabelText('映画ID'), '1,2,3,4')
    await user.click(screen.getByRole('button', { name: '登録内容を確認' }))
    expect(await screen.findByText('映画情報が未登録')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: '未登録作品の映画情報を登録する' })).not.toBeInTheDocument()
    expect(screen.getAllByRole('checkbox')).toHaveLength(2)
    await user.click(screen.getByLabelText('映画2を登録'))
    await user.click(screen.getByRole('button', { name: '1作品を所有映画に登録' }))
    await screen.findByRole('heading', { name: '登録結果' })
    expect(add).toHaveBeenCalledExactlyOnceWith([{ inputIndex: 0, source: 'Registry', id: '1' }])
    expect(screen.getByText('登録しました')).toBeInTheDocument()
    expect(screen.getByText('未選択')).toBeInTheDocument()
    expect(screen.getByText('所有済み')).toBeInTheDocument()
  })

  it('入力またはID種別の変更で確認結果を無効化する', async () => {
    const user = userEvent.setup()
    renderPage()
    await user.type(screen.getByLabelText('映画ID'), '1')
    await user.click(screen.getByRole('button', { name: '登録内容を確認' }))
    await screen.findByRole('checkbox', { name: '映画1を登録' })
    await user.type(screen.getByLabelText('映画ID'), ',2')
    expect(screen.queryByRole('checkbox')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: '登録内容を確認' }))
    await screen.findByRole('checkbox', { name: '映画1を登録' })
    await user.selectOptions(screen.getByLabelText('IDの種類'), 'Tmdb')
    expect(screen.queryByRole('checkbox')).not.toBeInTheDocument()
    expect(add).not.toHaveBeenCalled()
  })

  it('空入力と500件超過では送信できない', async () => {
    const user = userEvent.setup()
    renderPage()
    expect(screen.getByRole('button', { name: '登録内容を確認' })).toBeDisabled()
    await user.click(screen.getByLabelText('映画ID'))
    await user.paste(Array.from({ length: 501 }, (_, i) => i + 1).join(','))
    expect(screen.getByRole('button', { name: '登録内容を確認' })).toBeDisabled()
    expect(preview).not.toHaveBeenCalled()
  })

  it('混在入力を種別付きで送り、エラーのみの場合は確定できない', async () => {
    preview.mockResolvedValue([row(0, 'Invalid'), row(1, 'NotFound')])
    const user = userEvent.setup()
    renderPage()
    await user.selectOptions(screen.getByLabelText('IDの種類'), 'Mixed')
    await user.type(screen.getByLabelText('映画ID'), '123\nimdb:tt0133093')
    await user.click(screen.getByRole('button', { name: '登録内容を確認' }))
    await screen.findByText('入力エラー')
    expect(preview).toHaveBeenCalledWith([
      { inputIndex: 0, source: '', id: '123' }, { inputIndex: 1, source: 'imdb', id: 'tt0133093' },
    ])
    expect(screen.getByRole('button', { name: '0作品を所有映画に登録' })).toBeDisabled()
  })

  it('確定の通信失敗後も入力と選択を保持して再試行できる', async () => {
    preview.mockResolvedValue([row(0)])
    add.mockRejectedValueOnce(new Error('通信エラー')).mockResolvedValueOnce([row(0, 'AlreadyOwned')])
    const user = userEvent.setup()
    renderPage()
    await user.type(screen.getByLabelText('映画ID'), '1')
    await user.click(screen.getByRole('button', { name: '登録内容を確認' }))
    await user.click(await screen.findByRole('button', { name: '1作品を所有映画に登録' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('通信エラー')
    expect(screen.getByLabelText('映画ID')).toHaveValue('1')
    expect(screen.getByLabelText('映画1を登録')).toBeChecked()
    await user.click(screen.getByRole('button', { name: '1作品を所有映画に登録' }))
    await screen.findByRole('heading', { name: '登録結果' })
    expect(add).toHaveBeenCalledTimes(2)
    expect(screen.getByText('所有済み')).toBeInTheDocument()
  })

  it('処理中の重複送信を防ぐ', async () => {
    let finish: (value: OwnershipImportResult[]) => void = () => {}
    preview.mockImplementation(() => new Promise<OwnershipImportResult[]>(resolve => { finish = resolve }))
    const user = userEvent.setup()
    renderPage()
    await user.type(screen.getByLabelText('映画ID'), '1')
    await user.dblClick(screen.getByRole('button', { name: '登録内容を確認' }))
    expect(preview).toHaveBeenCalledTimes(1)
    expect(screen.getByLabelText('映画ID')).toBeDisabled()
    finish([row(0)])
    await waitFor(() => expect(screen.getByLabelText('映画ID')).toBeEnabled())
  })
})
