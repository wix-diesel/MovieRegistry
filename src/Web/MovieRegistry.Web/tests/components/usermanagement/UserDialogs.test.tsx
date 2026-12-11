import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import type { AdminUserListItem } from '../../../src/models/adminUser'
import { UserLifecycleConfirmDialog } from '../../../src/components/usermanagement/UserLifecycleConfirmDialog'
import { UserEditDialog } from '../../../src/components/usermanagement/UserEditDialog'
import { ApiError } from '../../../src/services/httpClient'

const user: AdminUserListItem = {
  userId: 'u1',
  email: 'taro@example.com',
  userName: '山田 太郎',
  thumbnailUrl: null,
  role: 'User',
  status: 'Active',
  createdAt: '2026-01-01T00:00:00Z',
  lastLoginAt: null,
}

describe('ユーザー管理ダイアログの共通枠', () => {
  it('見出しでダイアログにラベル付けする', () => {
    render(<UserEditDialog user={user} onClose={vi.fn()} onSubmit={vi.fn()} />)

    expect(screen.getByRole('dialog', { name: 'ロールを変更' })).toBeInTheDocument()
  })

  it('閉じるボタンで onClose を呼ぶ', async () => {
    const onClose = vi.fn()
    const actor = userEvent.setup()

    render(<UserLifecycleConfirmDialog user={user} action="delete" onClose={onClose} onConfirm={vi.fn()} />)
    await actor.click(screen.getByRole('button', { name: '閉じる' }))

    expect(onClose).toHaveBeenCalled()
  })

  it('ApiError のメッセージをそのまま表示する', async () => {
    const actor = userEvent.setup()
    const onConfirm = vi.fn().mockRejectedValue(new ApiError('削除できません。', 409))

    render(<UserLifecycleConfirmDialog user={user} action="delete" onClose={vi.fn()} onConfirm={onConfirm} />)
    await actor.click(screen.getByRole('button', { name: '論理削除する' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('削除できません。')
  })

  it('ApiError 以外は既定の文言を表示する', async () => {
    const actor = userEvent.setup()
    const onConfirm = vi.fn().mockRejectedValue(new Error('boom'))

    render(<UserLifecycleConfirmDialog user={user} action="delete" onClose={vi.fn()} onConfirm={onConfirm} />)
    await actor.click(screen.getByRole('button', { name: '論理削除する' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('操作を完了できませんでした。')
  })
})

describe('UserEditDialog', () => {
  it('選択したロールを送信する', async () => {
    const actor = userEvent.setup()
    const onSubmit = vi.fn().mockResolvedValue(undefined)

    render(<UserEditDialog user={user} onClose={vi.fn()} onSubmit={onSubmit} />)
    await actor.selectOptions(screen.getByLabelText('ロール'), 'Writer')
    await actor.click(screen.getByRole('button', { name: '変更を保存' }))

    await waitFor(() => expect(onSubmit).toHaveBeenCalledWith('Writer'))
  })

  it('メールアドレスは変更できない', () => {
    render(<UserEditDialog user={user} onClose={vi.fn()} onSubmit={vi.fn()} />)

    expect(screen.getByLabelText('メールアドレス')).toHaveAttribute('readonly')
  })
})
