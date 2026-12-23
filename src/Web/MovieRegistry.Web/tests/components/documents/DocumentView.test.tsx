import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentDialogButton } from '../../../src/components/documents/DocumentDialogButton'
import { DocumentView } from '../../../src/components/documents/DocumentView'
import type { DocumentVersion } from '../../../src/models/document'
import { getDocumentVersion } from '../../../src/services/documentService'
import { ApiError } from '../../../src/services/httpClient'

vi.mock('../../../src/services/documentService', () => ({ getDocumentVersion: vi.fn() }))

const getVersion = vi.mocked(getDocumentVersion)
const version: DocumentVersion = {
  kind: 'Privacy',
  version: 2,
  body: '## 第2版の本文',
  changes: '説明を追加しました。',
  publishedAt: '2026-12-19T16:00:00Z',
  effectiveAt: '2026-12-20T15:00:00Z',
  cancelledAt: null,
  requiresAction: true,
}

describe('文書ビュー', () => {
  beforeEach(() => {
    getVersion.mockReset()
  })

  it('ダイアログで未公開の版を再読み込みし、同じ版の全文を表示する', async () => {
    getVersion.mockRejectedValueOnce(new ApiError('未公開', 404)).mockResolvedValueOnce(version)
    const user = userEvent.setup()
    render(<DocumentDialogButton document={{ kind: 'Privacy', version: 2 }} />)
    await user.click(screen.getByRole('button', { name: 'プライバシーポリシー（第2版）' }))

    const dialog = within(screen.getByRole('dialog'))
    expect(await dialog.findByRole('alert')).toHaveTextContent('指定された版の文書は公開されていないか、存在しません。')
    await user.click(dialog.getByRole('button', { name: '再読み込み' }))
    expect(await dialog.findByRole('heading', { name: '第2版の本文' })).toBeVisible()
    expect(getVersion.mock.calls.map(([kind, number]) => [kind, number])).toEqual([['Privacy', 2], ['Privacy', 2]])
  })

  it('指定版が変わると古い取得を中断し、遅れて届いた本文を表示しない', async () => {
    const previous = Promise.withResolvers<DocumentVersion>()
    getVersion.mockReturnValueOnce(previous.promise).mockResolvedValueOnce(version)
    const view = render(<DocumentView document={{ kind: 'Privacy', version: 1 }} />)
    await waitFor(() => expect(getVersion).toHaveBeenCalledTimes(1))
    const oldSignal = getVersion.mock.calls[0][2]

    view.rerender(<DocumentView document={{ kind: 'Privacy', version: 2 }} />)
    expect(oldSignal?.aborted).toBe(true)
    expect(await screen.findByRole('heading', { name: '第2版の本文' })).toBeVisible()
    await act(async () => previous.resolve({ ...version, version: 1, body: '第1版の本文' }))
    expect(screen.queryByText('第1版の本文')).not.toBeInTheDocument()
  })
})
